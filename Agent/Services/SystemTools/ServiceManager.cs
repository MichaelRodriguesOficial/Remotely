using Microsoft.Win32;
using Monitaris.Shared.Models;
using Monitaris.Shared.Protocol;
using Monitaris.Shared.Utilities;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.ServiceProcess;
using System.Text;

namespace Monitaris.Agent.Services.SystemTools;

/// <summary>Aba Serviços: serviços do Windows (ServiceController) ou unidades do systemd.</summary>
public static class ServiceManager
{
    private static readonly TimeSpan _stateTimeout = TimeSpan.FromSeconds(30);

    public static DeviceServiceList List()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return new DeviceServiceList
                {
                    Services = ListWindows(),
                    SupportedStartupTypes =
                    [
                        ServiceStartupTypes.Automatic,
                        ServiceStartupTypes.AutomaticDelayed,
                        ServiceStartupTypes.Manual,
                        ServiceStartupTypes.Disabled
                    ]
                };
            }

            if (OperatingSystem.IsLinux())
            {
                var units = Systemctl("list-units", "--type=service", "--all", "--plain", "--no-legend", "--no-pager", "--full");
                var files = Systemctl("list-unit-files", "--type=service", "--plain", "--no-legend", "--no-pager");
                if (units.ExitCode != 0 && files.ExitCode != 0)
                {
                    return new DeviceServiceList { Error = "Não foi possível ler os serviços (systemctl não respondeu)." };
                }

                return new DeviceServiceList
                {
                    Services = SystemdServiceParser.Parse(units.Output, files.Output),
                    SupportedStartupTypes = [ServiceStartupTypes.Automatic, ServiceStartupTypes.Manual, ServiceStartupTypes.Disabled]
                };
            }

            return new DeviceServiceList { Error = "A aba Serviços funciona em computadores Windows e Linux." };
        }
        catch (Exception ex)
        {
            return new DeviceServiceList { Error = $"Não foi possível ler os serviços: {ex.Message}" };
        }
    }

    public static DeviceCommandResult Control(string serviceName, string action)
    {
        if (!ServiceActions.IsKnown(action))
        {
            return DeviceCommandResult.Fail("Ação desconhecida.");
        }

        if (AgentServiceNames.IsAgent(serviceName))
        {
            return DeviceCommandResult.Fail("O serviço do agente não pode ser controlado por aqui. Para reiniciá-lo, use \"Atualizar agente\".");
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                return ControlWindows(serviceName, action);
            }

            if (OperatingSystem.IsLinux())
            {
                if (!SystemdServiceParser.IsValidUnitName(serviceName))
                {
                    return DeviceCommandResult.Fail("Nome de serviço inválido.");
                }
                var result = Systemctl(action, serviceName);
                return result.ExitCode == 0
                    ? DeviceCommandResult.Ok($"{ActionDone(action)}: {serviceName}.")
                    : DeviceCommandResult.Fail(FirstLine(result.Error) ?? $"O systemctl recusou ({result.ExitCode}).");
            }

            return DeviceCommandResult.Fail("A aba Serviços funciona em computadores Windows e Linux.");
        }
        catch (Exception ex)
        {
            return DeviceCommandResult.Fail(ex.Message);
        }
    }

    public static DeviceCommandResult SetStartup(string serviceName, string startupType)
    {
        if (AgentServiceNames.IsAgent(serviceName))
        {
            return DeviceCommandResult.Fail("O início do serviço do agente não pode ser mudado por aqui.");
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                var mode = startupType switch
                {
                    ServiceStartupTypes.Automatic => "auto",
                    ServiceStartupTypes.AutomaticDelayed => "delayed-auto",
                    ServiceStartupTypes.Manual => "demand",
                    ServiceStartupTypes.Disabled => "disabled",
                    _ => null
                };
                if (mode is null)
                {
                    return DeviceCommandResult.Fail("Tipo de início desconhecido.");
                }

                // Confere que o serviço existe antes de passar o nome ao sc.exe.
                using (var controller = new ServiceController(serviceName))
                {
                    _ = controller.ServiceName;
                }

                var result = Run(SystemTool("sc.exe"), "config", serviceName, "start=", mode);
                return result.ExitCode == 0
                    ? DeviceCommandResult.Ok($"Início de {serviceName} alterado.")
                    : DeviceCommandResult.Fail(FirstLine(result.Output) ?? $"O sc.exe recusou ({result.ExitCode}).");
            }

            if (OperatingSystem.IsLinux())
            {
                if (!SystemdServiceParser.IsValidUnitName(serviceName))
                {
                    return DeviceCommandResult.Fail("Nome de serviço inválido.");
                }

                // Automático = enable; Manual = disable; Desativado = mask (não sobe nem como dependência).
                (string Verb, string? Undo)? steps = startupType switch
                {
                    ServiceStartupTypes.Automatic => ("enable", "unmask"),
                    ServiceStartupTypes.Manual => ("disable", "unmask"),
                    ServiceStartupTypes.Disabled => ("mask", null),
                    _ => null
                };
                if (steps is null)
                {
                    return DeviceCommandResult.Fail("Tipo de início desconhecido.");
                }

                if (steps.Value.Undo is { } undo)
                {
                    Systemctl(undo, serviceName);
                }
                var result = Systemctl(steps.Value.Verb, serviceName);
                return result.ExitCode == 0
                    ? DeviceCommandResult.Ok($"Início de {serviceName} alterado.")
                    : DeviceCommandResult.Fail(FirstLine(result.Error) ?? $"O systemctl recusou ({result.ExitCode}).");
            }

            return DeviceCommandResult.Fail("A aba Serviços funciona em computadores Windows e Linux.");
        }
        catch (Exception ex)
        {
            return DeviceCommandResult.Fail(ex.Message);
        }
    }

    // ----- Windows -----

    [SupportedOSPlatform("windows")]
    private static List<DeviceServiceInfo> ListWindows()
    {
        var services = new List<DeviceServiceInfo>();
        using var servicesKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");

        foreach (var controller in ServiceController.GetServices())
        {
            using (controller)
            {
                try
                {
                    using var key = servicesKey?.OpenSubKey(controller.ServiceName);
                    var startup = SafeStartType(controller) switch
                    {
                        ServiceStartMode.Automatic when key?.GetValue("DelayedAutostart") is int delayed && delayed == 1
                            => ServiceStartupTypes.AutomaticDelayed,
                        ServiceStartMode.Automatic or ServiceStartMode.Boot or ServiceStartMode.System => ServiceStartupTypes.Automatic,
                        ServiceStartMode.Manual => ServiceStartupTypes.Manual,
                        ServiceStartMode.Disabled => ServiceStartupTypes.Disabled,
                        _ => ServiceStartupTypes.Other
                    };

                    services.Add(new DeviceServiceInfo
                    {
                        Name = controller.ServiceName,
                        DisplayName = controller.DisplayName,
                        Description = Indirect(key?.GetValue("Description") as string),
                        State = controller.Status switch
                        {
                            ServiceControllerStatus.Running => ServiceStates.Running,
                            ServiceControllerStatus.StartPending or ServiceControllerStatus.ContinuePending => ServiceStates.Starting,
                            ServiceControllerStatus.StopPending or ServiceControllerStatus.PausePending => ServiceStates.Stopping,
                            ServiceControllerStatus.Paused => ServiceStates.Paused,
                            _ => ServiceStates.Stopped
                        },
                        StartupType = startup,
                        Account = key?.GetValue("ObjectName") as string,
                        Path = key?.GetValue("ImagePath", null, RegistryValueOptions.None) as string,
                        CanStop = controller.CanStop,
                        Protected = AgentServiceNames.IsAgent(controller.ServiceName)
                    });
                }
                catch (InvalidOperationException)
                {
                    // Serviço removido durante a leitura.
                }
            }
        }

        return [.. services.OrderBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
    }

    [SupportedOSPlatform("windows")]
    private static DeviceCommandResult ControlWindows(string serviceName, string action)
    {
        using var controller = new ServiceController(serviceName);
        controller.Refresh();

        if (action is ServiceActions.Stop or ServiceActions.Restart &&
            controller.Status != ServiceControllerStatus.Stopped)
        {
            if (!controller.CanStop)
            {
                return DeviceCommandResult.Fail($"O Windows não permite parar {controller.DisplayName}.");
            }
            controller.Stop();
            controller.WaitForStatus(ServiceControllerStatus.Stopped, _stateTimeout);
        }

        if (action is ServiceActions.Start or ServiceActions.Restart)
        {
            if (controller.Status == ServiceControllerStatus.Paused)
            {
                controller.Continue();
            }
            else if (controller.Status != ServiceControllerStatus.Running)
            {
                controller.Start();
            }
            controller.WaitForStatus(ServiceControllerStatus.Running, _stateTimeout);
        }

        return DeviceCommandResult.Ok($"{ActionDone(action)}: {controller.DisplayName}.");
    }

    [SupportedOSPlatform("windows")]
    private static ServiceStartMode? SafeStartType(ServiceController controller)
    {
        try
        {
            return controller.StartType;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Descrições como "@%SystemRoot%\system32\x.dll,-100" ficam numa DLL: pede o texto ao Windows.</summary>
    [SupportedOSPlatform("windows")]
    private static string? Indirect(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith('@'))
        {
            return value;
        }

        var buffer = new StringBuilder(1024);
        return SHLoadIndirectString(value, buffer, buffer.Capacity, nint.Zero) == 0 ? buffer.ToString() : null;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, StringBuilder outBuffer, int outBufferSize, nint reserved);

    private static string SystemTool(string exe) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32",
        exe);

    // ----- comum -----

    private static string ActionDone(string action) => action switch
    {
        ServiceActions.Start => "Iniciado",
        ServiceActions.Stop => "Parado",
        _ => "Reiniciado"
    };

    private static (int ExitCode, string Output, string Error) Systemctl(params string[] args) =>
        Run("systemctl", args);

    private static (int ExitCode, string Output, string Error) Run(string fileName, params string[] args)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException($"Não foi possível iniciar {fileName}.");
        var errorTask = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        if (!process.WaitForExit(60_000))
        {
            try { process.Kill(true); } catch { }
            return (-1, output, "Tempo esgotado.");
        }
        return (process.ExitCode, output, errorTask.Result);
    }

    private static string? FirstLine(string text) =>
        text.Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0);
}
