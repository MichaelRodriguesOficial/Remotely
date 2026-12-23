using Monitaris.Shared.Enums;
using System.ComponentModel.DataAnnotations;

namespace Monitaris.Shared.Models;

public class MonitarisUserOptions
{
    [Display(Name = "Display Name")]
    [StringLength(100)]
    public string? DisplayName { get; set; }

    [Display(Name = "PS Core Shortcut")]
    [StringLength(10)]
    public string CommandModeShortcutPSCore { get; set; } = "/pscore";
    [Display(Name = "Windows PS Shortcut")]
    [StringLength(10)]
    public string CommandModeShortcutWinPS { get; set; } = "/winps";
    [Display(Name = "CMD Shortcut")]
    [StringLength(10)]
    public string CommandModeShortcutCMD { get; set; } = "/cmd";
    [Display(Name = "Bash Shortcut")]
    [StringLength(10)]
    public string CommandModeShortcutBash { get; set; } = "/bash";

    /// <summary>
    /// Antigo: nunca ficava vazio, então quem não escolheu ficava preso no Escuro e o padrão do servidor não valia.
    /// Mantido só para ler preferências gravadas; use <see cref="ThemeChoice"/>.
    /// </summary>
    public Theme Theme { get; set; }

    /// <summary>Tema escolhido pela pessoa. Null = segue o tema padrão do servidor.</summary>
    public Theme? ThemeChoice { get; set; }

    /// <summary>Colunas visíveis da lista do Inventário, na ordem escolhida (null = padrão). "Nome" é fixa.</summary>
    public List<string>? InventoryColumns { get; set; }

    /// <summary>Colunas visíveis da lista do menu Diagnóstico, na ordem escolhida (null = padrão).</summary>
    public List<string>? DiagnosticColumns { get; set; }

    /// <summary>Visualização do modo Cartões em Dispositivos: "grid" (padrão), "compact" ou "list".</summary>
    public string? DeviceCardLayout { get; set; }

    /// <summary>Grupos do menu lateral recolhidos pelo usuário (null = todos abertos).</summary>
    public List<string>? CollapsedNavGroups { get; set; }
}
