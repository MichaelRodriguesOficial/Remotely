using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Monitaris.Server.Data;
using Monitaris.Server.Hubs;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Models;
using System.Globalization;
using Monitaris.Server.Models;
using System.Text.Json;

namespace Monitaris.Server.Services.Location;

/// <summary>Resultado de "Localizar agora": a posição gravada e um aviso (ex.: "aproximada pelo IP").</summary>
public sealed record LocationOutcome(DeviceLocation Location, string? Note);

public interface ILocationService
{
    Task<List<DeviceLocation>> GetHistory(string organizationId, string deviceId, int take = 100);

    /// <summary>Última posição de cada computador da organização.</summary>
    Task<Dictionary<string, DeviceLocation>> GetLatest(string organizationId);

    /// <summary>Grava a leitura do agente ou, sem ela, a posição aproximada pelo IP.</summary>
    Task<Result<LocationOutcome>> Record(Device device, DeviceLocationReading? reading, string? requestedBy);

    Task<Dictionary<string, DeviceLostMode>> GetLostModes(string organizationId);

    /// <summary>Opção "Ligar a localização do Windows" guardada por computador.</summary>
    Task<bool> GetEnableWindowsLocation(string deviceId);
    Task SetEnableWindowsLocation(string deviceId, bool enabled);
    Task SaveLostMode(Device device, LostModeRequest request, string? user);

    /// <summary>Localiza de novo os computadores em modo perdido (o LostModeWorker chama).</summary>
    Task TrackLostDevices(CancellationToken cancellationToken);
}

/// <summary>
/// Localização dos computadores: guarda o histórico, completa com o endereço (OpenStreetMap/Nominatim)
/// e usa o IP público quando o computador não tem serviço de localização.
/// </summary>
public class LocationService : ILocationService
{
    private const int KeepPerDevice = 200;
    private static readonly TimeSpan LostTrackingInterval = TimeSpan.FromMinutes(15);

    private readonly IAppDbFactory _dbFactory;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IAgentHubSessionCache _sessionCache;
    private readonly IHubContext<AgentHub, IAgentHubClient> _agentHub;
    private readonly ILogger<LocationService> _logger;
    private readonly SemaphoreSlim _nominatimLock = new(1, 1);
    private DateTimeOffset _lastNominatimCall = DateTimeOffset.MinValue;

    public LocationService(
        IAppDbFactory dbFactory,
        IHttpClientFactory httpClientFactory,
        IServiceScopeFactory scopeFactory,
        IAgentHubSessionCache sessionCache,
        IHubContext<AgentHub, IAgentHubClient> agentHub,
        ILogger<LocationService> logger)
    {
        _dbFactory = dbFactory;
        _httpClientFactory = httpClientFactory;
        _scopeFactory = scopeFactory;
        _sessionCache = sessionCache;
        _agentHub = agentHub;
        _logger = logger;
    }

    public async Task<List<DeviceLocation>> GetHistory(string organizationId, string deviceId, int take = 100)
    {
        using var db = _dbFactory.GetContext();
        return (await db.DeviceLocations.AsNoTracking()
                .Where(x => x.OrganizationID == organizationId && x.DeviceID == deviceId)
                .ToListAsync())
            .OrderByDescending(x => x.CapturedAt)
            .Take(take)
            .ToList();
    }

    public async Task<Dictionary<string, DeviceLocation>> GetLatest(string organizationId)
    {
        using var db = _dbFactory.GetContext();
        return (await db.DeviceLocations.AsNoTracking()
                .Where(x => x.OrganizationID == organizationId)
                .ToListAsync())
            .GroupBy(x => x.DeviceID)
            .ToDictionary(x => x.Key, x => x.OrderByDescending(l => l.CapturedAt).First());
    }

