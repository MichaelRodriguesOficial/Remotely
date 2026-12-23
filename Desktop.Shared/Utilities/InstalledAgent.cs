using Microsoft.Win32;

namespace Monitaris.Desktop.Shared.Utilities;

/// <summary>
/// O agente instalado neste computador (Windows): o ID com que ele aparece no painel, gravado pelo
/// próprio agente em HKLM\SOFTWARE\Monitaris. Serve para o técnico pedir permissão de administrador
/// numa sessão assistida: o servidor confere o computador e o agente abre a sessão como SYSTEM.
/// </summary>
public static class InstalledAgent
{
    public static string? GetDeviceId()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(@"SOFTWARE\Monitaris");
            var value = key?.GetValue("DeviceId") as string;
            return Guid.TryParse(value, out _) ? value!.Trim() : null;
        }
        catch
        {
            return null;
        }
    }
}
