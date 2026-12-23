using Monitaris.Shared.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace Monitaris.Server.Services;

/// <summary>
/// Token curto entregue aos agentes junto com uma ordem (rodar script, enviar ou baixar arquivo).
/// Ele fica amarrado aos computadores que receberam a ordem: quem usa o token só fala por eles
/// (ver <see cref="Auth.ExpiringTokenFilter"/> e o envio de resultados de script).
/// </summary>
public sealed record ExpiringToken(DateTimeOffset Expiration, IReadOnlySet<string>? DeviceIds);

public interface IExpiringTokenService
{
    /// <param name="deviceIds">Computadores que podem usar o token. Vazio = sem computador definido.</param>
    string GetToken(DateTimeOffset expiration, IEnumerable<string>? deviceIds = null);
    bool TryGetExpiration(string secret, out DateTimeOffset tokenExpiration);
    bool TryGetToken(string secret, out ExpiringToken token);
}

public class ExpiringTokenService : IExpiringTokenService
{
    private static readonly MemoryCache _tokenCache = new(new MemoryCacheOptions());

    public string GetToken(DateTimeOffset expiration, IEnumerable<string>? deviceIds = null)
    {
        var secret = RandomGenerator.GenerateString(36);
        var devices = deviceIds?
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _tokenCache.Set(secret, new ExpiringToken(expiration, devices is { Count: > 0 } ? devices : null), expiration);
        return secret;
    }

    public bool TryGetExpiration(string secret, out DateTimeOffset tokenExpiration)
    {
        tokenExpiration = default;
        if (!TryGetToken(secret, out var token))
        {
            return false;
        }
        tokenExpiration = token.Expiration;
        return true;
    }

    public bool TryGetToken(string secret, out ExpiringToken token)
    {
        token = null!;
        if (string.IsNullOrWhiteSpace(secret) || !_tokenCache.TryGetValue(secret, out ExpiringToken? found) || found is null)
        {
            return false;
        }
        token = found;
        return true;
    }
}
