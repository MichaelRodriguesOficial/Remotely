using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Monitaris.Server.Auth;
using Monitaris.Server.Services;

namespace Monitaris.Server.API;

[Route("api/[controller]")]
[ApiController]
public class ServerLogsController : ControllerBase
{
    private readonly ILogsManager _logsManager;
    private readonly ILogger<ServerLogsController> _logger;

    public ServerLogsController(
        ILogsManager logsManager,
        ILogger<ServerLogsController> logger)
    {
        _logsManager = logsManager;
        _logger = logger;
    }

    // Server logs contain data from every organization on the server, so they
    // must only be available to server admins (not org admins or org API keys).
    [Authorize(Policy = PolicyNames.ServerAdminRequired)]
    [HttpGet("Download")]
    public async Task<IActionResult> Download()
    {
        _logger.LogInformation(
            "Downloading server logs. Remote IP: {ip}",
            HttpContext.Connection.RemoteIpAddress);

        var zipFile = await _logsManager.ZipAllLogs();

        Response.OnCompleted(() =>
        {
            if (zipFile.Directory is null)
            {
                return Task.CompletedTask;
            }

            zipFile.Directory.Delete(true);
            return Task.CompletedTask;
        });

        return File(zipFile.OpenRead(), "application/octet-stream", zipFile.Name);
    }
}
