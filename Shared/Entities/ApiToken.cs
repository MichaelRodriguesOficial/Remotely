using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Monitaris.Shared.Entities;

public class ApiToken
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public string ID { get; set; } = null!;

    public DateTimeOffset? LastUsed { get; set; }

    [StringLength(200)]
    public string? Name { get; set; }

    [JsonIgnore]
    public Organization? Organization { get; set; }

    public string OrganizationID { get; set; } = null!;

    [JsonIgnore]
    public string? Secret { get; set; }

    /// <summary>Permissões separadas por vírgula (ver Models.ApiScopes). Null = chave antiga, pode tudo.</summary>
    [StringLength(300)]
    public string? Scopes { get; set; }

    /// <summary>Depois desta data a chave para de funcionar. Null = não expira.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>Desativada pelo administrador (sem apagar).</summary>
    public bool Disabled { get; set; }

    public DateTimeOffset? CreatedAt { get; set; }

    /// <summary>Quem criou. Também é o autor dos scripts mandados por esta chave.</summary>
    [StringLength(256)]
    public string? CreatedBy { get; set; }

    [StringLength(64)]
    public string? LastUsedIp { get; set; }

    public long UseCount { get; set; }
}
