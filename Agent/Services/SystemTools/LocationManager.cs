using Microsoft.Win32;
using Monitaris.Agent.Services.Deploy;
using Monitaris.Shared.Enums;
using Monitaris.Shared.Models;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Monitaris.Agent.Services.SystemTools;

/// <summary>Localização, bloqueio e modo perdido (estilo MDM).</summary>
public static class LocationManager
{
    private const string ConsentKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location";
    private const string LocationServiceKey = @"SYSTEM\CurrentControlSet\Services\lfsvc\Service\Configuration";
    private const string NoticeKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

    private static string StateFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Monitaris", "lostmode.json");

    private sealed record SavedNotice(string? Caption, string? Text);


    /// <summary>
    /// Com o modo perdido ligado, troca o aviso guardado (o que volta ao sair do modo perdido).
    /// Devolve falso quando o modo perdido não está ligado.
    /// </summary>
    public static bool ReplaceSavedNotice(string? caption, string? text)
    {
        if (!File.Exists(StateFile))
        {
            return false;
        }
        File.WriteAllText(StateFile, JsonSerializer.Serialize(new SavedNotice(caption, text)));
        return true;
    }

    public static async Task<DeviceLocationReading> GetLocation(bool enableService, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new DeviceLocationReading { Error = "Este sistema não tem serviço de localização: usando a posição aproximada pelo IP." };
        }

        if (enableService)
        {
            EnableWindowsLocation();
        }

        // O script vai para uma pasta nova e aleatória (não para a temporária comum), para nenhum
        // usuário trocar o arquivo antes de ele rodar como SYSTEM.
        var workDir = Directory.CreateTempSubdirectory("monitaris-location-").FullName;
        ProcessRunner.Result result;
        try
        {
            result = await ProcessRunner.RunScript(ScriptingShell.WinPS, LocationRules.WatcherScript,
                workDir, TimeSpan.FromSeconds(60), cancellationToken);
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch { }
        }
        if (result.StartError is not null)
        {
            return new DeviceLocationReading { Error = result.StartError };
        }
        if (result.TimedOut)
        {
            return new DeviceLocationReading { Error = "O Windows demorou demais para responder a localização." };
        }
        return LocationRules.ParseWatcherOutput(result.Output, result.ExitCode);
    }

    /// <summary>Liga o serviço de localização do Windows e a permissão para aplicativos da área de trabalho.</summary>
    [SupportedOSPlatform("windows")]
    private static void EnableWindowsLocation()
    {
        try
        {
            using (var consent = Registry.LocalMachine.CreateSubKey(ConsentKey, true))
            {
                consent.SetValue("Value", "Allow", RegistryValueKind.String);
            }
            using (var service = Registry.LocalMachine.CreateSubKey(LocationServiceKey, true))
            {
                service.SetValue("Status", 1, RegistryValueKind.DWord);
            }
            using var controller = new ServiceController("lfsvc");
            if (controller.StartType == ServiceStartMode.Disabled)
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\lfsvc", true);
                key?.SetValue("Start", 3, RegistryValueKind.DWord);
                controller.Refresh();
            }
            if (controller.Status != ServiceControllerStatus.Running)
            {
                controller.Start();
                controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
            }
        }
        catch
        {
            // Melhor esforço: a leitura em seguida diz se funcionou.
        }
    }

    /// <summary>Bloqueia agora: o Windows volta para a tela de entrada (os programas continuam abertos).</summary>
    public static DeviceCommandResult Lock()
    {
        if (OperatingSystem.IsWindows())
        {
            var count = AccountManagerWin.LockActiveSessions();
            return count > 0
                ? DeviceCommandResult.Ok(count == 1 ? "Computador bloqueado." : $"{count} sessões bloqueadas.")
                : DeviceCommandResult.Ok("Ninguém estava usando o computador: já está na tela de entrada.");
        }
        if (OperatingSystem.IsLinux())
        {
            var result = Run("loginctl", "lock-sessions");
            return result == 0
                ? DeviceCommandResult.Ok("Sessões bloqueadas.")
                : DeviceCommandResult.Fail("O loginctl não bloqueou as sessões (sem ambiente gráfico?).");
        }
        return DeviceCommandResult.Fail("Bloqueio disponível em Windows e Linux.");
    }

    public static DeviceCommandResult SetLostMode(LostModeRequest request)
    {
        if (!OperatingSystem.IsWindows())
        {
            if (!request.Enabled)
            {
                return DeviceCommandResult.Ok("Modo perdido desligado.");
            }
            var locked = Lock();
            return DeviceCommandResult.Ok("Sessões bloqueadas. A mensagem na tela de entrada só existe no Windows. " + locked.Message);
        }
        return SetLostModeWindows(request);
    }

    [SupportedOSPlatform("windows")]
    private static DeviceCommandResult SetLostModeWindows(LostModeRequest request)
    {
        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(NoticeKey, true);
            if (request.Enabled)
            {
                // Guarda o aviso que já existia (ex.: termo de uso da empresa) para devolver depois.
                if (!File.Exists(StateFile))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(StateFile)!);
                    var saved = new SavedNotice(key.GetValue("legalnoticecaption") as string, key.GetValue("legalnoticetext") as string);
                    File.WriteAllText(StateFile, JsonSerializer.Serialize(saved));
                }
                var (caption, text) = LocationRules.LostModeNotice(request.Message, request.Phone);
                key.SetValue("legalnoticecaption", caption, RegistryValueKind.String);
                key.SetValue("legalnoticetext", text, RegistryValueKind.String);

                var sessions = AccountManagerWin.GetSessions();
                var closed = 0;
                if (request.LogoffSessions)
                {
                    foreach (var session in sessions)
                    {
                        if (AccountManagerWin.Edit(new DeviceAccountEdit { Operation = AccountOperations.Logoff, SessionId = session.Id }).Success)
                        {
                            closed++;
                        }
                    }
                }
                else
                {
                    closed = AccountManagerWin.LockActiveSessions();
                }
                return DeviceCommandResult.Ok(request.LogoffSessions
                    ? $"Modo perdido ligado: mensagem na tela de entrada e {closed} sessão(ões) encerrada(s)."
                    : $"Modo perdido ligado: mensagem na tela de entrada e {closed} sessão(ões) bloqueada(s).");
            }

            SavedNotice? previous = null;
            if (File.Exists(StateFile))
            {
                previous = JsonSerializer.Deserialize<SavedNotice>(File.ReadAllText(StateFile));
                File.Delete(StateFile);
            }
            Restore(key, "legalnoticecaption", previous?.Caption);
            Restore(key, "legalnoticetext", previous?.Text);
            return DeviceCommandResult.Ok("Modo perdido desligado: a tela de entrada voltou ao normal.");
        }
        catch (Exception ex)
        {
            return DeviceCommandResult.Fail("Não foi possível mudar o modo perdido: " + ex.Message);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void Restore(RegistryKey key, string name, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            key.DeleteValue(name, false);
        }
        else
        {
            key.SetValue(name, value, RegistryValueKind.String);
        }
    }

    private static int Run(string file, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in args)
            {
                info.ArgumentList.Add(arg);
            }
            using var process = Process.Start(info);
            if (process is null)
            {
                return -1;
            }
            process.WaitForExit(15_000);
            return process.HasExited ? process.ExitCode : -1;
        }
        catch
        {
            return -1;
        }
    }
}
