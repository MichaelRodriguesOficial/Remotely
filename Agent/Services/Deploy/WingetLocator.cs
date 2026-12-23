using System;
using System.IO;
using System.Linq;

namespace Monitaris.Agent.Services.Deploy;

/// <summary>
/// Acha o winget.exe. O agente roda como sistema, e o "winget" do PATH só existe para os usuários:
/// procura no pacote do App Installer em Program Files\WindowsApps (a versão mais nova).
/// </summary>
internal static class WingetLocator
{
    public static string? Find()
    {
        try
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            if (Directory.Exists(root))
            {
                var arch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture ==
                    System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64";
                var found = Directory.EnumerateDirectories(root, $"Microsoft.DesktopAppInstaller_*_{arch}__8wekyb3d8bbwe")
                    .Select(dir => (Dir: dir, Version: ParseVersion(Path.GetFileName(dir))))
                    .OrderByDescending(x => x.Version)
                    .Select(x => Path.Combine(x.Dir, "winget.exe"))
                    .FirstOrDefault(File.Exists);
                if (found is not null)
                {
                    return found;
                }
            }
        }
        catch
        {
            // Sem acesso à pasta: tenta o PATH.
        }

        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
        if (File.Exists(local))
        {
            return local;
        }

        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir.Trim(), "winget.exe"))
            .FirstOrDefault(File.Exists);
    }

    private static Version ParseVersion(string folderName)
    {
        // Microsoft.DesktopAppInstaller_1.24.25200.0_x64__8wekyb3d8bbwe
        var parts = folderName.Split('_');
        return parts.Length > 1 && Version.TryParse(parts[1], out var version) ? version : new Version(0, 0);
    }
}
