using System.ComponentModel.DataAnnotations;

namespace Monitaris.Shared.Entities;

/// <summary>
/// Regra de monitoramento: o que vigiar (offline, disco, CPU, memória, serviço), em quais computadores
/// e para onde avisar (alerta no painel, e-mail, webhook do n8n).
/// </summary>
public class MonitorRule
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(200)]
    public string Name { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    /// <summary><see cref="Models.Monitoring.MonitorKinds"/>.</summary>
    [StringLength(20)]
    public string Kind { get; set; } = Models.Monitoring.MonitorKinds.Offline;

    /// <summary>Limite em % (disco: livre abaixo de; CPU/memória: uso acima de). Não usado em offline e serviço.</summary>
    public double Threshold { get; set; }

    /// <summary>Por quanto tempo a condição precisa durar antes de avisar (offline: há quanto tempo está offline).</summary>
    public int Minutes { get; set; }

    /// <summary>Nome do serviço (tipo serviço), ex.: "Spooler" ou "ssh.service".</summary>
    [StringLength(256)]
    public string? Target { get; set; }

    /// <summary>Só computadores deste grupo; vazio = todos.</summary>
    [StringLength(64)]
    public string? DeviceGroupID { get; set; }

    /// <summary><see cref="Models.Monitoring.MonitorSeverities"/>.</summary>
    [StringLength(20)]
    public string Severity { get; set; } = Models.Monitoring.MonitorSeverities.Warning;

    public bool CreateAlert { get; set; } = true;

    /// <summary>E-mails separados por vírgula ou ponto e vírgula.</summary>
    [StringLength(1000)]
    public string? EmailTo { get; set; }

    /// <summary>URL que recebe um POST em JSON (ex.: webhook do n8n).</summary>
    [StringLength(1000)]
    public string? WebhookUrl { get; set; }

    /// <summary>Se preenchido, o POST leva a assinatura HMAC-SHA256 do corpo em X-Monitaris-Signature.</summary>
    [StringLength(200)]
    public string? WebhookSecret { get; set; }

    /// <summary>Lembrar a cada N minutos enquanto continuar (0 = só uma vez).</summary>
    public int RemindMinutes { get; set; }

    public bool NotifyResolved { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }

    [StringLength(256)]
    public string? CreatedBy { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Ocorrência de uma regra num computador. Pendente (esperando o tempo mínimo), aberta (avisada) ou resolvida.
/// </summary>
public class MonitorIncident
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(64)]
    public string RuleID { get; set; } = string.Empty;

    [StringLength(200)]
    public string RuleName { get; set; } = string.Empty;

    [StringLength(20)]
    public string Kind { get; set; } = string.Empty;

    [StringLength(20)]
    public string Severity { get; set; } = string.Empty;

    [StringLength(64)]
    public string DeviceID { get; set; } = string.Empty;

    [StringLength(256)]
    public string? DeviceName { get; set; }

    /// <summary>Quando a condição foi vista pela primeira vez.</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>Quando virou incidente (passou do tempo mínimo). Vazio = pendente.</summary>
    public DateTimeOffset? OpenedAt { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }

    public DateTimeOffset? LastNotifiedAt { get; set; }

    public double? Value { get; set; }

    [StringLength(500)]
    public string Message { get; set; } = string.Empty;

    public DateTimeOffset? AcknowledgedAt { get; set; }

    [StringLength(256)]
    public string? AcknowledgedBy { get; set; }
}

/// <summary>Modo manutenção: enquanto vale, o computador (ou o grupo) não gera avisos.</summary>
public class MaintenanceWindow
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(64)]
    public string? DeviceID { get; set; }

    [StringLength(64)]
    public string? DeviceGroupID { get; set; }

    public DateTimeOffset StartsAt { get; set; }

    /// <summary>Vazio = até alguém encerrar.</summary>
    public DateTimeOffset? EndsAt { get; set; }

    [StringLength(500)]
    public string? Note { get; set; }

    [StringLength(256)]
    public string? CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
