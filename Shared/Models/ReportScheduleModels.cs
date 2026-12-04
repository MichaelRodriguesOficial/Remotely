using Remotely.Shared.Entities;
using System;
using System.Linq;

namespace Remotely.Shared.Models;

public static class ReportKinds
{
    public const string Inventory = "inventory";
    public const string Compliance = "compliance";
    public const string Sessions = "sessions";
    public const string Incidents = "incidents";
    public const string Terms = "terms";

    public static readonly string[] All = [Inventory, Compliance, Sessions, Incidents, Terms];

    public static string Label(string? kind) => kind switch
    {
        Inventory => "Inventário de computadores",
        Compliance => "Conformidade de segurança",
        Sessions => "Auditoria de acessos remotos",
        Incidents => "Incidentes do monitoramento",
        Terms => "Aceites do termo de uso",
        _ => kind ?? string.Empty
    };

    public static string Hint(string? kind) => kind switch
    {
        Inventory => "Todos os computadores: usuário, série, modelo, sistema, memória, disco, patrimônio.",
        Compliance => "Nota de segurança de cada computador e o que está fora do padrão.",
        Sessions => "Quem acessou qual computador, quando e por quanto tempo, no período.",
        Incidents => "Incidentes abertos no período (offline, disco, serviço, software...).",
        Terms => "Quem aceitou o termo de uso no período.",
        _ => string.Empty
    };

    public static string Icon(string? kind) => kind switch
    {
        Inventory => "fa-solid fa-boxes-stacked",
        Compliance => "fa-solid fa-clipboard-check",
        Sessions => "fa-solid fa-user-clock",
        Incidents => "fa-solid fa-heart-pulse",
        Terms => "fa-solid fa-file-signature",
        _ => "fa-solid fa-file-lines"
    };

    /// <summary>O relatório é de um período (desde o envio anterior); os outros são uma foto do momento.</summary>
    public static bool UsesPeriod(string? kind) => kind is Sessions or Incidents or Terms;
}

public static class ReportFrequencies
{
    public const string Daily = "daily";
    public const string Weekly = "weekly";
    public const string Monthly = "monthly";

    public static readonly string[] All = [Daily, Weekly, Monthly];

    public static string Label(string? frequency) => frequency switch
    {
        Daily => "Todo dia",
        Weekly => "Toda semana",
        Monthly => "Todo mês",
        _ => frequency ?? string.Empty
    };
}

public static class ReportScheduleRules
{
    private static readonly string[] _days = ["domingo", "segunda", "terça", "quarta", "quinta", "sexta", "sábado"];

    public static string DayName(int day) => _days[Math.Clamp(day, 0, 6)];

    public static string? Validate(ReportSchedule schedule)
    {
        if (string.IsNullOrWhiteSpace(schedule.Name))
        {
            return "Dê um nome ao relatório.";
        }
        if (!ReportKinds.All.Contains(schedule.Kind))
        {
            return "Escolha o relatório.";
        }
        if (!ReportFrequencies.All.Contains(schedule.Frequency))
        {
            return "Escolha a frequência.";
        }
        if (schedule.Hour is < 0 or > 23)
        {
            return "A hora precisa ficar entre 0 e 23.";
        }
        if (schedule.Frequency == ReportFrequencies.Weekly && schedule.Day is < 0 or > 6)
        {
            return "Escolha o dia da semana.";
        }
        if (schedule.Frequency == ReportFrequencies.Monthly && schedule.Day is < 1 or > 28)
        {
            return "Escolha um dia do mês entre 1 e 28.";
        }
        var emails = Monitoring.MonitorLogic.SplitEmails(schedule.EmailTo);
        if (emails.Count == 0 && string.IsNullOrWhiteSpace(schedule.WebhookUrl))
        {
            return "Informe ao menos um e-mail ou um webhook.";
        }
        if (emails.FirstOrDefault(x => !x.Contains('@') || x.StartsWith('@') || x.EndsWith('@')) is { } bad)
        {
            return $"E-mail inválido: {bad}";
        }
        if (!string.IsNullOrWhiteSpace(schedule.WebhookUrl) && !Monitoring.MonitorLogic.IsWebhookUrl(schedule.WebhookUrl))
        {
            return "O webhook precisa ser um endereço http:// ou https:// completo.";
        }
        return null;
    }

    /// <summary>Próximo envio depois de <paramref name="after"/>, no fuso de <paramref name="after"/>.</summary>
    public static DateTimeOffset NextRun(ReportSchedule schedule, DateTimeOffset after)
    {
        var date = after.Date;
        for (var i = 0; i < 400; i++, date = date.AddDays(1))
        {
            var matches = schedule.Frequency switch
            {
                ReportFrequencies.Daily => true,
                ReportFrequencies.Weekly => (int)date.DayOfWeek == schedule.Day,
                ReportFrequencies.Monthly => date.Day == Math.Clamp(schedule.Day, 1, 28),
                _ => false
            };
            if (!matches)
            {
                continue;
            }
            var candidate = new DateTimeOffset(date.AddHours(schedule.Hour), after.Offset);
            if (candidate > after)
            {
                return candidate;
            }
        }
        return after.AddDays(1);
    }

    /// <summary>Início do período coberto pelo envio (desde o envio anterior, ou o tamanho da frequência).</summary>
    public static DateTimeOffset PeriodStart(ReportSchedule schedule, DateTimeOffset now) =>
        schedule.LastRunAt is { } last && last < now && now - last < TimeSpan.FromDays(40)
            ? last
            : schedule.Frequency switch
            {
                ReportFrequencies.Daily => now.AddDays(-1),
                ReportFrequencies.Weekly => now.AddDays(-7),
                _ => now.AddMonths(-1)
            };

    public static string Describe(ReportSchedule schedule)
    {
        var when = schedule.Frequency switch
        {
            ReportFrequencies.Daily => "Todo dia",
            ReportFrequencies.Weekly => $"Toda {DayName(schedule.Day)}{(schedule.Day is 0 or 6 ? "" : "-feira")}".Replace("Toda domingo", "Todo domingo").Replace("Toda sábado", "Todo sábado"),
            ReportFrequencies.Monthly => $"Todo dia {schedule.Day} do mês",
            _ => schedule.Frequency
        };
        return $"{when} às {schedule.Hour:00}h";
    }
}

/// <summary>Corpo JSON do webhook de relatório.</summary>
public sealed class ReportWebhookPayload
{
    public string Event { get; set; } = "report";
    public string ScheduleId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public DateTimeOffset GeneratedAt { get; set; }
    public DateTimeOffset? PeriodStart { get; set; }
    public DateTimeOffset? PeriodEnd { get; set; }
    public string[] Columns { get; set; } = [];
    public string?[][] Rows { get; set; } = [];
}
