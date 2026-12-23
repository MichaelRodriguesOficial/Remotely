using Monitaris.Shared.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Monitaris.Shared.Utilities;

/// <summary>Lê /etc/passwd, /etc/group e /etc/shadow para a aba Contas no Linux.</summary>
public static class LinuxAccountParser
{
    public static readonly string[] AdminGroups = ["sudo", "wheel", "admin"];

    private static readonly string[] _noLoginShells = ["nologin", "false", "sync", "halt", "shutdown"];

    /// <summary>UID_MIN e UID_MAX do /etc/login.defs (padrão 1000 e 60000).</summary>
    public static (int Min, int Max) ReadUidRange(string? loginDefs)
    {
        int Read(string key, int fallback)
        {
            var line = (loginDefs ?? string.Empty).Split('\n')
                .Select(x => x.Trim())
                .FirstOrDefault(x => x.StartsWith(key + " ") || x.StartsWith(key + "\t"));
            var value = line?.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1);
            return int.TryParse(value, out var number) ? number : fallback;
        }
        return (Read("UID_MIN", 1000), Read("UID_MAX", 60000));
    }

    public static List<DeviceLocalUser> Parse(string passwd, string group, string? shadow, int uidMin = 1000, int uidMax = 60000)
    {
        var groups = group.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim().Split(':'))
            .Where(x => x.Length >= 4)
            .Select(x => (Name: x[0], Gid: x[2], Members: x[3].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            .ToList();

        var shadowByName = (shadow ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim().Split(':'))
            .Where(x => x.Length >= 8)
            .GroupBy(x => x[0])
            .ToDictionary(x => x.Key, x => x.First());

        var users = new List<DeviceLocalUser>();
        foreach (var line in passwd.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Trim().Split(':');
            if (fields.Length < 7 || !int.TryParse(fields[2], out var uid))
            {
                continue;
            }
            // Pessoas: root e UIDs da faixa de usuários que podem entrar (o resto é conta de serviço).
            var shell = fields[6].Trim();
            if (uid != 0 && (uid < uidMin || uid > uidMax || _noLoginShells.Any(x => shell.EndsWith("/" + x))))
            {
                continue;
            }

            var name = fields[0];
            var primaryGid = fields[3];
            var memberOf = groups
                .Where(g => g.Members.Contains(name) || g.Gid == primaryGid)
                .Select(g => g.Name)
                .Distinct()
                .OrderBy(x => x)
                .ToList();

            var user = new DeviceLocalUser
            {
                Name = name,
                FullName = fields[4].Split(',')[0] is { Length: > 0 } gecos ? gecos : null,
                Sid = uid.ToString(),
                Description = fields[5],
                Groups = memberOf,
                IsBuiltIn = uid == 0,
                IsAdmin = uid == 0 || memberOf.Any(g => AdminGroups.Contains(g)),
                Enabled = true
            };

            if (shadowByName.TryGetValue(name, out var s))
            {
                var hash = s[1];
                var locked = hash.StartsWith('!') || hash == "*";
                var expired = long.TryParse(s[7], out var expire) && expire > 0 && expire <= DaysSinceEpoch();
                user.Enabled = !locked && !expired;
                user.PasswordNotRequired = hash.Length == 0;
                user.MustChangePassword = s[2] == "0";
                user.PasswordNeverExpires = s[4].Length == 0 || s[4] == "99999" || s[4] == "-1";
                if (long.TryParse(s[2], out var lastChange) && lastChange > 0)
                {
                    user.PasswordLastSet = DateTimeOffset.UnixEpoch.AddDays(lastChange);
                }
            }
            users.Add(user);
        }
        return users.OrderBy(x => x.IsBuiltIn).ThenBy(x => x.Name).ToList();
    }

    /// <summary>"loginctl list-sessions --no-legend": SESSION UID USER [SEAT] [TTY] ...</summary>
    public static List<DeviceUserSession> ParseLoginctl(string output)
    {
        var sessions = new List<DeviceUserSession>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || !int.TryParse(parts[0], out var id) || !int.TryParse(parts[1], out _))
            {
                continue;
            }
            var station = parts.Skip(3).FirstOrDefault(x => x.StartsWith("tty") || x.StartsWith("pts"));
            sessions.Add(new DeviceUserSession
            {
                Id = id,
                UserName = parts[2],
                Station = station,
                IsConsole = parts.Skip(3).Any(x => x.StartsWith("seat")),
                State = parts.Contains("closing") ? "Fechando" : parts.Contains("online") ? "Conectada" : "Ativa"
            });
        }
        return sessions;
    }

    private static long DaysSinceEpoch() => (long)(DateTimeOffset.UtcNow - DateTimeOffset.UnixEpoch).TotalDays;
}
