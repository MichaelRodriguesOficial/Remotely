using System.ComponentModel.DataAnnotations;

namespace Monitaris.Shared.Entities;

/// <summary>Pedido de apagar dados de um computador (fica guardado como registro, mesmo depois de concluído).</summary>
public class RemoteWipeJob
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(64)]
    public string DeviceID { get; set; } = string.Empty;

    [StringLength(128)]
    public string? DeviceName { get; set; }

    /// <summary><see cref="Models.WipeModes"/>.</summary>
    [StringLength(20)]
    public string Mode { get; set; } = string.Empty;

    /// <summary>JSON do <see cref="Models.RemoteWipeRequest"/>.</summary>
    public string Request { get; set; } = "{}";

    /// <summary>Resumo em linguagem simples (o que foi pedido).</summary>
    [StringLength(500)]
    public string Description { get; set; } = string.Empty;

    /// <summary><see cref="Models.WipeStatuses"/>.</summary>
    [StringLength(20)]
    public string Status { get; set; } = Models.WipeStatuses.Pending;

    [StringLength(256)]
    public string RequestedBy { get; set; } = string.Empty;

    public DateTimeOffset RequestedAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    [StringLength(256)]
    public string? CanceledBy { get; set; }

    /// <summary>Resposta do agente (mensagem e detalhes).</summary>
    [StringLength(4000)]
    public string? Result { get; set; }
}