    public async Task<Result<LocationOutcome>> Record(Device device, DeviceLocationReading? reading, string? requestedBy)
    {
        var settings = await GetSettings();
        string? note = null;
        DeviceLocation? location = null;

        if (reading is { Ok: true } && LocationRules.IsValidCoordinate(reading.Latitude, reading.Longitude))
        {
            location = new DeviceLocation
            {
                Latitude = reading.Latitude,
                Longitude = reading.Longitude,
                AccuracyMeters = reading.AccuracyMeters,
                Source = LocationSources.Windows
            };
        }
        else
        {
            var reason = reading?.Error;
            if (!settings.LocationExternalLookups)
            {
                return Result.Fail<LocationOutcome>((reason is null ? "" : reason + " ") +
                    "A posição aproximada pelo IP está desligada em Configuração.");
            }
            if (LocationRules.IsPrivateIp(device.PublicIP))
            {
                return Result.Fail<LocationOutcome>((reason is null ? "" : reason + " ") +
                    $"O computador fala com o servidor por um IP interno ({device.PublicIP}), então não dá para estimar pelo IP.");
            }
            var byIp = await LookupIp(device.PublicIP!);
            if (byIp is null)
            {
                return Result.Fail<LocationOutcome>((reason is null ? "" : reason + " ") + "O serviço de localização por IP não respondeu.");
            }
            location = byIp;
            note = (reason is null ? "" : reason + " ") + "Mostrando a posição aproximada pelo IP público (precisão de cidade).";
        }

        location.OrganizationID = device.OrganizationID;
        location.DeviceID = device.ID;
        location.Ip = device.PublicIP;
        location.CapturedAt = DateTimeOffset.Now;
        location.RequestedBy = requestedBy;
        if (settings.LocationExternalLookups && location.Address is null)
        {
            location.Address = await ReverseGeocode(location.Latitude, location.Longitude);
        }

        using var db = _dbFactory.GetContext();
        db.DeviceLocations.Add(location);
        await db.SaveChangesAsync();

        // Guarda só as últimas posições de cada computador.
        var old = (await db.DeviceLocations.Where(x => x.DeviceID == device.ID).ToListAsync())
            .OrderByDescending(x => x.CapturedAt)
            .Skip(KeepPerDevice)
            .ToList();
        if (old.Count > 0)
        {
            db.DeviceLocations.RemoveRange(old);
            await db.SaveChangesAsync();
        }

        _logger.LogInformation("Location of {device} recorded ({source}) by {user}.", device.DeviceName, location.Source, requestedBy ?? "modo perdido");
        return Result.Ok(new LocationOutcome(location, note));
    }

