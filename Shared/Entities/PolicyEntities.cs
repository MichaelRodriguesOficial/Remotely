using System.ComponentModel.DataAnnotations;

namespace Monitaris.Shared.Entities;

/// <summary>
/// Política: o que os computadores de um ou mais grupos devem ter (pacotes instalados, scripts e
/// configurações), reaplicado de tempos em tempos. Cada item vira uma implantação "manter aplicado".
/// </summary>
public class GroupPolicy
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(200)]
    public string Name { get; set; } = string.Empty;

    [StringLength(1000)]
    public string? Description { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>JSON com a lista de IDs dos grupos.</summary>
    public string GroupIds { get; set; } = "[]";

    /// <summary>JSON de <see cref="Models.Deploy.PolicyItem"/>.</summary>
    public string Items { get; set; } = "[]";

    /// <summary>De quantas em quantas horas confere de novo cada computador.</summary>
    public int ReapplyHours { get; set; } = 24;

    [StringLength(5)]
    public string? WindowStart { get; set; }

    [StringLength(5)]
    public string? WindowEnd { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    [StringLength(256)]
    public string? CreatedBy { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    [StringLength(256)]
    public string? UpdatedBy { get; set; }
}
