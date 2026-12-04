using System.ComponentModel.DataAnnotations;

namespace Remotely.Shared.Entities;

/// <summary>Termo de uso mostrado na tela de entrada do Windows (um por organização).</summary>
public class TermsOfUse
{
    [Key]
    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    [StringLength(120)]
    public string Title { get; set; } = string.Empty;

    [StringLength(4000)]
    public string Text { get; set; } = string.Empty;

    /// <summary>Sobe a cada mudança no título, no texto ou ao ligar/desligar. Os aceites são por versão.</summary>
    public int Version { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    [StringLength(256)]
    public string? UpdatedBy { get; set; }
}

/// <summary>Versão do termo aplicada em cada computador.</summary>
public class DeviceTermsState
{
    [Key]
    [StringLength(64)]
    public string DeviceID { get; set; } = string.Empty;

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    public int Version { get; set; }

    public DateTimeOffset AppliedAt { get; set; }

    /// <summary>Resposta do agente (ou o erro) na última tentativa.</summary>
    [StringLength(500)]
    public string? Message { get; set; }

    public bool Success { get; set; }
}

/// <summary>Aceite registrado: o usuário entrou no computador depois de ver o termo na tela de entrada.</summary>
public class TermsAcceptance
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

    /// <summary>DOMINIO\usuário (ou só o usuário, em conta local).</summary>
    [StringLength(256)]
    public string UserName { get; set; } = string.Empty;

    public int Version { get; set; }

    public DateTimeOffset AcceptedAt { get; set; }
}
