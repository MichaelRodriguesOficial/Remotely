using System;
using System.ComponentModel.DataAnnotations;

namespace Monitaris.Shared.Entities;

public enum EmailQueueStatus
{
    /// <summary>Esperando a primeira tentativa ou uma nova tentativa.</summary>
    Pending = 0,
    Sent = 1,
    /// <summary>Esgotou as tentativas (ou foi cancelado). Pode ser reenviado pela tela.</summary>
    Failed = 2,
}

/// <summary>
/// Um e-mail que passou pelo servidor (Servidor › Fila de e-mails), como a fila de notificações do GLPI:
/// mostra o que está para sair, o que saiu e o que falhou, com o motivo.
/// </summary>
public class EmailQueueItem
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string? OrganizationID { get; set; }

    [StringLength(320)]
    public string To { get; set; } = string.Empty;

    [StringLength(320)]
    public string? ReplyTo { get; set; }

    [StringLength(500)]
    public string Subject { get; set; } = string.Empty;

    /// <summary>HTML do e-mail. Nos sensíveis (links de senha e confirmação) é apagado depois de enviado.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>Anexos guardados para reenviar (JSON). Apagados depois do envio; fica só a lista de nomes.</summary>
    public string? AttachmentsJson { get; set; }

    [StringLength(1000)]
    public string? AttachmentNames { get; set; }

    /// <summary>Contém link de senha ou de confirmação: o conteúdo não aparece na tela.</summary>
    public bool IsSensitive { get; set; }

    /// <summary>De onde veio (Alerta, Relatório, Senha, Teste...).</summary>
    [StringLength(60)]
    public string? Source { get; set; }

    public EmailQueueStatus Status { get; set; }

    public int Attempts { get; set; }

    [StringLength(2000)]
    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LastAttemptAt { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }
}
