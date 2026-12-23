using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Monitaris.Server.Data;
using Monitaris.Server.Models;
using Monitaris.Shared.Entities;

namespace Monitaris.Server.Extensions;

public static class AppDbExtensions
{
    public static async Task<SettingsModel> GetAppSettings(this AppDb dbContext)
    {
        var settings = await dbContext.GetJsonRecord<SettingsModel>(SettingsModel.DbKey) ?? new SettingsModel();
        return settings.Normalize();
    }

    public static Task SaveAppSettings(this AppDb dbContext, SettingsModel settings) =>
        dbContext.SaveJsonRecord(SettingsModel.DbKey, settings.Normalize());

    /// <summary>Lê um registro de configuração guardado como JSON (null se não existe).</summary>
    public static async Task<T?> GetJsonRecord<T>(this AppDb dbContext, Guid key, JsonSerializerOptions? options = null)
    {
        var record = await dbContext.KeyValueRecords.AsNoTracking().FirstOrDefaultAsync(x => x.Key == key);
        return string.IsNullOrWhiteSpace(record?.Value)
            ? default
            : JsonSerializer.Deserialize<T>(record.Value, options);
    }

    /// <summary>Grava (cria ou substitui) um registro de configuração como JSON.</summary>
    public static async Task SaveJsonRecord<T>(this AppDb dbContext, Guid key, T value, JsonSerializerOptions? options = null)
    {
        var json = JsonSerializer.Serialize(value, options);
        var record = await dbContext.KeyValueRecords.FirstOrDefaultAsync(x => x.Key == key);
        if (record is null)
        {
            await dbContext.KeyValueRecords.AddAsync(new KeyValueRecord { Key = key, Value = json });
        }
        else
        {
            record.Value = json;
        }
        await dbContext.SaveChangesAsync();
    }
}
