using SkiaSharp;

namespace Monitaris.Desktop.Shared.Abstractions;

/// <summary>Codificador H.264 da tela (experimental). Um por visualizador.</summary>
public interface IVideoEncoder : IDisposable
{
    int Width { get; }
    int Height { get; }

    /// <summary>Nome para mostrar ao técnico (ex.: "H.264 por hardware (Intel)").</summary>
    string Name { get; }

    /// <summary><see cref="Monitaris.Shared.Models.Dtos.VideoCodecs.H264"/> ou <see cref="Monitaris.Shared.Models.Dtos.VideoCodecs.Hevc"/>.</summary>
    string Codec => Monitaris.Shared.Models.Dtos.VideoCodecs.H264;

    /// <summary>
    /// Codifica a tela inteira. Devolve o trecho H.264 (Annex B) ou vazio quando o codificador ainda
    /// não tem saída (alguns seguram um quadro). Lança exceção em erro: quem chama volta para JPEG.
    /// </summary>
    byte[] Encode(SKBitmap frame, bool forceKeyFrame, out bool isKeyFrame);
}

public interface IVideoEncoderFactory
{
    /// <summary>Este sistema tem codificador H.264.</summary>
    bool IsSupported { get; }

    /// <summary>A placa de vídeo codifica H.265 (HEVC).</summary>
    bool SupportsHevc => false;

    /// <summary>Cria o codificador para o tamanho da tela. Null (com o motivo) quando não deu.</summary>
    IVideoEncoder? Create(int width, int height, int bitrate, int frameRate, out string? error);

    /// <summary>Codificador H.265. Null (com o motivo) quando não deu: quem chama tenta o H.264.</summary>
    IVideoEncoder? CreateHevc(int width, int height, int bitrate, int frameRate, out string? error)
    {
        error = "Este computador não tem codificador H.265.";
        return null;
    }
}

/// <summary>Sistemas sem codificador (Linux, macOS): fica no JPEG.</summary>
public sealed class UnsupportedVideoEncoderFactory : IVideoEncoderFactory
{
    public bool IsSupported => false;

    public IVideoEncoder? Create(int width, int height, int bitrate, int frameRate, out string? error)
    {
        error = "Vídeo H.264 só está disponível em computadores Windows.";
        return null;
    }
}
