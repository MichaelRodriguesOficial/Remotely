using Monitaris.Shared.Entities;
using Monitaris.Shared.Models;
using System.Security.Cryptography;

namespace Monitaris.Server.Services;

/// <summary>Nome, frase e logotipo do painel (tela de entrada e menu), vindos da Personalização.</summary>
public sealed record PanelBranding(string Name, string Tagline, string? LogoUrl)
{
    public static PanelBranding Default { get; } = new("Monitaris", BrandingTexts.DefaultPanelTagline, null);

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

/// <summary>Avisa o menu do painel (no mesmo navegador) que a personalização mudou, sem precisar recarregar.</summary>
public interface IPanelBrandingNotifier
{
    event EventHandler? Changed;
    void NotifyChanged();
}

public sealed class PanelBrandingNotifier : IPanelBrandingNotifier
{
    public event EventHandler? Changed;

    public void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>Confere o ícone enviado: PNG de verdade, até 1 MB, com o tamanho lido do cabeçalho.</summary>
public static class BrandingIcon
{
    public const int MaxBytes = 1_024_000;

    private static readonly byte[] _pngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Null quando serve; senão, o motivo.</summary>
    public static string? Validate(ReadOnlySpan<byte> bytes, out int width, out int height)
    {
        width = height = 0;
        if (bytes.Length == 0)
        {
            return "O arquivo está vazio.";
        }
        if (bytes.Length > MaxBytes)
        {
            return "O ícone deve ter menos de 1 MB.";
        }
        // Assinatura + bloco IHDR (largura e altura em big-endian nos bytes 16 a 23).
        if (bytes.Length < 24 || !bytes[..8].SequenceEqual(_pngSignature) || !bytes[12..16].SequenceEqual("IHDR"u8))
        {
            return "Envie uma imagem PNG (outros formatos não aparecem no cliente de suporte).";
        }
        width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes[16..20]);
        height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes[20..24]);
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096)
        {
            return "Tamanho de imagem inválido.";
        }
        return null;
    }
}
