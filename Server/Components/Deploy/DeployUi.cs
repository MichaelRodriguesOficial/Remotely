using Monitaris.Server.Services.Deploy;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Enums;
using Monitaris.Shared.Models.Deploy;
using System.Globalization;

namespace Monitaris.Server.Components.Deploy;

/// <summary>Situação de uma implantação como a Atividade mostra.</summary>
public enum DeployJobView
{
    Running,
    Scheduled,
    Done,
    Paused,
    Canceled
}

/// <summary>Textos e regras de tela da área Deploy.</summary>
public static class DeployUi
{
    public static DeployJobView ViewOf(DeployJobSummary summary, DateTimeOffset now)
    {
        var job = summary.Job;
        return job.Status switch
        {
            DeployJobStatuses.Canceled => DeployJobView.Canceled,
            DeployJobStatuses.Paused => DeployJobView.Paused,
            DeployJobStatuses.Finished => DeployJobView.Done,
            _ when job.StartAt > now => DeployJobView.Scheduled,
            _ when summary.InProgress > 0 => DeployJobView.Running,
            _ when summary.Waiting > 0 => DeployJobView.Running,
            _ when job.RepeatInterval is not null => DeployJobView.Scheduled,
            _ => DeployJobView.Done
        };
    }

    /// <summary>Precisa de atenção: algum computador terminou com erro.</summary>
    public static bool HasErrors(DeployJobSummary summary) =>
        summary.Failed > 0 && summary.Job.Status != DeployJobStatuses.Canceled;

    /// <summary>Texto do selo, considerando erros: "Terminou com erro" em vez de "Concluída".</summary>
    public static string Label(DeployJobSummary summary, DeployJobView view) =>
        view == DeployJobView.Done && HasErrors(summary) ? "Terminou com erro" : Label(view);

    public static string ChipClass(DeployJobSummary summary, DeployJobView view) =>
        view == DeployJobView.Done && HasErrors(summary) ? "fail" : ChipClass(view);

    public static string Label(DeployJobView view) => view switch
    {
        DeployJobView.Running => "Em andamento",
        DeployJobView.Scheduled => "Agendada",
        DeployJobView.Done => "Concluída",
        DeployJobView.Paused => "Pausada",
        _ => "Cancelada"
    };

    public static string ChipClass(DeployJobView view) => view switch
    {
        DeployJobView.Running => "run",
        DeployJobView.Scheduled => "wait",
        DeployJobView.Done => "ok",
        DeployJobView.Paused => "",
        _ => ""
    };

    public static string TargetChipClass(string status) => status switch
    {
        DeployTargetStatuses.Succeeded or DeployTargetStatuses.Skipped => "ok",
        DeployTargetStatuses.Failed => "fail",
        DeployTargetStatuses.Retrying or DeployTargetStatuses.Pending => "wait",
        _ when DeployTargetStatuses.IsInProgress(status) => "run",
        _ => ""
    };

    public static string KindIcon(DeployJob job) => job.Kind == DeployJobKinds.Script
        ? "fa-solid fa-terminal"
        : job.Operation == DeployOperations.Uninstall ? "fa-solid fa-eraser" : "fa-solid fa-box-open";

    /// <summary>"Pacote Google Chrome 124 · instalar" / "Script · Bash".</summary>
    public static string WhatText(DeployJob job)
    {
        if (job.Kind == DeployJobKinds.Script)
        {
            var shell = DeployService.ReadDefinition(job.Definition).Install.Actions.FirstOrDefault()?.Shell;
            return shell is null ? "Script" : $"Script {EnumLabels.Get(shell.Value)}";
        }
        var version = string.IsNullOrWhiteSpace(job.PackageVersion) ? "" : $" {job.PackageVersion}";
        return $"{DeployOperations.Label(job.Operation)} pacote {job.PackageName}{version}";
    }

    /// <summary>Quando: "Agora", "Começa 05/12 19:00", "Todo dia às 03:00".</summary>
    public static string WhenText(DeployJob job, DateTimeOffset now)
    {
        if (job.RepeatInterval is not null)
        {
            var next = job.StartAt > now ? job.StartAt : job.NextRunAt;
            var text = DeployRepeat.Describe(job.RepeatInterval, job.StartAt);
            return next is null ? text : $"{text} · próxima {Relative(next.Value, now)}";
        }
        if (job.StartAt > now)
        {
            return $"Começa {Relative(job.StartAt, now)}";
        }
        return $"Criada {Ago(job.CreatedAt, now)}";
    }

    public static string Relative(DateTimeOffset when, DateTimeOffset now)
    {
        var local = when.ToLocalTime();
        var today = now.ToLocalTime().Date;
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (local.Date == today)
        {
            return $"hoje {time}";
        }
        if (local.Date == today.AddDays(1))
        {
            return $"amanhã {time}";
        }
        return local.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
    }

    public static string Ago(DateTimeOffset when, DateTimeOffset now)
    {
        var span = now - when;
        if (span.TotalMinutes < 1)
        {
            return "agora mesmo";
        }
        if (span.TotalHours < 1)
        {
            return $"há {(int)span.TotalMinutes} min";
        }
        if (span.TotalDays < 1)
        {
            return $"há {(int)span.TotalHours} h";
        }
        if (span.TotalDays < 7)
        {
            return $"há {(int)span.TotalDays} dia(s)";
        }
        return when.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    }

    /// <summary>"8 de 10 ok · 2 com erro · 1 aguardando".</summary>
    public static string ProgressText(DeployJobSummary summary)
    {
        if (summary.Total == 0)
        {
            return "Nenhum computador ainda";
        }
        var parts = new List<string> { $"{summary.Ok} de {summary.Total} ok" };
        if (summary.Failed > 0)
        {
            parts.Add($"{summary.Failed} com erro");
        }
        if (summary.InProgress > 0)
        {
            parts.Add($"{summary.InProgress} rodando");
        }
        if (summary.Waiting > 0)
        {
            parts.Add($"{summary.Waiting} aguardando");
        }
        return string.Join(" · ", parts);
    }

    public static string Percent(int value, int total) =>
        (100.0 * value / Math.Max(1, total)).ToString("0.##", CultureInfo.InvariantCulture);

    public static string ShellPlatformText(ScriptingShell shell) => DeployRules.PlatformForShell(shell) switch
    {
        DeployPlatforms.Windows => "Windows",
        DeployPlatforms.Linux => "Linux",
        _ => "Windows e Linux (precisa do PowerShell 7)"
    };

    public static string PlatformIcon(string? platform) => platform switch
    {
        DeployPlatforms.Linux => "fa-brands fa-linux",
        DeployPlatforms.Any => "fa-solid fa-layer-group",
        _ => "fa-brands fa-windows"
    };
}
