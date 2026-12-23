using System.ComponentModel.DataAnnotations;

namespace Monitaris.Shared.Entities;

/// <summary>Relatório enviado sozinho por e-mail e/ou webhook (inventário, conformidade, acessos...).</summary>
public class ReportSchedule
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(120)]
    public string Name { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    /// <summary><see cref="Models.ReportKinds"/>.</summary>
    [StringLength(20)]
    public string Kind { get; set; } = Models.ReportKinds.Inventory;

    /// <summary><see cref="Models.ReportFrequencies"/>.</summary>
    [StringLength(10)]
    public string Frequency { get; set; } = Models.ReportFrequencies.Weekly;

    /// <summary>Dia da semana (0 = domingo) para semanal; dia do mês (1–28) para mensal.</summary>
    public int Day { get; set; } = 1;

    /// <summary>Hora do envio (0–23, horário do servidor).</summary>
    public int Hour { get; set; } = 8;

    /// <summary>Só computadores deste grupo; vazio = todos.</summary>
    [StringLength(64)]
    public string? DeviceGroupID { get; set; }

    [StringLength(1000)]
    public string? EmailTo { get; set; }

    [StringLength(500)]
    public string? WebhookUrl { get; set; }

    [StringLength(200)]
    public string? WebhookSecret { get; set; }

    [StringLength(256)]
    public string? CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LastRunAt { get; set; }

    public DateTimeOffset? NextRunAt { get; set; }

    /// <summary>Resultado do último envio.</summary>
    [StringLength(500)]
    public string? LastResult { get; set; }

    public bool LastSuccess { get; set; }
}
