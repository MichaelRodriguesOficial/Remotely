using Monitaris.Shared.Utilities;
using Microsoft.AspNetCore.Mvc;
using Monitaris.Server.Auth;
using Monitaris.Server.Extensions;
using Monitaris.Server.Services;
using Monitaris.Server.Utilities;
using Monitaris.Shared.Extensions;
using Monitaris.Shared.Models;
using Monitaris.Shared.Services;
using System.Text;
using System.Text.RegularExpressions;
using FileIO = System.IO.File;

namespace Monitaris.Server.API;

[Route("api/[controller]")]
[ApiController]
// O arquivo leva o endereço do servidor; sem isso o navegador pode
// reaproveitar um download antigo (com outro endereço ou esquema).
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ClientDownloadsController : ControllerBase
{
    // Controllers are created per request, so the lock must be static to
    // actually serialize access to the installer files.
    private static readonly SemaphoreSlim _fileLock = new(1, 1);
    private readonly IDataService _dataService;
    private readonly IEmbeddedServerDataProvider _embeddedDataSearcher;
    private readonly IWebHostEnvironment _hostEnv;
    private readonly ILogger<ClientDownloadsController> _logger;

    public ClientDownloadsController(
        IWebHostEnvironment hostEnv,
        IEmbeddedServerDataProvider embeddedDataSearcher,
        IDataService dataService,
        ILogger<ClientDownloadsController> logger)
    {
        _hostEnv = hostEnv;
        _embeddedDataSearcher = embeddedDataSearcher;
        _dataService = dataService;
        _logger = logger;
    }

    [HttpGet("desktop/{platformID}")]
    public async Task<IActionResult> GetDesktop(string platformID)
    {
        switch (platformID)
        {
            case "WindowsDesktop":
                {
                    var arch = IsWindows32Bit(Request.Headers.UserAgent.ToString()) ? "Win-x86" : "Win-x64";
                    var filePath = Path.Combine("Content", arch, "Monitaris_Desktop.exe");
                    return await GetDesktopFile(filePath);
                }
            case "WindowsDesktop-x64":
                {
                    var filePath = Path.Combine("Content", "Win-x64", "Monitaris_Desktop.exe");
                    return await GetDesktopFile(filePath);
                }
            case "WindowsDesktop-x86":
                {
                    var filePath = Path.Combine("Content", "Win-x86", "Monitaris_Desktop.exe");
                    return await GetDesktopFile(filePath);
                }
            case "UbuntuDesktop":
                {
                    var filePath = Path.Combine("Content", "Linux-x64", "Monitaris_Desktop");
                    return await GetDesktopFile(filePath);
                }
            default:
                return NotFound();
        }
    }


    [HttpGet("desktop/{platformId}/{organizationId}")]
    public async Task<IActionResult> GetDesktop(string platformId, string organizationId)
    {
        if (!await IsValidOrganizationId(organizationId))
        {
            return NotFound();
        }

        switch (platformId)
        {
            case "WindowsDesktop":
                {
                    // Link único para Windows: o navegador diz a arquitetura. Só manda 32 bits quando
                    // o Windows é claramente de 32 bits (sem Win64/WOW64/x64/ARM64 no User-Agent).
                    var arch = IsWindows32Bit(Request.Headers.UserAgent.ToString()) ? "Win-x86" : "Win-x64";
                    var filePath = Path.Combine("Content", arch, "Monitaris_Desktop.exe");
                    return await GetDesktopFile(filePath, organizationId);
                }
            case "WindowsDesktop-x64":
                {
                    var filePath = Path.Combine("Content", "Win-x64", "Monitaris_Desktop.exe");
                    return await GetDesktopFile(filePath, organizationId);
                }
            case "WindowsDesktop-x86":
                {
                    var filePath = Path.Combine("Content", "Win-x86", "Monitaris_Desktop.exe");
                    return await GetDesktopFile(filePath, organizationId);
                }
            case "UbuntuDesktop":
                {
                    var filePath = Path.Combine("Content", "Linux-x64", "Monitaris_Desktop");
                    return await GetDesktopFile(filePath, organizationId);
                }
            default:
                return NotFound();
        }
    }

    [ServiceFilter(typeof(ApiAuthorizationFilter))]
    [ApiScope(Monitaris.Shared.Models.ApiScopes.DevicesRead)]
    [HttpGet("{platformID}")]
    public async Task<IActionResult> GetInstaller(string platformID)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        return await GetInstallFile(orgId, platformID);
    }

    [HttpGet("{platformId}/{organizationId}")]
    public async Task<IActionResult> GetInstaller(string platformId, string organizationId)
    {
        // The organization ID is written verbatim into the installer scripts,
        // so it must be validated to prevent script injection via crafted links.
        if (!await IsValidOrganizationId(organizationId))
        {
            return NotFound();
        }

        return await GetInstallFile(organizationId, platformId);
    }

    internal static bool IsWindows32Bit(string userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent) ||
            !userAgent.Contains("Windows", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] markers64 = ["Win64", "WOW64", "x64", "amd64", "ARM64", "aarch64"];
        return !markers64.Any(m => userAgent.Contains(m, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<IActionResult> GetBashInstaller(string fileName, string organizationId)
    {
        var fileContents = new List<string>();
        fileContents.AddRange(await FileIO.ReadAllLinesAsync(Path.Combine(_hostEnv.WebRootPath, "Content", fileName)));

        var hostIndex = fileContents.IndexOf("HostName=");
        var orgIndex = fileContents.IndexOf("Organization=");

        if (hostIndex < 0 || orgIndex < 0)
        {
            _logger.LogError("Installer template {fileName} is missing HostName/Organization placeholders.", fileName);
            return NotFound();
        }

        var settings = await _dataService.GetSettings();
        var effectiveScheme = Request.GetEffectiveScheme(settings.ForceClientHttps);

        fileContents[hostIndex] = $"HostName=\"{effectiveScheme}://{Request.Host}\"";
        fileContents[orgIndex] = $"Organization=\"{organizationId}\"";

        var (groupId, tags) = await GetEnrollment(organizationId);
        var groupIndex = fileContents.IndexOf("EnrollGroupId=");
        var tagsIndex = fileContents.IndexOf("EnrollTags=");
        if (groupIndex >= 0)
        {
            fileContents[groupIndex] = $"EnrollGroupId=\"{groupId}\"";
        }
        if (tagsIndex >= 0)
        {
            fileContents[tagsIndex] = $"EnrollTags=\"{tags}\"";
        }

        var fileBytes = Encoding.UTF8.GetBytes(string.Join("\n", fileContents));
        return File(fileBytes, "application/octet-stream", fileName);
    }

    private async Task<IActionResult> GetDesktopFile(string relativeFilePath, string? organizationId = null)
    {
        await LogRequest(nameof(GetDesktopFile));
        var defaultOrg = await _dataService.GetDefaultOrganization();

        // A organização vai sempre embutida (a padrão quando o link não diz): o botão "Instalar" do app
        // usa ela para instalar o agente na organização certa.
        if (string.IsNullOrWhiteSpace(organizationId) && defaultOrg.IsSuccess)
        {
            organizationId = defaultOrg.Value.ID;
        }

        var settings = await _dataService.GetSettings();
        var effectiveScheme = Request.GetEffectiveScheme(settings.ForceClientHttps);
        var serverUrl = $"{effectiveScheme}://{Request.Host}";

        var embeddedData = new EmbeddedServerData(new Uri(serverUrl), organizationId);

        var fileInfo = _hostEnv.WebRootFileProvider.GetFileInfo(relativeFilePath);
        if (!fileInfo.Exists || string.IsNullOrWhiteSpace(fileInfo.PhysicalPath))
        {
            return NotFound();
        }

        // Nome simples ("Monitaris_Desktop_x64.exe"). O endereço do servidor e a
        // organização vão anexados ao final do executável, onde o cliente os lê.
        var normalizedPath = relativeFilePath.Replace('\\', '/');
        var displayName = normalizedPath switch
        {
            _ when normalizedPath.Contains("/Win-x64/") => "Monitaris_Desktop_x64",
            _ when normalizedPath.Contains("/Win-x86/") => "Monitaris_Desktop_x86",
            _ => "Monitaris_Desktop"
        };
        var fileName = displayName + Path.GetExtension(relativeFilePath);

        var trailer = _embeddedDataSearcher.CreateTrailer(embeddedData);
        var stream = new AppendedDataStream(fileInfo.PhysicalPath, trailer);
        return File(stream, "application/octet-stream", fileName);
    }

    private async Task<IActionResult> GetInstallFile(string organizationId, string platformID)
    {
        var settings = await _dataService.GetSettings();
        await LogRequest(nameof(GetInstallFile));

        if (!await _fileLock.WaitAsync(TimeSpan.FromSeconds(15)))
        {
            return StatusCode(StatusCodes.Status408RequestTimeout);
        }

        try
        {
            switch (platformID)
            {
                case "WindowsInstaller":
                    {
                        var effectiveScheme = Request.GetEffectiveScheme(settings.ForceClientHttps);

                        var filePath = Path.Combine(_hostEnv.WebRootPath, "Content", "Install-Monitaris.ps1");
                        if (!FileIO.Exists(filePath))
                        {
                            return NotFound();
                        }
                        
                        var fileContents = await FileIO.ReadAllLinesAsync(filePath);
                        var hostIndex = fileContents.IndexWhere(x => 
                            x.Contains("[string]$HostName = $null", StringComparison.OrdinalIgnoreCase));
                        var orgIndex = fileContents.IndexWhere(x => 
                            x.Contains("[string]$Organization = $null", StringComparison.OrdinalIgnoreCase));

                        if (hostIndex < 0 || orgIndex < 0)
                        {
                            return NotFound();
                        }

                        fileContents[hostIndex] = $"[string]$HostName = \"{effectiveScheme}://{Request.Host}\"";
                        fileContents[orgIndex] = $"[string]$Organization = \"{organizationId}\"";

                        // Grupo e tags escolhidos em "Instalar agente" (?grupo=...&tags=...). Valores já validados:
                        // o grupo existe na organização e as tags só têm caracteres seguros.
                        var (groupId, tags) = await GetEnrollment(organizationId);
                        var groupIndex = fileContents.IndexWhere(x =>
                            x.Contains("[string]$InstallerGroupId = $null", StringComparison.OrdinalIgnoreCase));
                        var tagsIndex = fileContents.IndexWhere(x =>
                            x.Contains("[string]$InstallerTags = $null", StringComparison.OrdinalIgnoreCase));
                        if (groupIndex >= 0 && groupId is not null)
                        {
                            fileContents[groupIndex] = $"[string]$InstallerGroupId = '{groupId}'";
                        }
                        if (tagsIndex >= 0 && tags is not null)
                        {
                            fileContents[tagsIndex] = $"[string]$InstallerTags = '{tags}'";
                        }
                        var fileBytes = Encoding.UTF8.GetBytes(string.Join("\n", fileContents));

                        return File(fileBytes, "application/octet-stream", "Install-Monitaris.ps1");
                    }
                case "ManjaroInstaller-x64":
                    {
                        var fileName = "Install-Manjaro-x64.sh";

                        return await GetBashInstaller(fileName, organizationId);
                    }
                case "UbuntuInstaller-x64":
                    {
                        var fileName = "Install-Ubuntu-x64.sh";

                        return await GetBashInstaller(fileName, organizationId);
                    }
                case "MacOSInstaller-x64":
                    {
                        var fileName = "Install-MacOS-x64.sh";

                        return await GetBashInstaller(fileName, organizationId);
                    }
                case "MacOSInstaller-arm64":
                    {
                        var fileName = "Install-MacOS-arm64.sh";

                        return await GetBashInstaller(fileName, organizationId);
                    }
                default:
                    return BadRequest();
            }
        }
        finally
        {
            _fileLock.Release();
        }
    }

    private static readonly Regex _groupIdRegex = new("^[A-Za-z0-9-]{1,64}$", RegexOptions.Compiled);

    /// <summary>
    /// Grupo (?grupo=ID) e tags (?tags=A,B) pedidos no link do instalador. O grupo precisa existir
    /// na organização; das tags ficam só letras, números, espaço e - _ . / + # &amp; ( ), porque
    /// o valor vai escrito dentro dos scripts.
    /// </summary>
    private async Task<(string? GroupId, string? Tags)> GetEnrollment(string organizationId)
    {
        string? groupId = Request.Query["grupo"].FirstOrDefault() ?? Request.Query["group"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(groupId) || !_groupIdRegex.IsMatch(groupId) ||
            !_dataService.GetDeviceGroupsForOrganization(organizationId).Any(x => x.ID == groupId))
        {
            groupId = null;
        }

        string? tags = null;
        var rawTags = Request.Query["tags"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(rawTags) && rawTags.Length <= 1000)
        {
            // Só tags do cadastro (o link não cria tag) e só com caracteres seguros para entrar no script.
            var catalog = await _dataService.KeepCatalogTags(organizationId, DeviceTags.Parse(rawTags));
            tags = DeviceTags.Join(catalog.Where(t => t.All(c => char.IsLetterOrDigit(c) || " -_./+#&()".Contains(c))));
        }

        return (groupId, tags);
    }

    private static readonly Regex _organizationIdRegex = new("^[A-Za-z0-9-]{1,64}$", RegexOptions.Compiled);

    private async Task<bool> IsValidOrganizationId(string? organizationId)
    {
        if (string.IsNullOrWhiteSpace(organizationId) ||
            !_organizationIdRegex.IsMatch(organizationId))
        {
            return false;
        }

        var orgResult = await _dataService.GetOrganizationNameById(organizationId);
        return orgResult.IsSuccess;
    }

    private async Task LogRequest(string methodName)
    {
        var settings = await _dataService.GetSettings();
        if (settings.UseHttpLogging)
        {
            var ip = Request.HttpContext.Connection.RemoteIpAddress;
            if (ip?.IsIPv4MappedToIPv6 == true)
            {
                ip = ip.MapToIPv4();
            }

            var effectiveScheme = Request.GetEffectiveScheme(settings.ForceClientHttps);

            _logger.LogInformation(
                "Started client download via {methodName}.  Effective Scheme: {scheme}.  Effective Host: {host}.  Remote IP: {ip}.",
                methodName,
                effectiveScheme,
                Request.Host,
                $"{ip}");
        }
    }
}
