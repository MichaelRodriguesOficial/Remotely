using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Monitaris.Server.Models;
using Monitaris.Server.Services;
using Monitaris.Server.Auth;
using Monitaris.Shared.Entities;

namespace Monitaris.Server.API;

[Route("api/[controller]")]
[ApiController]
public class RemoteControlController(
    SignInManager<MonitarisUser> _signInManager,
    IDataService _dataService,
    IRemoteControlLauncher _launcher,
    IAgentHubSessionCache _agentSessionCache,
    IOtpProvider _otpProvider,
    ILogger<RemoteControlController> _logger) : ControllerBase
{

    [HttpGet("{deviceID}")]
    [ServiceFilter(typeof(ApiAuthorizationFilter))]
    [ApiScope(Monitaris.Shared.Models.ApiScopes.RemoteControl)]
    public async Task<IActionResult> Get(string deviceID)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        
        return await InitiateRemoteControl(deviceID, orgId);
    }

    [HttpPost]
    [Obsolete("This method is deprecated. Use the GET method along with API keys instead.")]
    public async Task<IActionResult> Post([FromBody] RemoteControlRequest rcRequest)
    {
        var settings = await _dataService.GetSettings();
        if (!settings.AllowApiLogin)
        {
            return NotFound();
        }

        if (string.IsNullOrWhiteSpace(rcRequest.Email) ||
            string.IsNullOrWhiteSpace(rcRequest.Password) ||
            string.IsNullOrWhiteSpace(rcRequest.DeviceID))
        {
            return BadRequest("Request body is missing required values.");
        }

        var userResult = await _dataService.GetUserByName(rcRequest.Email);
        if (!userResult.IsSuccess)
        {
            // Same response as a bad password to avoid user enumeration.
            return BadRequest();
        }

        var result = await _signInManager.PasswordSignInAsync(rcRequest.Email, rcRequest.Password, false, true);
        if (result.Succeeded)
        {
            _logger.LogInformation("API login successful for {rcRequestEmail}.", rcRequest.Email);
            return await InitiateRemoteControl(rcRequest.DeviceID, userResult.Value);
        }
        else if (result.IsLockedOut)
        {
            _logger.LogInformation("API login unsuccessful due to lockout for {rcRequestEmail}.", rcRequest.Email);
            return Unauthorized("Account is locked.");
        }
        else if (result.RequiresTwoFactor)
        {
            _logger.LogInformation("API login unsuccessful due to 2FA for {rcRequestEmail}.", rcRequest.Email);
            return Unauthorized("Account requires two-factor authentication.");
        }
        _logger.LogInformation("API login unsuccessful due to bad attempt for {rcRequestEmail}.", rcRequest.Email);
        return BadRequest();
    }

    private async Task<IActionResult> InitiateRemoteControl(string deviceId, string orgId)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            var userResult = await _dataService.GetUserByName($"{User.Identity.Name}");
            return userResult.IsSuccess
                ? await InitiateRemoteControl(deviceId, userResult.Value)
                : Unauthorized();
        }

        if (!_agentSessionCache.TryGetByDeviceId(deviceId, out _))
        {
            return NotFound("The target device couldn't be found.");
        }

        return await Finish(await _launcher.LaunchForOrganization(orgId, deviceId, HttpContext.Connection.Id));
    }

    private async Task<IActionResult> InitiateRemoteControl(string deviceId, MonitarisUser user)
    {
        if (!_agentSessionCache.TryGetByDeviceId(deviceId, out _))
        {
            return NotFound("The target device couldn't be found.");
        }

        return await Finish(await _launcher.Launch(user, deviceId, false, HttpContext.Connection.Id));
    }

    private async Task<IActionResult> Finish(Result<RemoteControlSession> launch)
    {
        if (!launch.IsSuccess)
        {
            return Unauthorized(launch.Reason);
        }

        var session = launch.Value;
        if (!await session.WaitForSessionReady(TimeSpan.FromSeconds(30)))
        {
            return StatusCode(408, "The remote control process failed to start in time on the remote device.");
        }

        var otp = _otpProvider.GetOtp(session.DeviceId);
        var viewerPath = ViewerUrl.Unattended(session.UnattendedSessionId, session.AccessKey, session.ViewOnly);
        return Ok($"{Request.Scheme}://{Request.Host}{viewerPath}&otp={Uri.EscapeDataString(otp)}");
    }
}
