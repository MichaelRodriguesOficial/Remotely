using Monitaris.Shared.Extensions;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;
using Monitaris.Server.Auth;
using Monitaris.Server.Extensions;
using Monitaris.Server.Services;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Models;
using Monitaris.Shared.Models.Inventory;

namespace Monitaris.Server.API;

[ApiController]
[Route("api/[controller]")]
public class DevicesController : ControllerBase
{
    private readonly IDataService _dataService;
    private readonly ILogger<DevicesController> _logger;

    public DevicesController(
        IDataService dataService,
        ILogger<DevicesController> logger)
    {
        _dataService = dataService;
        _logger = logger;
    }


    [HttpGet]
    [ServiceFilter(typeof(ApiAuthorizationFilter))]
    [ApiScope(Monitaris.Shared.Models.ApiScopes.DevicesRead)]
    public IEnumerable<Device> Get()
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Array.Empty<Device>();
        }

        if (User.Identity?.IsAuthenticated == true)
        {
            return _dataService.GetDevicesForUser($"{User.Identity.Name}");
        }

        // Authorized with API key.  Return all.
        return _dataService.GetAllDevices(orgId);
    }

    [ServiceFilter(typeof(ApiAuthorizationFilter))]
    [ApiScope(Monitaris.Shared.Models.ApiScopes.DevicesRead)]
    [HttpGet("{id}")]
    public async Task<ActionResult<Device>> Get(string id)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }

        if (User.Identity?.IsAuthenticated == true)
        {
            var userResult = await _dataService.GetUserByName($"{User.Identity.Name}");
            _logger.LogResult(userResult);

            if (!userResult.IsSuccess)
            {
                return Unauthorized();
            }

            if (!_dataService.DoesUserHaveAccessToDevice(id, userResult.Value))
            {
                return Unauthorized();
            }
        }

        var deviceResult = await _dataService.GetDevice(orgId, id);
        _logger.LogResult(deviceResult);

        if (!deviceResult.IsSuccess)
        {
            return NotFound();
        }

        return deviceResult.Value;
    }

    /// <summary>
    /// Inventário completo de hardware e software do dispositivo (o mesmo da aba Inventário).
    /// </summary>
    [ServiceFilter(typeof(ApiAuthorizationFilter))]
    [ApiScope(Monitaris.Shared.Models.ApiScopes.DevicesRead)]
    [HttpGet("{id}/inventory")]
    public async Task<ActionResult<DeviceInventory>> GetInventory(string id)
    {
        var device = await Get(id);
        if (device.Value is null)
        {
            return device.Result ?? NotFound();
        }

        var record = await _dataService.GetDeviceInventory(device.Value.ID);
        var inventory = InventorySerializer.FromJson(record?.Data);
        if (inventory is null)
        {
            return NotFound();
        }

        // Chave do produto inteira só para administradores (chaves de API são da organização).
        if (User.Identity?.IsAuthenticated == true && inventory.OperatingSystem is { } os)
        {
            var userResult = await _dataService.GetUserByName($"{User.Identity.Name}");
            if (!userResult.IsSuccess || !userResult.Value.IsAdministrator)
            {
                os.SerialNumber = InventoryFormat.MaskProductKey(os.SerialNumber);
            }
        }

        return inventory;
    }

    [HttpPut]
    [ServiceFilter(typeof(ApiAuthorizationFilter))]
    [ApiScope(Monitaris.Shared.Models.ApiScopes.DevicesWrite)]
    public async Task<IActionResult> Update([FromBody] DeviceSetupOptions deviceOptions)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        
        if (string.IsNullOrWhiteSpace(deviceOptions?.DeviceID))
        {
            return BadRequest("DeviceId is required.");
        }


        if (User.Identity?.IsAuthenticated == true)
        {
            var userResult = await _dataService.GetUserByName($"{User.Identity.Name}");
            _logger.LogResult(userResult);

            if (!userResult.IsSuccess)
            {
                return Unauthorized();
            }

            if (!_dataService.DoesUserHaveAccessToDevice(deviceOptions.DeviceID, userResult.Value))
            {
                return Unauthorized();
            }

        }

        var deviceResult = await _dataService.UpdateDevice(deviceOptions, orgId);
        _logger.LogResult(deviceResult);

        if (!deviceResult.IsSuccess)
        {
            return BadRequest();
        }
        return Created(Request.GetDisplayUrl(), deviceResult.Value);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] DeviceSetupOptions deviceOptions)
    {
        var result = await _dataService.CreateDevice(deviceOptions);
        _logger.LogResult(result);

        if (!result.IsSuccess)
        {
            return BadRequest("Device already exists.  Use Put with authorization to update the device.");
        }
        return Created(Request.GetDisplayUrl(), result.Value);
    }
}
