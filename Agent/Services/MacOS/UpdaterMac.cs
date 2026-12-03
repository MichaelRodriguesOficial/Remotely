using Microsoft.Extensions.Logging;
using Remotely.Agent.Interfaces;
using Remotely.Shared.Utilities;
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;


namespace Remotely.Agent.Services.MacOS;

/// <summary>Baixa o pacote e o instalador do servidor e reinstala o agente. Quem decide quando é o servidor.</summary>
public class UpdaterMac : IUpdater
{
    private readonly string _achitecture = RuntimeInformation.OSArchitecture.ToString().ToLower();
    private readonly IConfigService _configService;
    private readonly IUpdateDownloader _updateDownloader;
    private readonly ILogger<UpdaterMac> _logger;
    private readonly SemaphoreSlim _installLatestVersionLock = new(1, 1);

    public UpdaterMac(
        IConfigService configService,
        IUpdateDownloader updateDownloader,
        ILogger<UpdaterMac> logger)
    {
        _configService = configService;
        _updateDownloader = updateDownloader;
        _logger = logger;
    }


    public async Task InstallLatestVersion()
    {
        try
        {
            await _installLatestVersionLock.WaitAsync();

            var connectionInfo = _configService.GetConnectionInfo();
            var serverUrl = connectionInfo.Host;

            _logger.LogInformation("Service Updater: Downloading install package.");

            var zipPath = Path.Combine(Path.GetTempPath(), "RemotelyUpdate.zip");

            var installerPath = Path.Combine(Path.GetTempPath(), "RemotelyUpdate.sh");

            await _updateDownloader.DownloadFile(
                   $"{serverUrl}/API/ClientDownloads/MacOSInstaller-{_achitecture}/{connectionInfo.OrganizationID}",
                   installerPath);

            await _updateDownloader.DownloadFile(
               $"{serverUrl}/API/AgentUpdate/DownloadPackage/macos-{_achitecture}",
               zipPath);

            _logger.LogInformation("Launching installer to perform update.");

            Process.Start("sudo", $"chmod +x {installerPath}").WaitForExit();

            Process.Start("sudo", $"{installerPath} --path {zipPath}");
        }
        catch (WebException ex) when (ex.Status == WebExceptionStatus.Timeout)
        {
            _logger.LogWarning("Timed out while waiting to download update.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while installing latest version.");
        }
        finally
        {
            _installLatestVersionLock.Release();
        }
    }

}
