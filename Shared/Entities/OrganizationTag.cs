using System;
using System.ComponentModel.DataAnnotations;

namespace Monitaris.Shared.Entities;

/// <summary>
/// Tag cadastrada pelo administrador (Administração › Tags). Os computadores só recebem tags
/// deste cadastro; no computador elas ficam pelo nome no campo <see cref="Device.Tags"/>.
/// </summary>
public class OrganizationTag
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(30)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Cor da paleta (0 a 7).</summary>
    public int Color { get; set; }

    [StringLength(200)]
    public string? Description { get; set; }
}
