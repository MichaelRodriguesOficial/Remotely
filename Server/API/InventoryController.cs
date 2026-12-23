using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Monitaris.Server.Auth;
using Monitaris.Server.Data;
using Monitaris.Shared.Models;
using Monitaris.Shared.Models.Inventory;

namespace Monitaris.Server.API;

/// <summary>Inventário resumido de todos os computadores e busca de programas instalados.</summary>
[ApiController]
[Route("api/inventory")]
[ServiceFilter(typeof(ApiAuthorizationFilter))]
[ApiScope(ApiScopes.DevicesRead)]
public class InventoryController(IAppDbFactory dbFactory) : ControllerBase
{
    /// <summary>Uma linha por computador, com os dados principais do inventário.</summary>
    public sealed record InventorySummary(
        string DeviceId,
        string DeviceName,
        string? Alias,
        string? Group,
        bool IsOnline,
        DateTimeOffset LastOnline,
        string? AssetTag,
        string? Location,
        string? Manufacturer,
        string? Model,
        string? SerialNumber,
        string? OperatingSystem,
        string? OperatingSystemVersion,
        string? Processor,
        int? ProcessorCores,
        double? MemoryGb,
        double? DiskGb,
        string? Domain,
        string? CurrentUser,
        DateTimeOffset? CollectedAt);

    /// <summary>Computador que tem um programa.</summary>
    public sealed record SoftwareMatch(string DeviceId, string DeviceName, string Name, string? Version, string? Publisher);

    /// <summary>
    /// Inventário resumido. Filtre por texto (nome, série, patrimônio, modelo, usuário) e por grupo.
    /// </summary>
    /// <param name="search">Texto no nome, alias, série, patrimônio, modelo ou usuário.</param>
    /// <param name="groupId">ID do grupo de dispositivos.</param>
    [HttpGet]
    public async Task<ActionResult<List<InventorySummary>>> Get([FromQuery] string? search, [FromQuery] string? groupId)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }

        using var db = dbFactory.GetContext();
        var devices = await db.Devices.AsNoTracking()
            .Include(x => x.DeviceGroup)
            .Where(x => x.OrganizationID == orgId)
            .ToListAsync();
        if (!string.IsNullOrWhiteSpace(groupId))
        {
            devices = devices.Where(x => x.DeviceGroupID == groupId).ToList();
        }
        var ids = devices.Select(x => x.ID).ToList();
        var records = await db.DeviceInventories.AsNoTracking()
            .Where(x => ids.Contains(x.DeviceID))
            .ToDictionaryAsync(x => x.DeviceID);

        var rows = devices.Select(device =>
        {
            var inventory = records.TryGetValue(device.ID, out var record) ? InventorySerializer.FromJson(record.Data) : null;
            var memory = inventory?.Memory.Sum(x => x.CapacityBytes ?? 0) ?? 0;
            var disks = inventory?.Disks.Sum(x => x.SizeBytes ?? 0) ?? 0;
            var cpu = inventory?.Processors.FirstOrDefault();
            return new InventorySummary(
                device.ID,
                device.DeviceName ?? string.Empty,
                device.Alias,
                device.DeviceGroup?.Name,
                device.IsOnline,
                device.LastOnline,
                device.AssetTag,
                device.Location,
                inventory?.Manufacturer,
                inventory?.Model,
                inventory?.SerialNumber,
                inventory?.OperatingSystem?.Name ?? device.OSDescription,
                inventory?.OperatingSystem?.DisplayVersion ?? inventory?.OperatingSystem?.Version,
                cpu?.Name,
                inventory?.Processors.Sum(x => x.Cores ?? 0) is > 0 and var cores ? cores : null,
                memory > 0 ? Math.Round(memory / 1073741824d, 1) : null,
                disks > 0 ? Math.Round(disks / 1000000000d, 0) : null,
                inventory?.Domain ?? inventory?.Workgroup,
                device.CurrentUser,
                inventory?.CollectedAt);
        });

        var term = search?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            rows = rows.Where(x => new[] { x.DeviceName, x.Alias, x.SerialNumber, x.AssetTag, x.Model, x.CurrentUser, x.Location }
                .Any(v => v?.Contains(term, StringComparison.OrdinalIgnoreCase) == true));
        }
        return rows.OrderBy(x => x.DeviceName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Computadores que têm um programa instalado (busca pelo nome, ex.: "AnyDesk").</summary>
    /// <param name="name">Parte do nome do programa (mínimo 2 letras).</param>
    [HttpGet("software")]
    public async Task<ActionResult<List<SoftwareMatch>>> FindSoftware([FromQuery] string name)
    {
        if (!HttpContext.TryGetOrganizationId(out var orgId))
        {
            return Unauthorized();
        }
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length < 2)
        {
            return ApiCallerInfo.Problem(this, StatusCodes.Status400BadRequest, "Informe pelo menos 2 letras do nome do programa.");
        }

        var term = name.Trim();
        using var db = dbFactory.GetContext();
        var devices = await db.Devices.AsNoTracking()
            .Where(x => x.OrganizationID == orgId)
            .Select(x => new { x.ID, x.DeviceName })
            .ToListAsync();
        var names = devices.ToDictionary(x => x.ID, x => x.DeviceName ?? string.Empty);
        var ids = names.Keys.ToList();
        var records = await db.DeviceInventories.AsNoTracking()
            .Where(x => ids.Contains(x.DeviceID))
            .ToListAsync();

        return records
            .SelectMany(record => (InventorySerializer.FromJson(record.Data)?.Software ?? [])
                .Where(x => x.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) == true)
                .Select(x => new SoftwareMatch(record.DeviceID, names.GetValueOrDefault(record.DeviceID, string.Empty), x.Name!, x.Version, x.Publisher)))
            .OrderBy(x => x.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
