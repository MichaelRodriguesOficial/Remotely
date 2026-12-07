using Remotely.Shared.Entities;
using Remotely.Shared.Models;
using System.Security.Cryptography;

namespace Remotely.Server.Services;

/// <summary>Nome, frase e logotipo do painel (tela de entrada e menu), vindos da Personalização.</summary>
public sealed record PanelBranding(string Name, string Tagline, string? LogoUrl)
{
    public static PanelBranding Default { get; } = new("Remotely", BrandingTexts.DefaultPanelTagline, null);

    public static PanelBranding From(BrandingInfo? branding, string? organizationId, string? organizationName)
    {
        string? logo = null;
        if (BrandingTexts.HasPanelLogo(branding) && !string.IsNullOrWhiteSpace(organizationId))
        {
            // A versão muda quando o ícone muda: o navegador pode guardar a imagem sem mostrar a antiga.
            var version = Convert.ToHexString(SHA256.HashData(branding!.Icon))[..12];
            logo = $"/api/branding/{Uri.EscapeDataString(organizationId)}/logo?v={version}";
        }
        return new PanelBranding(
            BrandingTexts.PanelName(branding, organizationName),
            BrandingTexts.PanelTagline(branding),
            logo);
    }
}
