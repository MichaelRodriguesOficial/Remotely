using Monitaris.Shared.Entities;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace Monitaris.Server.Services;

public interface IAgentHubSessionCache
{
    void AddOrUpdateByConnectionId(string connectionId, Device device);
    IEnumerable<string> FilterDevicesByOnlineStatus(IEnumerable<string> deviceIds, bool isOnline);

    ICollection<Device> GetAllDevices();
    IEnumerable<string> GetConnectionIdsByDeviceIds(IEnumerable<string> deviceIds);
    bool TryGetByDeviceId(string deviceId, [NotNullWhen(true)] out Device? device);
    bool TryGetConnectionId(string deviceId, [NotNullWhen(true)] out string? serviceConnectionId);
    bool TryRemoveByConnectionId(string connectionId, [NotNullWhen(true)] out Device? device);

    /// <summary>Recursos que o agente anunciou ao conectar (<see cref="AgentCapabilities"/>).</summary>
    void SetCapabilities(string deviceId, string[]? capabilities);

    /// <summary>Agentes antigos não anunciam nada: o recurso novo só é usado com quem avisou que tem.</summary>
    bool HasCapability(string deviceId, string capability);
}

public class AgentHubSessionCache : IAgentHubSessionCache
{

    private readonly ConcurrentDictionary<string, Device> _connectionIdToDeviceLookup = new();
    private readonly ConcurrentDictionary<string, string> _deviceIdToConnectionIdLookup = new();
    private readonly ConcurrentDictionary<string, string[]> _capabilities = new();

    public void AddOrUpdateByConnectionId(string connectionId, Device device)
    {
        _connectionIdToDeviceLookup.AddOrUpdate(connectionId, device, (k, v) => device);
        _deviceIdToConnectionIdLookup.AddOrUpdate(device.ID, connectionId, (k, v) => connectionId);
    }

    public IEnumerable<string> FilterDevicesByOnlineStatus(IEnumerable<string> deviceIds, bool isOnline)
    {
        foreach (var deviceId in deviceIds)
        {
            var result = TryGetConnectionId(deviceId, out _);
            if (result == isOnline)
            {
                yield return deviceId;
            }
        }
    }

    public ICollection<Device> GetAllDevices() => _connectionIdToDeviceLookup.Values;

    public IEnumerable<string> GetConnectionIdsByDeviceIds(IEnumerable<string> deviceIds)
    {
        foreach (var deviceId in deviceIds)
        {
            if (TryGetConnectionId(deviceId, out var connectionId))
            {
                yield return connectionId;
            }
        }
    }

    public bool TryGetByDeviceId(string deviceId, [NotNullWhen(true)] out Device? device)
    {
        if (_deviceIdToConnectionIdLookup.TryGetValue(deviceId, out var connectionId) &&
            _connectionIdToDeviceLookup.TryGetValue(connectionId, out device))
        {
            return true;
        }
        device = default;
        return false;
    }

    public bool TryGetConnectionId(string deviceId, [NotNullWhen(true)] out string? serviceConnectionId)
    {
        return _deviceIdToConnectionIdLookup.TryGetValue(deviceId, out serviceConnectionId);
    }

    public bool TryRemoveByConnectionId(string connectionId, [NotNullWhen(true)] out Device? device)
    {
        if (_connectionIdToDeviceLookup.TryRemove(connectionId, out var lookupResult))
        {
            device = lookupResult;
            // Se o agente já reconectou por outra conexão, a nova continua valendo.
            if (_deviceIdToConnectionIdLookup.TryRemove(new KeyValuePair<string, string>(lookupResult.ID, connectionId)))
            {
                _capabilities.TryRemove(lookupResult.ID, out _);
            }
            return true;
        }

        device = null;
        return false;
    }

    public void SetCapabilities(string deviceId, string[]? capabilities)
    {
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            _capabilities[deviceId] = capabilities ?? [];
        }
    }

    public bool HasCapability(string deviceId, string capability) =>
        _capabilities.TryGetValue(deviceId, out var capabilities) &&
        capabilities.Contains(capability, StringComparer.OrdinalIgnoreCase);
}
