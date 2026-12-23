using Monitaris.Shared.Entities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;

namespace Monitaris.Shared.Models.Monitoring;

public static class MonitorKinds
{
    public const string Offline = "offline";
    public const string Disk = "disk";
    public const string Cpu = "cpu";
    public const string Memory = "memory";
    public const string Service = "service";
    public const string Battery = "battery";
    public const string SoftwareForbidden = "software-forbidden";
    public const string SoftwareRequired = "software-required";
    public const string Geofence = "geofence";

    public static readonly string[] All = [Offline, Disk, Cpu, Memory, Service, Battery, SoftwareForbidden, SoftwareRequired, Geofence];

    public static bool IsKnown(string? kind) => All.Contains(kind);

    public static string Label(string? kind) => kind switch
    {
        Offline => "Computador offline",
        Disk => "Pouco espaço em disco",
        Cpu => "CPU alta",
        Memory => "Memória alta",
        Service => "Serviço parado",
        Battery => "Bateria gasta",
        SoftwareForbidden => "Software proibido instalado",
        SoftwareRequired => "Software obrigatório ausente",
        Geofence => "Fora da área no mapa",
        _ => kind ?? string.Empty
    };

    public static string Icon(string? kind) => kind switch
    {
        Offline => "fa-solid fa-plug-circle-xmark",
        Disk => "fa-solid fa-hard-drive",
        Cpu => "fa-solid fa-microchip",
        Memory => "fa-solid fa-memory",
        Service => "fa-solid fa-gears",
        Battery => "fa-solid fa-battery-quarter",
        SoftwareForbidden => "fa-solid fa-ban",
        SoftwareRequired => "fa-solid fa-puzzle-piece",
        Geofence => "fa-solid fa-draw-polygon",
        _ => "fa-solid fa-bell"
    };

    /// <summary>A regra usa limite em %.</summary>
    public static bool UsesThreshold(string? kind) => kind is Disk or Cpu or Memory or Battery;

    /// <summary>A regra usa a lista de programas em <c>Target</c>.</summary>
    public static bool UsesSoftware(string? kind) => kind is SoftwareForbidden or SoftwareRequired;

    /// <summary>Valores sugeridos ao criar uma regra.</summary>
    public static (double Threshold, int Minutes) Defaults(string? kind) => kind switch
    {
        Offline => (0, 30),
        Disk => (10, 0),
        Cpu => (90, 15),
        Memory => (90, 15),
        Service => (0, 5),
        Battery => (60, 0),
        SoftwareForbidden => (0, 0),
        SoftwareRequired => (0, 0),
        Geofence => (5, 30),
        _ => (0, 0)
    };
}

public static class MonitorSeverities
{
    public const string Info = "info";
    public const string Warning = "warning";
    public const string Critical = "critical";

    public static readonly string[] All = [Info, Warning, Critical];

    public static string Label(string? severity) => severity switch
    {
        Info => "Informação",
        Warning => "Atenção",
        Critical => "Crítico",
        _ => severity ?? string.Empty
    };
}

/// <summary>Eventos enviados ao webhook.</summary>
public static class MonitorEvents
{
    public const string Opened = "incident.opened";
    public const string Reminder = "incident.reminder";
    public const string Resolved = "incident.resolved";
    public const string Test = "test";

    public static string Label(string? @event) => @event switch
    {
        Opened => "Novo incidente",
        Reminder => "Continua",
        Resolved => "Resolvido",
        Test => "Teste",
        _ => @event ?? string.Empty
    };
}

/// <summary>Situação atual de um computador, lida do banco (e, para serviços, do agente).</summary>
public sealed record MonitorSnapshot(
    bool IsOnline,
    DateTimeOffset LastOnline,
    double CpuPercent,
    double? MemoryPercent,
    double? DiskFreePercent,
    string? ServiceState,
    double? BatteryHealthPercent = null,
    IReadOnlyCollection<string>? Software = null,
    MonitorPosition? Position = null);

/// <summary>Última posição conhecida do computador.</summary>
public sealed record MonitorPosition(double Latitude, double Longitude, DateTimeOffset CapturedAt);

public sealed record MonitorCheck(bool Breached, double? Value, string Message);

/// <summary>Corpo JSON do webhook (qualquer automação: Zapier, Make, Teams via Power Automate...).</summary>
public sealed class MonitorWebhookPayload
{
    public string Event { get; set; } = MonitorEvents.Test;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTimeOffset SentAt { get; set; }
    public MonitorWebhookRule Rule { get; set; } = new();
    public MonitorWebhookDevice Device { get; set; } = new();
    public MonitorWebhookIncident Incident { get; set; } = new();
}

public sealed class MonitorWebhookRule
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public double? Threshold { get; set; }
    public int Minutes { get; set; }
    public string? Target { get; set; }
}

