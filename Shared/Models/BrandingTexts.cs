using Remotely.Shared.Entities;
using System;
using System.Text.RegularExpressions;

namespace Remotely.Shared.Models;

/// <summary>Textos padrão e regras da personalização (pedido de acesso e painel da sessão).</summary>
public static class BrandingTexts
{
    public const string DefaultPromptTitle = "O suporte de TI quer acessar este computador";
    public const string DefaultPromptMessage =
        "Permitir que {tecnico} ({empresa}) veja e controle este computador? Você pode encerrar a qualquer momento pelo painel no canto da tela.";
    public const string DefaultAllowText = "Permitir acesso";
    public const string DefaultDenyText = "Recusar";
    public const string DefaultControlStatus = "Controlando este computador";
    public const string DefaultViewStatus = "Vendo a tela deste computador";
    public const string DefaultAccentColor = "#4F46E5";

    public static string PromptTitle(BrandingInfo? branding) => Or(branding?.PromptTitle, DefaultPromptTitle);
    public static string AllowText(BrandingInfo? branding) => Or(branding?.PromptAllowText, DefaultAllowText);
    public static string DenyText(BrandingInfo? branding) => Or(branding?.PromptDenyText, DefaultDenyText);
    public static string ControlStatus(BrandingInfo? branding) => Or(branding?.ControlStatusText, DefaultControlStatus);
    public static string ViewStatus(BrandingInfo? branding) => Or(branding?.ViewStatusText, DefaultViewStatus);
    public static string AccentColor(BrandingInfo? branding) => IsColor(branding?.AccentColor) ? branding!.AccentColor!.ToUpperInvariant() : DefaultAccentColor;

    /// <summary>Mensagem do pedido com {tecnico}, {empresa} e {computador} trocados.</summary>
    public static string PromptMessage(BrandingInfo? branding, string technician, string company, string computer) =>
        Or(branding?.PromptMessage, DefaultPromptMessage)
            .Replace("{tecnico}", technician, StringComparison.OrdinalIgnoreCase)
            .Replace("{técnico}", technician, StringComparison.OrdinalIgnoreCase)
            .Replace("{empresa}", company, StringComparison.OrdinalIgnoreCase)
            .Replace("{computador}", computer, StringComparison.OrdinalIgnoreCase);

    public static bool IsColor(string? value) =>
        !string.IsNullOrWhiteSpace(value) && Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$");

    /// <summary>Confere os textos antes de salvar. Devolve a primeira mensagem de erro, ou null.</summary>
    public static string? Validate(BrandingInfo branding)
    {
        if (branding.AccentColor is { Length: > 0 } color && !IsColor(color))
        {
            return "A cor precisa estar no formato #RRGGBB.";
        }
        if (branding.PromptMessage is { Length: > 600 })
        {
            return "A mensagem do pedido pode ter até 600 caracteres.";
        }
        return null;
    }

    private static string Or(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}
