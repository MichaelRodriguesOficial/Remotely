using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Remotely.Server.Models;

namespace Remotely.Server.Services;

/// <summary>
/// Servidores STUN/TURN para a conexão direta (beta) entre o computador e o navegador do técnico.
/// As credenciais do TURN são temporárias (padrão "TURN REST" do coturn, <c>use-auth-secret</c>):
/// usuário = validade (unix) + ":" + sessão; senha = HMAC-SHA1 do usuário com o segredo do servidor.
/// O segredo nunca sai do servidor.
/// </summary>
public static class RtcIceConfig
{
    private static readonly TimeSpan CredentialLifetime = TimeSpan.FromHours(12);

    /// <summary>JSON para o navegador e para o app de suporte: {"Enabled":bool,"IceServers":[{"Urls":[...],"Username":..,"Credential":..}]}.</summary>
    public static string Build(SettingsModel settings, string sessionTag)
    {
        if (!settings.RemoteControlDirectConnection)
        {
            return JsonSerializer.Serialize(new { Enabled = false, IceServers = Array.Empty<object>() });
        }

        var servers = new List<object>();
        var stun = Split(settings.RtcStunUrls);
        if (stun.Length > 0)
        {
            servers.Add(new { Urls = stun, Username = (string?)null, Credential = (string?)null });
        }

        var turn = Split(settings.RtcTurnUrls);
        if (turn.Length > 0 && !string.IsNullOrWhiteSpace(settings.RtcTurnSecret))
        {
            var expires = DateTimeOffset.UtcNow.Add(CredentialLifetime).ToUnixTimeSeconds();
            var tag = new string(sessionTag.Where(char.IsLetterOrDigit).Take(32).ToArray());
            var username = $"{expires}:{(tag.Length > 0 ? tag : "remotely")}";
            using var hmac = new HMACSHA1(Encoding.UTF8.GetBytes(settings.RtcTurnSecret));
            var credential = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(username)));
            servers.Add(new { Urls = turn, Username = username, Credential = credential });
        }

        return JsonSerializer.Serialize(new { Enabled = true, IceServers = servers });
    }

    private static string[] Split(string? value) =>
        (value ?? string.Empty)
            .Split([',', ';', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.StartsWith("stun:", StringComparison.OrdinalIgnoreCase) ||
                        x.StartsWith("turn:", StringComparison.OrdinalIgnoreCase) ||
                        x.StartsWith("turns:", StringComparison.OrdinalIgnoreCase))
            .Take(6)
            .ToArray();
}