public sealed class MonitorWebhookDevice
{
    public string Id { get; set; } = string.Empty;
    public string? Name { get; set; }
    public string? Alias { get; set; }
    public string? Group { get; set; }
    public string? Platform { get; set; }
    public string? OperatingSystem { get; set; }
    public string? LastUser { get; set; }
    public string? Url { get; set; }
}

public sealed class MonitorWebhookIncident
{
    public string Id { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public double? Value { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? OpenedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public int DurationMinutes { get; set; }
}

/// <summary>Regras puras do monitoramento (sem banco), usadas pelo servidor e pelos testes.</summary>
public static class MonitorLogic
{
    public const string SignatureHeader = "X-Monitaris-Signature";
    public const string EventHeader = "X-Monitaris-Event";

    /// <summary>Nomes de antes da troca de nome: continuam indo junto, para não quebrar fluxos do n8n já prontos.</summary>
    public const string LegacySignatureHeader = "X-Remotely-Signature";
    public const string LegacyEventHeader = "X-Remotely-Event";

    /// <summary>Confere a regra antes de salvar. Devolve a primeira mensagem de erro, ou null.</summary>
    public static string? Validate(MonitorRule rule)
    {
        if (string.IsNullOrWhiteSpace(rule.Name))
        {
            return "Dê um nome à regra.";
        }
        if (!MonitorKinds.IsKnown(rule.Kind))
        {
            return "Escolha o que vigiar.";
        }
        if (!MonitorSeverities.All.Contains(rule.Severity))
        {
            return "Escolha a gravidade.";
        }
        if (MonitorKinds.UsesThreshold(rule.Kind) && (rule.Threshold <= 0 || rule.Threshold >= 100))
        {
            return "O limite precisa ficar entre 1% e 99%.";
        }
        if (rule.Kind == MonitorKinds.Service && string.IsNullOrWhiteSpace(rule.Target))
        {
            return "Digite o nome do serviço (ex.: Spooler).";
        }
        if (MonitorKinds.UsesSoftware(rule.Kind) && SplitSoftware(rule.Target).Count == 0)
        {
            return "Digite ao menos um programa (ex.: AnyDesk, TeamViewer).";
        }
        if (rule.Target?.Length > 256)
        {
            return "A lista ficou longa demais (até 256 caracteres). Crie outra regra.";
        }
        if (rule.Kind == MonitorKinds.Geofence)
        {
            if (ParseCenter(rule.Target) is null)
            {
                return "Escolha o centro da área no mapa (latitude e longitude).";
            }
            if (rule.Threshold is < 0.1 or > 5000)
            {
                return "O raio precisa ficar entre 0,1 e 5000 km.";
            }
        }
        if (rule.Minutes is < 0 or > 10080)
        {
            return "O tempo precisa ficar entre 0 e 10080 minutos (7 dias).";
        }
        if (rule.Kind == MonitorKinds.Offline && rule.Minutes < 5)
        {
            return "Para offline, use ao menos 5 minutos (evita avisos em reinícios).";
        }
        if (rule.RemindMinutes is < 0 or > 10080 || rule.RemindMinutes is > 0 and < 15)
        {
            return "Lembrete: 0 (nunca) ou de 15 a 10080 minutos.";
        }
        if (!rule.CreateAlert && SplitEmails(rule.EmailTo).Count == 0 && string.IsNullOrWhiteSpace(rule.WebhookUrl))
        {
            return "Escolha ao menos um aviso: alerta no painel, e-mail ou webhook.";
        }
        if (SplitEmails(rule.EmailTo).FirstOrDefault(x => !IsEmail(x)) is { } badEmail)
        {
            return $"E-mail inválido: {badEmail}";
        }
        if (!string.IsNullOrWhiteSpace(rule.WebhookUrl) && !IsWebhookUrl(rule.WebhookUrl))
        {
            return "O webhook precisa ser um endereço http:// ou https:// completo.";
        }
        return null;
    }

    public static List<string> SplitEmails(string? text) =>
        (text ?? string.Empty)
            .Split([',', ';', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static bool IsEmail(string text)
    {
        try
        {
            return new MailAddress(text).Address.Equals(text, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsWebhookUrl(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
        !string.IsNullOrEmpty(uri.Host);

    /// <summary>
    /// Avalia a regra. Offline já considera o tempo (há quanto tempo está offline);
    /// nos outros tipos, o tempo mínimo é contado pelo incidente pendente.
    /// Devolve null quando não dá para avaliar agora (ex.: computador offline para regra de CPU).
    /// </summary>
    public static MonitorCheck? Evaluate(MonitorRule rule, MonitorSnapshot snapshot, DateTimeOffset now)
    {
        static string P(double value) => value.ToString("0", CultureInfo.InvariantCulture) + "%";

        if (rule.Kind == MonitorKinds.Offline)
        {
            if (snapshot.IsOnline)
            {
                return new MonitorCheck(false, null, "Online");
            }
            var minutes = Math.Max(0, (now - snapshot.LastOnline).TotalMinutes);
            return new MonitorCheck(minutes >= rule.Minutes, Math.Round(minutes), $"Offline há {Duration(minutes)}");
        }

        switch (rule.Kind)
        {
            case MonitorKinds.Battery:
                if (snapshot.BatteryHealthPercent is not { } health)
                {
                    return null;
                }
                return new MonitorCheck(health < rule.Threshold, Math.Round(health, 1),
                    $"Bateria com {P(Math.Min(100, health))} da capacidade original (mínimo {P(rule.Threshold)})");
            case MonitorKinds.SoftwareForbidden:
            {
                if (snapshot.Software is null)
                {
                    return null;
                }
                var found = MatchSoftware(rule.Target, snapshot.Software);
                return new MonitorCheck(found.Count > 0, found.Count,
                    found.Count > 0 ? $"Instalado: {Join(found)}" : "Nenhum programa proibido");
            }
            case MonitorKinds.SoftwareRequired:
            {
                if (snapshot.Software is null)
                {
                    return null;
                }
                var missing = MissingSoftware(rule.Target, snapshot.Software);
                return new MonitorCheck(missing.Count > 0, missing.Count,
                    missing.Count > 0 ? $"Falta instalar: {Join(missing)}" : "Todos os programas obrigatórios instalados");
            }
            case MonitorKinds.Geofence:
            {
                if (snapshot.Position is not { } position || ParseCenter(rule.Target) is not { } center)
                {
                    return null;
                }
                var km = DistanceKm(center.Latitude, center.Longitude, position.Latitude, position.Longitude);
                var where = $"{Km(km)} do centro (raio {Km(rule.Threshold)}), posição de {position.CapturedAt.ToLocalTime():dd/MM HH:mm}";
                return new MonitorCheck(km > rule.Threshold, Math.Round(km, 2),
                    km > rule.Threshold ? $"Fora da área: a {where}" : $"Dentro da área: a {where}");
            }
        }

        if (!snapshot.IsOnline)
        {
            return null;
        }

        switch (rule.Kind)
        {
            case MonitorKinds.Cpu:
                return new MonitorCheck(snapshot.CpuPercent > rule.Threshold, Math.Round(snapshot.CpuPercent, 1),
                    $"CPU em {P(snapshot.CpuPercent)} (limite {P(rule.Threshold)})");
            case MonitorKinds.Memory when snapshot.MemoryPercent is { } memory:
                return new MonitorCheck(memory > rule.Threshold, Math.Round(memory, 1),
                    $"Memória em {P(memory)} (limite {P(rule.Threshold)})");
            case MonitorKinds.Disk when snapshot.DiskFreePercent is { } free:
                return new MonitorCheck(free < rule.Threshold, Math.Round(free, 1),
                    $"Disco com {P(free)} livre (mínimo {P(rule.Threshold)})");
            case MonitorKinds.Service when snapshot.ServiceState is { } state:
                var running = state == Protocol.ServiceStates.Running;
                return new MonitorCheck(!running, null,
                    running ? $"Serviço {rule.Target} rodando" : $"Serviço {rule.Target} {StateLabel(state)}");
            default:
                return null;
        }
    }

    /// <summary>Programas da lista da regra (vírgula, ponto e vírgula ou uma por linha). Aceita * como curinga.</summary>
    public static List<string> SplitSoftware(string? text) =>
        (text ?? string.Empty)
            .Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.Trim('*').Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// O nome do programa instalado bate com o padrão? Sem curinga, basta conter o texto ("AnyDesk" acha "AnyDesk 8.0").
    /// Com *, segue o curinga ("Microsoft 365*").
    /// </summary>
    public static bool SoftwareMatches(string pattern, string installedName)
    {
        if (!pattern.Contains('*'))
        {
            return installedName.Contains(pattern, StringComparison.OrdinalIgnoreCase);
        }
        var regex = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*") + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(installedName, regex, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    /// <summary>Programas instalados que batem com algum padrão (nomes como estão no computador).</summary>
    public static List<string> MatchSoftware(string? patterns, IEnumerable<string> installed)
    {
        var list = SplitSoftware(patterns);
        return installed
            .Where(name => list.Any(p => SoftwareMatches(p, name)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Padrões da lista sem nenhum programa instalado correspondente.</summary>
    public static List<string> MissingSoftware(string? patterns, IReadOnlyCollection<string> installed) =>
        SplitSoftware(patterns).Where(p => !installed.Any(name => SoftwareMatches(p, name))).ToList();

    /// <summary>"lat,lon" (ponto decimal) do centro da área.</summary>
    public static (double Latitude, double Longitude)? ParseCenter(string? text)
    {
        var parts = (text ?? string.Empty).Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 2 &&
            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) &&
            lat is >= -90 and <= 90 && lon is >= -180 and <= 180)
        {
            return (lat, lon);
        }
        return null;
    }

    public static string FormatCenter(double latitude, double longitude) =>
        string.Create(CultureInfo.InvariantCulture, $"{latitude:0.######},{longitude:0.######}");

    /// <summary>Distância em km entre dois pontos (fórmula de haversine).</summary>
    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371.0088;
        static double Rad(double deg) => deg * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLon = Rad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    private static string Km(double km) => km < 1
        ? $"{Math.Round(km * 1000).ToString("0", CultureInfo.GetCultureInfo("pt-BR"))} m"
        : $"{km.ToString(km < 10 ? "0.0" : "0", CultureInfo.GetCultureInfo("pt-BR"))} km";

    private static string Join(IReadOnlyList<string> items) =>
        items.Count <= 5 ? string.Join(", ", items) : string.Join(", ", items.Take(5)) + $" e mais {items.Count - 5}";

    /// <summary>Tempo que a condição precisa durar antes de virar incidente (offline já conta pelo LastOnline).</summary>
    public static TimeSpan PendingFor(MonitorRule rule) =>
        rule.Kind == MonitorKinds.Offline ? TimeSpan.Zero : TimeSpan.FromMinutes(Math.Max(0, rule.Minutes));

    public static bool AppliesTo(MonitorRule rule, Device device) =>
        string.IsNullOrEmpty(rule.DeviceGroupID) || rule.DeviceGroupID == device.DeviceGroupID;

    public static bool IsActive(MaintenanceWindow window, DateTimeOffset now) =>
        window.StartsAt <= now && (window.EndsAt is null || window.EndsAt > now);

    /// <summary>O computador está em manutenção (ele mesmo ou o grupo dele).</summary>
    public static MaintenanceWindow? ActiveMaintenance(IEnumerable<MaintenanceWindow> windows, string deviceId, string? groupId, DateTimeOffset now) =>
        windows
            .Where(x => IsActive(x, now) &&
                (x.DeviceID == deviceId || (!string.IsNullOrEmpty(groupId) && x.DeviceGroupID == groupId)))
            .OrderBy(x => x.EndsAt ?? DateTimeOffset.MaxValue)
            .LastOrDefault();

    /// <summary>"sha256=..." do corpo com o segredo, como no GitHub.</summary>
    public static string Sign(string secret, string body)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    }

    public static string Duration(double minutes) => minutes switch
    {
        < 1 => "menos de 1 minuto",
        < 60 => $"{(int)minutes} min",
        < 1440 => $"{(int)(minutes / 60)} h {(int)(minutes % 60):00} min",
        _ => $"{(int)(minutes / 1440)} dia(s) e {(int)(minutes % 1440 / 60)} h"
    };

    /// <summary>Resumo da regra em linguagem simples ("CPU acima de 90% por 15 min").</summary>
    public static string Describe(MonitorRule rule)
    {
        var time = rule.Minutes > 0 ? $" por {Duration(rule.Minutes)}" : string.Empty;
        return rule.Kind switch
        {
            MonitorKinds.Offline => $"Offline há mais de {Duration(rule.Minutes)}",
            MonitorKinds.Disk => $"Disco com menos de {rule.Threshold.ToString(CultureInfo.InvariantCulture)}% livre{time}",
            MonitorKinds.Cpu => $"CPU acima de {rule.Threshold.ToString(CultureInfo.InvariantCulture)}%{time}",
            MonitorKinds.Memory => $"Memória acima de {rule.Threshold.ToString(CultureInfo.InvariantCulture)}%{time}",
            MonitorKinds.Service => $"Serviço \"{rule.Target}\" parado{time}",
            MonitorKinds.Battery => $"Bateria com menos de {rule.Threshold.ToString(CultureInfo.InvariantCulture)}% da capacidade original",
            MonitorKinds.SoftwareForbidden => $"Instalado: {string.Join(", ", SplitSoftware(rule.Target))}{time}",
            MonitorKinds.SoftwareRequired => $"Faltando: {string.Join(", ", SplitSoftware(rule.Target))}{time}",
            MonitorKinds.Geofence => $"Mais de {Km(rule.Threshold)} do centro da área{time}",
            _ => rule.Kind
        };
    }

    private static string StateLabel(string state) => state switch
    {
        Protocol.ServiceStates.Stopped => "parado",
        Protocol.ServiceStates.Starting => "iniciando",
        Protocol.ServiceStates.Stopping => "parando",
        Protocol.ServiceStates.Paused => "pausado",
        Protocol.ServiceStates.Failed => "com falha",
        _ => state.ToLowerInvariant()
    };
}
