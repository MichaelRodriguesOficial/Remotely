using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Remotely.Desktop.Native.Windows;
using Remotely.Shared.Utilities;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Remotely.Agent.Services.Windows;

/// <summary>
/// Deixa o agente com cara de programa instalado no Windows: aparece em Programas e Recursos,
/// tem a própria chave no registro, atalho na área de trabalho e no menu Iniciar (abre o suporte
/// assistido) e o ícone ao lado do relógio (modo bandeja do app, em cada usuário que entrar).
/// Tudo é refeito a cada partida do agente (agentes já instalados ganham ao atualizar) e
/// desfeito na desinstalação.
/// </summary>
public interface IWindowsIntegration
{
    Task Ensure();

    /// <summary>Tira registro, atalhos e ícone da bandeja (desinstalação).</summary>
    void Remove();
}

[SupportedOSPlatform("windows")]
public class WindowsIntegration(
    IConfigService configService,
    IHttpClientFactory httpClientFactory,
    ILogger<WindowsIntegration> logger) : IWindowsIntegration
{
    public const string UninstallKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Remotely";
    public const string AppKeyPath = @"SOFTWARE\Remotely";
    public const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    public const string RunValueName = "RemotelyTray";
    public const string FirewallRuleName = "Remotely Desktop Unattended";

    private static string InstallDir => AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
    private static string AgentExe => Path.Combine(InstallDir, "Remotely_Agent.exe");
    private static string DesktopExe => Path.Combine(InstallDir, "Desktop", EnvironmentHelper.DesktopExecutableFileName);
    private static string LegacyIconPath => Path.Combine(InstallDir, "Remotely.ico");

    private sealed record BrandingDto(string? Product, byte[]? Icon, string? PanelName);

    private readonly SemaphoreSlim _ensureLock = new(1, 1);

    public async Task Ensure()
    {
        // Na abertura do agente e quando a Personalização muda (BrandingChanged): um de cada vez.
        await _ensureLock.WaitAsync();
        try
        {
            var info = configService.GetConnectionInfo();
            var host = info.Host?.TrimEnd('/') ?? string.Empty;
            var branding = await GetBranding(host, info.OrganizationID);
            var product = CleanName(branding?.Product) ?? "Remotely";
            var publisher = CleanName(branding?.PanelName) ?? product;
            // Sem resposta do servidor: mantém o ícone atual. Personalização sem ícone (restaurada): volta ao padrão.
            var iconFile = branding is null ? CurrentIconFile() : WriteIcon(branding.Icon);
            var icon = iconFile ?? $"{DesktopExe},0";
            var version = FileVersionInfo.GetVersionInfo(AgentExe).FileVersion ?? AppVersionHelper.GetAppVersion();
            var orgArg = string.IsNullOrWhiteSpace(info.OrganizationID) ? string.Empty : $" --org-id {info.OrganizationID}";
            var attendedArgs = $"--mode Attended --host \"{host}\"{orgArg}";
            var trayArgs = $"--mode Tray --host \"{host}\"{orgArg}";

            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

            // Programas e Recursos. NoRemove: a desinstalação é pelo painel (ou por um administrador
            // do computador com Remotely_Agent.exe --uninstall), não por qualquer usuário.
            using (var key = hklm.CreateSubKey(UninstallKeyPath, true))
            {
                key.SetValue("DisplayName", product);
                key.SetValue("DisplayVersion", version);
                key.SetValue("Publisher", publisher);
                key.SetValue("DisplayIcon", icon);
                key.SetValue("InstallLocation", InstallDir);
                key.SetValue("UninstallString", $"\"{AgentExe}\" --uninstall");
                key.SetValue("QuietUninstallString", $"\"{AgentExe}\" --uninstall");
                key.SetValue("URLInfoAbout", host);
                key.SetValue("HelpLink", host);
                key.SetValue("Comments", "Agente de suporte remoto e gerenciamento do computador.");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue("NoRemove", 1, RegistryValueKind.DWord);
                key.SetValue("EstimatedSize", EstimatedSizeKb(), RegistryValueKind.DWord);
                if (key.GetValue("InstallDate") is null)
                {
                    key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                }
            }

            // Carimbo do nome e do ícone: mudou na Personalização, refaz atalhos e reabre o ícone da bandeja.
            var brandingStamp = $"{product}|{Path.GetFileName(iconFile ?? string.Empty)}";
            string? oldShortcut;
            bool brandingChanged;
            using (var key = hklm.CreateSubKey(AppKeyPath, true))
            {
                oldShortcut = key.GetValue("ShortcutName") as string;
                brandingChanged = !string.Equals(key.GetValue("BrandingStamp") as string, brandingStamp, StringComparison.Ordinal);
                key.SetValue("BrandingStamp", brandingStamp);
                key.SetValue("InstallPath", InstallDir);
                key.SetValue("Version", version);
                key.SetValue("Server", host);
                key.SetValue("OrganizationId", info.OrganizationID ?? string.Empty);
                key.SetValue("DeviceId", info.DeviceID);
                key.SetValue("ProductName", product);
                key.SetValue("ShortcutName", product);
                key.SetValue("UpdatedAt", DateTimeOffset.Now.ToString("O"));
            }

            // Ícone ao lado do relógio em todo usuário que entrar no Windows.
            if (File.Exists(DesktopExe))
            {
                using var run = hklm.CreateSubKey(RunKeyPath, true);
                run.SetValue(RunValueName, $"\"{DesktopExe}\" {trayArgs}");
            }

            EnsureFirewallRule();

            if (!string.IsNullOrWhiteSpace(oldShortcut) && (oldShortcut != product || brandingChanged))
            {
                DeleteShortcuts(oldShortcut);
            }
            if (brandingChanged)
            {
                DeleteShortcuts(product);
            }
            if (File.Exists(DesktopExe))
            {
                CreateShortcuts(product, attendedArgs, icon.Split(',')[0]);
                if (brandingChanged)
                {
                    // O ícone da bandeja lê nome e logo só ao abrir: fecha o aberto para reabrir já com os novos.
                    CloseTrayIcons();
                    logger.LogInformation("Branding changed ({stamp}): shortcuts and tray icon refreshed.", brandingStamp);
                }
                // Quem já está logado ganha o ícone agora (quem entrar depois, pelo Run).
                LaunchTrayInActiveSession(trayArgs);
                if (brandingChanged)
                {
                    SHChangeNotify(0x08000000, 0, nint.Zero, nint.Zero);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error while registering the agent in Windows.");
        }
        finally
        {
            _ensureLock.Release();
        }
    }

    public void Remove() => RemoveAll(logger);

    /// <summary>
    /// Conexão direta: o Firewall do Windows bloqueia a entrada de UDP no app de suporte, e a conexão
    /// direta nunca abria (a imagem ficava pelo servidor). A regra libera só UDP de entrada e só para o
    /// executável do app; quem entra ainda precisa das credenciais da sessão (ICE) e do certificado (DTLS)
    /// trocados pelo servidor. Refeita a cada abertura do agente (o caminho pode mudar numa atualização).
    /// </summary>
    private void EnsureFirewallRule()
    {
        if (!File.Exists(DesktopExe))
        {
            return;
        }

        RunHidden("netsh.exe", $"advfirewall firewall delete rule name=\"{FirewallRuleName}\"", 15);
        var added = RunHidden(
            "netsh.exe",
            $"advfirewall firewall add rule name=\"{FirewallRuleName}\" dir=in action=allow " +
            $"program=\"{DesktopExe}\" protocol=UDP profile=any enable=yes " +
            "description=\"Remotely: conexão direta (WebRTC) entre o computador e o navegador do técnico.\"",
            15);
        if (!added)
        {
            logger.LogWarning("Could not add the firewall rule for the direct connection.");
        }
    }

    /// <summary>Tira registro, atalhos, ícone da bandeja e regra do firewall.</summary>
    public static void RemoveAll(ILogger log)
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            string? shortcut = null;
            using (var key = hklm.OpenSubKey(AppKeyPath))
            {
                shortcut = key?.GetValue("ShortcutName") as string;
            }
            if (!string.IsNullOrWhiteSpace(shortcut))
            {
                DeleteShortcutsStatic(shortcut, log);
            }
            using (var run = hklm.OpenSubKey(RunKeyPath, true))
            {
                run?.DeleteValue(RunValueName, false);
            }
            hklm.DeleteSubKeyTree(UninstallKeyPath, false);
            hklm.DeleteSubKeyTree(AppKeyPath, false);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Error while removing the agent's registry entries.");
        }

        // Fecha o ícone da bandeja e o app (senão a pasta não sai) e tira a regra do firewall.
        RunHidden("taskkill.exe", $"/F /IM {EnvironmentHelper.DesktopExecutableFileName}", 15);
        RunHidden("netsh.exe", $"advfirewall firewall delete rule name=\"{FirewallRuleName}\"", 15);
    }

    private async Task<BrandingDto?> GetBranding(string host, string? organizationId)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }
        try
        {
            using var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);
            var url = string.IsNullOrWhiteSpace(organizationId) ? $"{host}/api/branding" : $"{host}/api/branding/{organizationId}";
            return await client.GetFromJsonAsync<BrandingDto>(url, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not read the branding for the shortcuts.");
            return null;
        }
    }

    /// <summary>Nome seguro para atalho e Programas e Recursos.</summary>
    private static string? CleanName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Trim().Where(c => !invalid.Contains(c)).ToArray()).Trim();
        return clean.Length == 0 ? null : clean.Length > 60 ? clean[..60] : clean;
    }

    /// <summary>
    /// Grava o ícone da Personalização (PNG) como .ico (o Windows aceita PNG dentro do .ico). O nome do
    /// arquivo leva um pedaço do hash: logo novo = caminho novo, e o Windows não mostra o ícone antigo do cache.
    /// Devolve o caminho do .ico, ou nulo sem ícone (atalhos e bandeja usam o ícone do próprio app).
    /// </summary>
    private string? WriteIcon(byte[]? png)
    {
        try
        {
            if (png is null || png.Length == 0)
            {
                // Personalização sem ícone (ex.: "Restaurar padrão"): apaga o ícone personalizado
                // para atalhos e bandeja voltarem ao ícone do Remotely.
                foreach (var old in Directory.EnumerateFiles(InstallDir, "Remotely*.ico"))
                {
                    try { File.Delete(old); } catch { }
                }
                return null;
            }
            if (png.Length <= 24 || png[0] != 0x89 || png[1] != 0x50)
            {
                // Ícone em formato inesperado: não mexe no que já está.
                return CurrentIconFile();
            }
            var width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
            var height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write((short)0);           // reservado
            writer.Write((short)1);           // tipo: ícone
            writer.Write((short)1);           // uma imagem
            writer.Write((byte)(width >= 256 ? 0 : width));
            writer.Write((byte)(height >= 256 ? 0 : height));
            writer.Write((byte)0);            // paleta
            writer.Write((byte)0);            // reservado
            writer.Write((short)1);           // planos
            writer.Write((short)32);          // bits por pixel
            writer.Write(png.Length);
            writer.Write(6 + 16);             // onde começa a imagem
            writer.Write(png);
            writer.Flush();
            var bytes = stream.ToArray();
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..8].ToLowerInvariant();
            var iconPath = Path.Combine(InstallDir, $"Remotely-{hash}.ico");
            if (!File.Exists(iconPath) || !File.ReadAllBytes(iconPath).AsSpan().SequenceEqual(bytes))
            {
                File.WriteAllBytes(iconPath, bytes);
            }
            // Os anteriores saem (um atalho apontando para eles é refeito logo em seguida).
            foreach (var old in Directory.EnumerateFiles(InstallDir, "Remotely*.ico"))
            {
                if (!string.Equals(old, iconPath, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(old); } catch { }
                }
            }
            return iconPath;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not write the icon.");
            return CurrentIconFile();
        }
    }

    private static string? CurrentIconFile()
    {
        try
        {
            return Directory.EnumerateFiles(InstallDir, "Remotely-*.ico").FirstOrDefault()
                ?? (File.Exists(LegacyIconPath) ? LegacyIconPath : null);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Fecha só os ícones da bandeja (Remotely_Desktop --mode Tray), não as sessões abertas.</summary>
    private void CloseTrayIcons()
    {
        var name = EnvironmentHelper.DesktopExecutableFileName.Replace("'", "''");
        var script =
            "Get-CimInstance Win32_Process -Filter \\\"Name='" + name + "'\\\" | " +
            "Where-Object { $_.CommandLine -like '*--mode Tray*' } | " +
            "ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }";
        if (!RunHidden("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{script}\"", 30))
        {
            logger.LogDebug("Could not close the tray icons.");
        }
        Thread.Sleep(1000);
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);

    private static int EstimatedSizeKb()
    {
        try
        {
            var bytes = new DirectoryInfo(InstallDir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(x => x.Length);
            return (int)Math.Min(int.MaxValue, bytes / 1024);
        }
        catch
        {
            return 0;
        }
    }

    private static string[] ShortcutPaths(string name) =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), $"{name}.lnk"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), $"{name}.lnk")
    ];

    private void CreateShortcuts(string name, string arguments, string iconFile)
    {
        foreach (var path in ShortcutPaths(name))
        {
            // Refaz só se não existe (não briga com quem moveu ou renomeou o atalho de propósito
            // no mesmo nome) — o conteúdo é sempre o mesmo para o mesmo servidor.
            if (File.Exists(path))
            {
                continue;
            }
            var script =
                "$s=(New-Object -ComObject WScript.Shell).CreateShortcut('" + Ps(path) + "');" +
                "$s.TargetPath='" + Ps(DesktopExe) + "';" +
                "$s.Arguments='" + Ps(arguments) + "';" +
                "$s.WorkingDirectory='" + Ps(Path.GetDirectoryName(DesktopExe)!) + "';" +
                "$s.IconLocation='" + Ps(iconFile) + ",0';" +
                "$s.Description='Suporte remoto';" +
                "$s.Save()";
            if (!RunHidden("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{script}\"", 30))
            {
                logger.LogWarning("Could not create the shortcut {path}.", path);
            }
        }
    }

    private static string Ps(string value) => value.Replace("'", "''").Replace("\"", "\\\"");

    private void DeleteShortcuts(string name) => DeleteShortcutsStatic(name, logger);

    private static void DeleteShortcutsStatic(string name, ILogger log)
    {
        foreach (var path in ShortcutPaths(name))
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex)
            {
                log.LogDebug(ex, "Could not delete shortcut {path}.", path);
            }
        }
    }

    private static bool RunHidden(string file, string arguments, int timeoutSeconds)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            return process?.WaitForExit(timeoutSeconds * 1000) == true && process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Abre o ícone da bandeja como o usuário logado no console (se tiver alguém).</summary>
    private void LaunchTrayInActiveSession(string trayArgs)
    {
        var sessionId = WTSGetActiveConsoleSessionId();
        if (sessionId == 0xFFFFFFFF || !WTSQueryUserToken(sessionId, out var token) || token == 0)
        {
            return;
        }

        nint environment = 0;
        try
        {
            CreateEnvironmentBlock(out environment, token, false);
            var startupInfo = new ADVAPI32.STARTUPINFO
            {
                cb = Marshal.SizeOf<ADVAPI32.STARTUPINFO>(),
                lpDesktop = @"winsta0\default"
            };
            var security = new ADVAPI32.SECURITY_ATTRIBUTES();
            security.Length = Marshal.SizeOf(security);
            var threadSecurity = new ADVAPI32.SECURITY_ATTRIBUTES();
            threadSecurity.Length = Marshal.SizeOf(threadSecurity);

            // Se o ícone já estiver aberto, o novo processo vê e fecha sozinho.
            if (ADVAPI32.CreateProcessAsUser(
                    token,
                    null,
                    $"\"{DesktopExe}\" {trayArgs}",
                    ref security,
                    ref threadSecurity,
                    false,
                    (uint)(ADVAPI32.NORMAL_PRIORITY_CLASS | ADVAPI32.CREATE_UNICODE_ENVIRONMENT),
                    environment,
                    Path.GetDirectoryName(DesktopExe),
                    ref startupInfo,
                    out var processInfo))
            {
                Kernel32.CloseHandle(processInfo.hThread);
                Kernel32.CloseHandle(processInfo.hProcess);
            }
            else
            {
                logger.LogDebug("Could not start the tray icon. Error {code}.", Marshal.GetLastWin32Error());
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not start the tray icon.");
        }
        finally
        {
            if (environment != 0)
            {
                DestroyEnvironmentBlock(environment);
            }
            Kernel32.CloseHandle(token);
        }
    }

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(uint sessionId, out nint token);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool CreateEnvironmentBlock(out nint environment, nint token, bool inherit);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool DestroyEnvironmentBlock(nint environment);
}
