using Monitaris.Server.Data;
using Monitaris.Server.Extensions;
using System.Text.Json;

namespace Monitaris.Server.Services;

/// <summary>
/// Computadores e organizações cujo agente deve se desinstalar. Quem está online recebe a ordem na hora;
/// quem está desligado recebe quando voltar a conectar (vale por um ano).
/// </summary>
public interface IUninstallQueue
{
    Task AddDevices(IEnumerable<string> deviceIds);

    Task AddOrganization(string organizationId);

    /// <summary>O agente deste computador (ou desta organização) deve se desinstalar.</summary>
    Task<bool> ShouldUninstall(string? deviceId, string? organizationId);

    /// <summary>Um computador instalado de novo sai da fila (ex.: desinstalou e reinstalou de propósito).</summary>
    Task RemoveDevice(string deviceId);
}

public class UninstallQueue(IAppDbFactory dbFactory, ILogger<UninstallQueue> logger) : IUninstallQueue
{
    public static readonly Guid DbKey = Guid.Parse("3c0b1f6e-5d2a-4e8b-9a7c-0f4e2d1b6a59");
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(365);
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private Data? _cache;

    public sealed class Data
    {
        public Dictionary<string, DateTimeOffset> Devices { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, DateTimeOffset> Organizations { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public Task AddDevices(IEnumerable<string> deviceIds) =>
        Change(data =>
        {
            foreach (var id in deviceIds.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                data.Devices[id] = DateTimeOffset.Now;
            }
        });

    public Task AddOrganization(string organizationId) =>
        Change(data => data.Organizations[organizationId] = DateTimeOffset.Now);

    public Task RemoveDevice(string deviceId) =>
        Change(data => data.Devices.Remove(deviceId));

    public async Task<bool> ShouldUninstall(string? deviceId, string? organizationId)
    {
        var data = await Load();
        return !string.IsNullOrWhiteSpace(deviceId) && data.Devices.ContainsKey(deviceId) ||
               !string.IsNullOrWhiteSpace(organizationId) && data.Organizations.ContainsKey(organizationId);
    }

    private async Task<Data> Load()
    {
        if (_cache is { } cached)
        {
            return cached;
        }
        await _lock.WaitAsync();
        try
        {
            if (_cache is null)
            {
                using var db = dbFactory.GetContext();
                _cache = await db.GetJsonRecord<Data>(DbKey, _json) ?? new Data();
                _cache.Devices = new(_cache.Devices, StringComparer.OrdinalIgnoreCase);
                _cache.Organizations = new(_cache.Organizations, StringComparer.OrdinalIgnoreCase);
            }
            return _cache;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task Change(Action<Data> change)
    {
        await Load();
        await _lock.WaitAsync();
        try
        {
            var data = _cache!;
            change(data);
            var cutoff = DateTimeOffset.Now - Lifetime;
            foreach (var key in data.Devices.Where(x => x.Value < cutoff).Select(x => x.Key).ToList())
            {
                data.Devices.Remove(key);
            }
            foreach (var key in data.Organizations.Where(x => x.Value < cutoff).Select(x => x.Key).ToList())
            {
                data.Organizations.Remove(key);
            }
            using var db = dbFactory.GetContext();
            await db.SaveJsonRecord(DbKey, data, _json);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error while saving the uninstall queue.");
        }
        finally
        {
            _lock.Release();
        }
    }
}
