using Monitaris.Shared.Entities;
using System;
using System.Text.RegularExpressions;

namespace Monitaris.Shared.Models;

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
    public const string DefaultLostModeMessage = "Este computador pertence à empresa. Se você o encontrou, por favor entre em contato.";
    public const string DefaultPanelTagline = "Suporte remoto rápido, seguro e no seu servidor.";
    public const int MinAutoAcceptSeconds = 5;
    public const int MaxAutoAcceptSeconds = 300;

    public static string PromptTitle(BrandingInfo? branding) => Or(branding?.PromptTitle, DefaultPromptTitle);
    public static string AllowText(BrandingInfo? branding) => Or(branding?.PromptAllowText, DefaultAllowText);
    public static string DenyText(BrandingInfo? branding) => Or(branding?.PromptDenyText, DefaultDenyText);
    public static string ControlStatus(BrandingInfo? branding) => Or(branding?.ControlStatusText, DefaultControlStatus);
    public static string ViewStatus(BrandingInfo? branding) => Or(branding?.ViewStatusText, DefaultViewStatus);
    public static string AccentColor(BrandingInfo? branding) => IsColor(branding?.AccentColor) ? branding!.AccentColor!.ToUpperInvariant() : DefaultAccentColor;

    /// <summary>Mensagem do pedido com {tecnico}, {empresa} e {computador} trocados.</summary>
    public static string PromptMessage(BrandingInfo? branding, string technician, string company, string computer) =>
        Fill(Or(branding?.PromptMessage, DefaultPromptMessage), technician, company, computer);

    /// <summary>Mensagem de boas-vindas do chat com {tecnico}, {empresa} e {computador} trocados. Null = não manda.</summary>
    public static string? ChatWelcome(BrandingInfo? branding, string technician, string company, string computer) =>
        string.IsNullOrWhiteSpace(branding?.ChatWelcomeMessage)
            ? null
            : Fill(branding.ChatWelcomeMessage.Trim(), technician, company, computer);

    public static string LostModeMessage(BrandingInfo? branding) => Or(branding?.LostModeMessage, DefaultLostModeMessage);

    /// <summary>Nome do painel: o da personalização, senão o da organização, senão "Monitaris".</summary>
    public static string PanelName(BrandingInfo? branding, string? organizationName) =>
        Or(branding?.PanelName, string.IsNullOrWhiteSpace(organizationName) ? "Monitaris" : organizationName.Trim());

    public static string PanelTagline(BrandingInfo? branding) => Or(branding?.PanelTagline, DefaultPanelTagline);

    /// <summary>Mostra o ícone enviado como logotipo do painel.</summary>
    public static bool HasPanelLogo(BrandingInfo? branding) => branding is { PanelShowLogo: true, Icon.Length: > 0 };

    /// <summary>Segundos do aceite automático de um grupo: null (padrão do servidor) ou entre o mínimo e o máximo.</summary>
    public static int? NormalizeAutoAcceptSeconds(int? seconds) =>
        seconds is null or <= 0 ? null : Math.Clamp(seconds.Value, MinAutoAcceptSeconds, MaxAutoAcceptSeconds);

    private static string Fill(string text, string technician, string company, string computer) =>
        text.Replace("{tecnico}", technician, StringComparison.OrdinalIgnoreCase)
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
        if (branding.ChatWelcomeMessage is { Length: > 600 })
        {
            return "A mensagem de boas-vindas pode ter até 600 caracteres.";
        }
        if (branding.LostModeMessage is { Length: > LocationRules.MaxMessageLength })
        {
            return $"A mensagem do modo perdido pode ter até {LocationRules.MaxMessageLength} caracteres.";
        }
        return null;
    }

    private static string Or(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}
