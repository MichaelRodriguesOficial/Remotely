using System;
using System.ComponentModel.DataAnnotations;

namespace Monitaris.Shared.Entities;

/// <summary>Quem mudou o quê na organização (grupos, usuários, perfis, convites, personalização, chaves de API, ações nos computadores).</summary>
public class OrganizationAuditEntry
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    /// <summary>Vazio = configuração do servidor (vale para todas as organizações).</summary>
    [StringLength(64)]
    public string? OrganizationID { get; set; }

    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;

    [StringLength(256)]
    public string UserName { get; set; } = string.Empty;

    /// <summary>Uma de <see cref="Models.AuditAreas"/>.</summary>
    [StringLength(30)]
    public string Area { get; set; } = string.Empty;

    /// <summary>O que foi feito, em português (ex.: "Criou o grupo").</summary>
    [StringLength(200)]
    public string Action { get; set; } = string.Empty;

    /// <summary>Em quem ou no quê (nome do grupo, e-mail, computador...).</summary>
    [StringLength(256)]
    public string? Target { get; set; }

    [StringLength(1000)]
    public string? Details { get; set; }

    public bool Success { get; set; } = true;
}
