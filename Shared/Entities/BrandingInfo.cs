#nullable enable
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Monitaris.Shared.Entities;

public class BrandingInfo
{
    public static BrandingInfo Default => new();

    public byte[] Icon { get; set; } = [];

    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public string Id { get; set; } = null!;

    [JsonIgnore]
    public Organization? Organization { get; set; }

    public string OrganizationId { get; set; } = null!;

    [StringLength(25)]
    public string Product { get; set; } = "Remote Control";

    // Textos e cor do pedido de acesso e do painel no computador do usuário.
    // Vazio = texto padrão. Ver Monitaris.Shared.Models.BrandingTexts.

    /// <summary>Título do pedido de acesso.</summary>
    [StringLength(120)]
    public string? PromptTitle { get; set; }

    /// <summary>Mensagem do pedido de acesso. Aceita {tecnico}, {empresa} e {computador}.</summary>
    [StringLength(600)]
    public string? PromptMessage { get; set; }

    [StringLength(30)]
    public string? PromptAllowText { get; set; }

    [StringLength(30)]
    public string? PromptDenyText { get; set; }

    /// <summary>Contato do suporte (ramal, e-mail), mostrado no pedido de acesso e no painel da sessão.</summary>
    [StringLength(200)]
    public string? SupportContact { get; set; }

    /// <summary>Texto do painel da sessão quando o técnico controla.</summary>
    [StringLength(120)]
    public string? ControlStatusText { get; set; }

    /// <summary>Texto do painel da sessão quando o técnico só vê.</summary>
    [StringLength(120)]
    public string? ViewStatusText { get; set; }

    /// <summary>Cor de destaque (#RRGGBB) do pedido de acesso e do painel.</summary>
    [StringLength(9)]
    public string? AccentColor { get; set; }

    /// <summary>Mensagem que o técnico manda sozinho no chat quando a sessão começa. Aceita {tecnico}, {empresa} e {computador}.</summary>
    [StringLength(600)]
    public string? ChatWelcomeMessage { get; set; }

    /// <summary>Mensagem já preenchida ao ligar o modo perdido.</summary>
    [StringLength(300)]
    public string? LostModeMessage { get; set; }

    /// <summary>Telefone já preenchido ao ligar o modo perdido.</summary>
    [StringLength(60)]
    public string? LostModePhone { get; set; }

    /// <summary>Nome na tela de entrada e no menu do painel (vazio = nome da organização).</summary>
    [StringLength(60)]
    public string? PanelName { get; set; }

    /// <summary>Frase de destaque da tela de entrada do painel.</summary>
    [StringLength(160)]
    public string? PanelTagline { get; set; }

    /// <summary>Usa o ícone enviado como logotipo na tela de entrada e no menu do painel.</summary>
    public bool PanelShowLogo { get; set; }
}