    /// <summary>Chave fixa (derivada do ID do computador) na tabela KeyValueRecords.</summary>
    private static Guid EnableLocationKey(string deviceId) =>
        new(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes("enable-windows-location:" + deviceId)));

    public async Task<bool> GetEnableWindowsLocation(string deviceId)
    {
        using var db = _dbFactory.GetContext();
        var key = EnableLocationKey(deviceId);
        var record = await db.KeyValueRecords.AsNoTracking().FirstOrDefaultAsync(x => x.Key == key);
        return record?.Value == "1";
    }

    public async Task SetEnableWindowsLocation(string deviceId, bool enabled)
    {
        using var db = _dbFactory.GetContext();
        var key = EnableLocationKey(deviceId);
        var record = await db.KeyValueRecords.FirstOrDefaultAsync(x => x.Key == key);
        if (record is null)
        {
            if (!enabled)
            {
                return;
            }
            db.KeyValueRecords.Add(new KeyValueRecord { Key = key, Value = "1" });
        }
        else if (enabled)
        {
            record.Value = "1";
        }
        else
        {
            db.KeyValueRecords.Remove(record);
        }
        await db.SaveChangesAsync();
    }

    public async Task<Dictionary<string, DeviceLostMode>> GetLostModes(string organizationId)
    {
        using var db = _dbFactory.GetContext();
        return await db.DeviceLostModes.AsNoTracking()
            .Where(x => x.OrganizationID == organizationId)
            .ToDictionaryAsync(x => x.DeviceID);
    }

    public async Task SaveLostMode(Device device, LostModeRequest request, string? user)
    {
        using var db = _dbFactory.GetContext();
        var existing = await db.DeviceLostModes.FirstOrDefaultAsync(x => x.DeviceID == device.ID);
        if (!request.Enabled)
        {
            if (existing is not null)
            {
                db.DeviceLostModes.Remove(existing);
                await db.SaveChangesAsync();
            }
            return;
        }
        existing ??= db.DeviceLostModes.Add(new DeviceLostMode { DeviceID = device.ID }).Entity;
        existing.OrganizationID = device.OrganizationID;
        existing.Message = request.Message?.Trim() is { Length: > 0 } message ? message[..Math.Min(400, message.Length)] : null;
        existing.Phone = request.Phone?.Trim() is { Length: > 0 } phone ? phone[..Math.Min(60, phone.Length)] : null;
        existing.EnabledAt = DateTimeOffset.Now;
        existing.EnabledBy = user;
        await db.SaveChangesAsync();
    }

    public async Task TrackLostDevices(CancellationToken cancellationToken)
    {
        List<DeviceLostMode> lost;
        using (var db = _dbFactory.GetContext())
        {
            lost = await db.DeviceLostModes.AsNoTracking().ToListAsync(cancellationToken);
        }

        foreach (var item in lost)
        {
            if (!_sessionCache.TryGetByDeviceId(item.DeviceID, out var device) ||
                !_sessionCache.TryGetConnectionId(item.DeviceID, out var connectionId))
            {
                continue;
            }
            var last = (await GetHistory(item.OrganizationID, item.DeviceID, 1)).FirstOrDefault();
            if (last is not null && DateTimeOffset.Now - last.CapturedAt < LostTrackingInterval)
            {
                continue;
            }

            DeviceLocationReading? reading = null;
            if (_sessionCache.HasCapability(item.DeviceID, AgentCapabilities.Mdm))
            {
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(TimeSpan.FromSeconds(90));
                    reading = await _agentHub.Clients.Client(connectionId).GetLocation(false, timeout.Token);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Could not locate lost device {device}.", item.DeviceID);
                }
            }
            await Record(device, reading, null);
        }
    }

    private async Task<SettingsModel> GetSettings()
    {
        using var scope = _scopeFactory.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IDataService>().GetSettings();
    }

    /// <summary>Posição aproximada pelo IP (ipwho.is: HTTPS, sem chave).</summary>
    private async Task<DeviceLocation?> LookupIp(string ip)
    {
        try
        {
            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            using var json = JsonDocument.Parse(await client.GetStringAsync($"https://ipwho.is/{Uri.EscapeDataString(ip.Trim())}?lang=pt-BR"));
            var root = json.RootElement;
            if (!root.TryGetProperty("success", out var success) || !success.GetBoolean())
            {
                return null;
            }
            var lat = root.GetProperty("latitude").GetDouble();
            var lon = root.GetProperty("longitude").GetDouble();
            if (!LocationRules.IsValidCoordinate(lat, lon))
            {
                return null;
            }
            string? Text(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            var place = string.Join(", ", new[] { Text("city"), Text("region"), Text("country") }.Where(x => !string.IsNullOrWhiteSpace(x)));
            var isp = root.TryGetProperty("connection", out var connection) && connection.TryGetProperty("isp", out var ispValue) ? ispValue.GetString() : null;
            return new DeviceLocation
            {
                Latitude = lat,
                Longitude = lon,
                AccuracyMeters = 5000,
                Source = LocationSources.Ip,
                Address = string.IsNullOrEmpty(place) ? null : (isp is null ? place : $"{place} (provedor {isp})")
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "IP geolocation failed.");
            return null;
        }
    }

    /// <summary>Endereço pela posição (Nominatim do OpenStreetMap, no máximo 1 pedido por segundo).</summary>
    private async Task<string?> ReverseGeocode(double latitude, double longitude)
    {
        await _nominatimLock.WaitAsync();
        try
        {
            var wait = TimeSpan.FromSeconds(1.1) - (DateTimeOffset.Now - _lastNominatimCall);
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait);
            }
            _lastNominatimCall = DateTimeOffset.Now;

            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            var url = string.Create(CultureInfo.InvariantCulture,
                $"https://nominatim.openstreetmap.org/reverse?format=jsonv2&lat={latitude:0.######}&lon={longitude:0.######}&zoom=18&addressdetails=0");
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("Monitaris-selfhosted/1.31 (+https://github.com/MichaelRodriguesOficial/Monitaris)");
            request.Headers.AcceptLanguage.ParseAdd("pt-BR");
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.TryGetProperty("display_name", out var name) && name.GetString() is { Length: > 0 } text
                ? text[..Math.Min(500, text.Length)]
                : null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Reverse geocoding failed.");
            return null;
        }
        finally
        {
            _nominatimLock.Release();
        }
    }
}

/// <summary>Localiza de novo os computadores em modo perdido a cada poucos minutos.</summary>
public class LostModeWorker : BackgroundService
{
    private readonly ILocationService _locations;
    private readonly ILogger<LostModeWorker> _logger;

    public LostModeWorker(ILocationService locations, ILogger<LostModeWorker> logger)
    {
        _locations = locations;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await _locations.TrackLostDevices(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while tracking lost devices.");
            }
        }
    }
}
