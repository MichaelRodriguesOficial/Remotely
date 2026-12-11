using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Remotely.Agent.Services.Windows;
using Remotely.Shared.Utilities;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;

namespace Remotely.Agent.Services;

public interface IUninstaller
{
    void UninstallAgent();
}

public class Uninstaller(IServiceProvider services) : IUninstaller
{
    public void UninstallAgent()
    {
        if (EnvironmentHelper.IsWindows)
        {
            var integration = services.GetService(typeof(IWindowsIntegration)) as IWindowsIntegration;
            integration?.Remove();
            DeleteServiceAndFolder();
        }
        else if (EnvironmentHelper.IsLinux)
        {
            Process.Start("sudo", "systemctl stop remotely-agent").WaitForExit();
            Directory.Delete("/usr/local/bin/Remotely", true);
            File.Delete("/etc/systemd/system/remotely-agent.service");
            Process.Start("sudo", "systemctl daemon-reload").WaitForExit();
        }
        Environment.Exit(0);
    }

    /// <summary>
    /// Remotely_Agent.exe --uninstall (como administrador): para o serviço e tira tudo do computador.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static void UninstallFromCommandLine()
    {
        Run("sc.exe", "stop Remotely_Service");
        WindowsIntegration.RemoveAll(NullLogger.Instance);
        DeleteServiceAndFolder();
    }

    private static void DeleteServiceAndFolder()
    {
        Process.Start("cmd.exe", "/c sc delete Remotely_Service");

        var currentDir = Path.GetDirectoryName(typeof(Uninstaller).Assembly.Location);
        // Espera o agente sair antes de apagar a pasta (ping funciona sem console, ao contrário do timeout).
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 6 127.0.0.1 >nul & rd /s /q \"{currentDir}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    private static void Run(string file, string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true });
            process?.WaitForExit(30_000);
        }
        catch
        {
            // Segue mesmo assim.
        }
    }
}
