using Remotely.Shared.Entities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;

namespace Remotely.Shared.Models.Monitoring;

public static class MonitorKinds
{
    public const string Offline = "offline";
    public const string Disk = "disk";
    public const string Cpu = "cpu";
    public const string Memory = "memory";
    public const string Service = "service";

    public static readonly string[] All = [Offline, Disk, Cpu, Memory, Service];

    public static bool IsKnown(string? kind) => All.Contains(kind);

    public static string Label(string? kind) => kind switch
    {
        Offline => "Computador offline",
        Disk => "Pouco espaço em disco",
        Cpu => "CPU alta",
        Memory => "Memória alta",
        Service => "Serviço parado",
        _ => kind ?? string.Empty
    };

    public static string Icon(string? kind) => kind switch
    {
        Offline => "fa-solid fa-plug-circle-xmark",
        Disk => "fa-solid fa-hard-drive",
        Cpu => "fa-solid fa-microchip",
        Memory => "fa-solid fa-memory",
        Service => "fa-solid fa-gears",
        _ => "fa-solid fa-bell"
    };

    /// <summary>A regra usa limite em %.</summary>
    public static bool UsesThreshold(string? kind) => kind is Disk or Cpu or Memory;

    /// <summary>Valores sugeridos ao criar uma regra.</summary>
    public static (double Threshold, int Minutes) Defaults(string? kind) => kind switch
    {
        Offline => (0, 30),
        Disk => (10, 0),
        Cpu => (90, 15),
        Memory => (90, 15),
        Service => (0, 5),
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
    string? ServiceState);

public sealed record MonitorCheck(bool Breached, double? Value, string Message);

/// <summary>Corpo JSON do webhook (n8n, Zapier, Teams via Power Automate...).</summary>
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
    public const string SignatureHeader = "X-Remotely-Signature";
    public const string EventHeader = "X-Remotely-Event";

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
