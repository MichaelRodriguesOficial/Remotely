using Microsoft.Extensions.Logging;
using Monitaris.Agent.Interfaces;
using Monitaris.Shared.Models;
using Monitaris.Shared.Protocol;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Monitaris.Agent.Services;

/// <summary>
/// Reinstala o agente com o pacote atual do servidor: baixa o instalador e o pacote e roda o instalador.
/// O servidor decide quando (agente desatualizado ou botão "Atualizar agente").
/// </summary>
public class Updater : IUpdater
{
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromHours(6);

    private readonly IConfigService _configService;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<Updater> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public Updater(IConfigService configService, IHttpClientFactory httpClientFactory, ILogger<Updater> logger)
    {
        _configService = configService;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task InstallLatestVersion()
    {
        if (!await _lock.WaitAsync(0))
        {
            _logger.LogInformation("Atualização já em andamento.");
            return;
        }

        try
        {
            var connection = _configService.GetConnectionInfo();
            var plan = PlanFor(connection);

            // Pasta nova, com nome aleatório, criada pelo próprio agente: no Linux ela nasce só para o
            // root (0700) e no Windows fica na pasta temporária do SYSTEM. Assim nenhum usuário da
            // máquina consegue criar ou trocar o instalador antes de ele rodar como administrador.
            var workDir = Directory.CreateTempSubdirectory("monitaris-update-").FullName;
            var installerPath = Path.Combine(workDir, plan.InstallerFileName);
            var packagePath = Path.Combine(workDir, "MonitarisUpdate.zip");

            _logger.LogInformation("Baixando o instalador e o pacote {package}.", plan.PackageId);
            await Download($"{connection.Host}{plan.InstallerPath}", installerPath);
            await Download($"{connection.Host}/api/AgentUpdate/DownloadPackage/{plan.PackageId}", packagePath);

            // Pacote cortado ou trocado no caminho (proxy, filtro de rede): não roda o instalador, que
            // apagaria a versão atual antes de descobrir que o pacote não abre.
            if (!IsValidPackage(packagePath))
            {
                _logger.LogWarning("O pacote baixado está inválido ({size} bytes). A atualização foi cancelada; a versão atual continua.",
                    new FileInfo(packagePath).Length);
                try { Directory.Delete(workDir, recursive: true); } catch { }
                return;
            }

            _logger.LogInformation("Rodando o instalador para atualizar.");
            plan.Launch(installerPath, packagePath, connection);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao atualizar o agente.");
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task Download(string url, string filePath)
    {
        using var client = _httpClientFactory.CreateClient();
        client.Timeout = DownloadTimeout;
        using var source = await client.GetStreamAsync(url);
        using var target = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await source.CopyToAsync(target);
    }

    private sealed record Plan(
        string PackageId,
        string InstallerPath,
        string InstallerFileName,
        Action<string, string, ConnectionInfo> Launch);

    private static bool IsValidPackage(string packagePath)
    {
        try
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(packagePath);
            var agent = OperatingSystem.IsWindows() ? "Monitaris_Agent.exe" : "Monitaris_Agent";
            return zip.Entries.Any(x => x.FullName == agent);
        }
        catch
        {
            return false;
        }
    }

    private static Plan PlanFor(ConnectionInfo connection)
    {
        if (OperatingSystem.IsWindows())
        {
            return new Plan(
                Environment.Is64BitOperatingSystem ? AgentPackages.WindowsX64 : AgentPackages.WindowsX86,
                "/Content/Install-Monitaris.ps1",
                "Install-Monitaris.ps1",
                (installer, package, info) => Process.Start(
                    "powershell.exe",
                    $"-ExecutionPolicy Bypass -File \"{installer}\" -Path \"{package}\" " +
                    $"-OrganizationId {info.OrganizationID} -ServerUrl {info.Host}"));
        }

        if (OperatingSystem.IsLinux())
        {
            var distro = RuntimeInformation.OSDescription.Contains("Manjaro", StringComparison.OrdinalIgnoreCase)
                ? "ManjaroInstaller-x64"
                : "UbuntuInstaller-x64";
            return new Plan(AgentPackages.Linux, $"/API/ClientDownloads/{distro}/{connection.OrganizationID}", "MonitarisUpdate.sh", RunShellInstaller);
        }

        if (OperatingSystem.IsMacOS())
        {
            var arm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
            return new Plan(
                arm ? AgentPackages.MacOsArm64 : AgentPackages.MacOsX64,
                $"/API/ClientDownloads/MacOSInstaller-{(arm ? "arm64" : "x64")}/{connection.OrganizationID}",
                "MonitarisUpdate.sh",
                RunShellInstaller);
        }

        throw new PlatformNotSupportedException();
    }

    private static void RunShellInstaller(string installer, string package, ConnectionInfo _)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(installer, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        var start = new ProcessStartInfo("sudo") { UseShellExecute = false };
        start.ArgumentList.Add(installer);
        start.ArgumentList.Add("--path");
        start.ArgumentList.Add(package);
        Process.Start(start);
    }
}
