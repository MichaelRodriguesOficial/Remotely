using Microsoft.Win32;
using System;
using System.IO;
using System.Runtime.Versioning;
using System.Text.Json;

namespace Monitaris.Agent.Services.SystemTools;

/// <summary>
/// O termo de uso na tela de entrada (v1.34) foi retirado: a empresa faz isso por GPO.
/// Nos computadores que receberam o termo, tira o aviso da tela de entrada uma vez e apaga o estado guardado.
/// Avisos que não vieram do Monitaris (ex.: o da GPO) não são tocados.
/// </summary>
public static class LegacyTermsCleanup
{
    private const string NoticeKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

    private static string StateFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Monitaris", "terms.json");

    public static void Run()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(StateFile))
        {
            return;
        }
        RunWindows();
    }

    [SupportedOSPlatform("windows")]
    private static void RunWindows()
    {
        try
        {
            using (var document = JsonDocument.Parse(File.ReadAllText(StateFile)))
            {
                var enabled = document.RootElement.TryGetProperty("Enabled", out var value) && value.ValueKind == JsonValueKind.True;
                if (enabled)
                {
                    // Com o modo perdido ligado, o aviso guardado (que volta ao sair) era o termo: fica sem aviso.
                    if (!LocationManager.ReplaceSavedNotice(null, null))
                    {
                        using var key = Registry.LocalMachine.OpenSubKey(NoticeKey, true);
                        key?.DeleteValue("legalnoticecaption", false);
                        key?.DeleteValue("legalnoticetext", false);
                    }
                }
            }
            File.Delete(StateFile);
        }
        catch
        {
            // Tenta de novo na próxima vez que o agente iniciar.
        }
    }
}
