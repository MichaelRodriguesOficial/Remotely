using Microsoft.Extensions.Logging;
using Monitaris.Desktop.Shared.Utilities;
using Monitaris.Shared.Services;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Monitaris.Desktop.Shared.Services;

/// <summary>
/// Mantém atualizado o app de suporte baixado do painel ("Apenas executar"). A cópia que vem com o agente
/// é atualizada junto com ele; esta não tem quem atualize, então, ao abrir, compara a própria versão com a
/// do servidor e, se estiver velha, baixa a nova (do mesmo servidor e da mesma organização), troca o
/// arquivo e reabre. Qualquer falha deixa o app como está.
/// </summary>
public interface ISelfUpdater
{
    /// <summary>Verdadeiro quando a versão nova já foi aberta e esta deve fechar.</summary>
    Task<bool> UpdateIfNeeded(CancellationToken cancellationToken = default);
}

public class SelfUpdater(IAppState appState, ILogger<SelfUpdater> logger) : ISelfUpdater
{
    /// <summary>Marca o processo aberto pela própria atualização (não tenta de novo: evita laço).</summary>
    public const string UpdatedEnvironmentVariable = "MONITARIS_SELF_UPDATED";

    private const long MinimumAppBytes = 5 * 1024 * 1024;

    public async Task<bool> UpdateIfNeeded(CancellationToken cancellationToken = default)
    {
        var exePath = Environment.ProcessPath;
        try
        {
            if (appState.ServerSource != TrustedServerSource.Embedded ||
                string.IsNullOrWhiteSpace(exePath) ||
                !TrustedServer.IsValidServer(appState.Host))
            {
                return false;
            }

            CleanupLeftovers(exePath);

            if (Environment.GetEnvironmentVariable(UpdatedEnvironmentVariable) == "1")
            {
                return false;
            }

            var platformId = GetPlatformId();
            if (platformId is null)
            {
                return false;
            }

            var host = appState.Host.TrimEnd('/');
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

            var serverText = (await client.GetStringAsync($"{host}/Content/AgentVersion.txt", cancellationToken)).Trim();
            if (!Version.TryParse(serverText, out var serverVersion) ||
                !TryGetOwnVersion(out var ownVersion) ||
                serverVersion <= ownVersion)
            {
                return false;
            }

            logger.LogInformation("Support app {own} is older than the server's {server}. Updating.", ownVersion, serverVersion);

            var directory = Path.GetDirectoryName(exePath)!;
            var newPath = Path.Combine(directory, Path.GetFileName(exePath) + ".update");
            var url = $"{host}/api/ClientDownloads/desktop/{platformId}/{Uri.EscapeDataString(appState.OrganizationId)}";

            client.Timeout = TimeSpan.FromMinutes(10);
            using (var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var target = new FileStream(newPath, FileMode.Create, FileAccess.Write, FileShare.None);
                await source.CopyToAsync(target, cancellationToken);
            }

            // O arquivo novo tem que ser um app de verdade e apontar para o mesmo servidor e organização.
            var embedded = EmbeddedServerDataProvider.Instance.TryGetEmbeddedData(newPath);
            if (new FileInfo(newPath).Length < MinimumAppBytes ||
                !embedded.IsSuccess ||
                !string.Equals(embedded.Value.ServerUrl.AbsoluteUri.TrimEnd('/'), host, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(embedded.Value.OrganizationId, appState.OrganizationId, StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning("Downloaded support app did not pass the checks. Keeping the current version.");
                TryDelete(newPath);
                return false;
            }

            if (OperatingSystem.IsWindows())
            {
                // O Windows deixa renomear o .exe em uso, mas não sobrescrever.
                var oldPath = exePath + ".old";
                TryDelete(oldPath);
                File.Move(exePath, oldPath);
                File.Move(newPath, exePath);
            }
            else
            {
                File.SetUnixFileMode(newPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                // Trocar o nome no Linux substitui o arquivo; o processo atual segue com o antigo na memória.
                File.Move(newPath, exePath, overwrite: true);
            }

            var start = new ProcessStartInfo(exePath) { UseShellExecute = false };
            foreach (var arg in Environment.GetCommandLineArgs().Skip(1))
            {
                start.ArgumentList.Add(arg);
            }
            start.Environment[UpdatedEnvironmentVariable] = "1";
            Process.Start(start);
            logger.LogInformation("Support app updated to {version}. Restarting.", serverVersion);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not update the support app. Keeping the current version.");
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                TryDelete(Path.Combine(Path.GetDirectoryName(exePath)!, Path.GetFileName(exePath) + ".update"));
                // Se o .exe foi renomeado e o novo não entrou no lugar, volta o antigo.
                var oldPath = exePath + ".old";
                if (OperatingSystem.IsWindows() && !File.Exists(exePath) && File.Exists(oldPath))
                {
                    try { File.Move(oldPath, exePath); } catch { }
                }
            }
            return false;
        }
    }

    private static string? GetPlatformId()
    {
        if (OperatingSystem.IsWindows())
        {
            return RuntimeInformation.OSArchitecture == Architecture.X86 ? "WindowsDesktop-x86" : "WindowsDesktop-x64";
        }
        if (OperatingSystem.IsLinux() && RuntimeInformation.OSArchitecture == Architecture.X64)
        {
            return "UbuntuDesktop";
        }
        return null;
    }

    private static bool TryGetOwnVersion(out Version version)
    {
        version = new Version(0, 0);
        var text = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? Assembly.GetEntryAssembly()?.GetName().Version?.ToString();
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        // "2026.12.12.2005+abc" ou "2026.12.12.2005-pr81": só a parte numérica.
        var cut = text.IndexOfAny(['+', '-', ' ']);
        if (cut > 0)
        {
            text = text[..cut];
        }
        if (!Version.TryParse(text, out var parsed) || parsed.Major < 2000)
        {
            // Compilação local (1.0.0) não se atualiza sozinha.
            return false;
        }
        version = parsed;
        return true;
    }

    private static void CleanupLeftovers(string exePath)
    {
        TryDelete(exePath + ".old");
        TryDelete(Path.Combine(Path.GetDirectoryName(exePath)!, Path.GetFileName(exePath) + ".update"));
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ainda em uso (o processo antigo fechando): fica para a próxima abertura.
        }
    }
}
