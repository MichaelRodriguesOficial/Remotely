using Microsoft.Extensions.Logging;
using Remotely.Desktop.Shared.Abstractions;
using SkiaSharp;
using System.Runtime.Versioning;

namespace Remotely.Desktop.Win.Services.Video;

/// <summary>Codificador H.264 do Windows para o acesso remoto (experimental).</summary>
[SupportedOSPlatform("windows")]
public sealed class VideoEncoderFactoryWin : IVideoEncoderFactory
{
    private readonly ILogger<VideoEncoderFactoryWin> _logger;
    private readonly Lazy<bool> _supported;

    public VideoEncoderFactoryWin(ILogger<VideoEncoderFactoryWin> logger)
    {
        _logger = logger;
        _supported = new Lazy<bool>(() =>
        {
            var available = MfH264Encoder.IsAvailable();
            _logger.LogInformation("H.264 encoder available: {available}.", available);
            return available;
        });
    }

    public bool IsSupported => _supported.Value;

    public IVideoEncoder? Create(int width, int height, int bitrate, int frameRate, out string? error)
    {
        try
        {
            var encoder = new MfH264Encoder(width, height, bitrate, frameRate);
            error = null;
            _logger.LogInformation("H.264 encoder: {name} ({width}x{height}, {bitrate} bps).", encoder.Name, width, height, bitrate);
            return new VideoEncoderWin(encoder);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not open an H.264 encoder.");
            error = "Não foi possível abrir o codificador H.264: " + ex.Message;
            return null;
        }
    }
}

[SupportedOSPlatform("windows")]
internal sealed class VideoEncoderWin : IVideoEncoder
{
    private readonly MfH264Encoder _encoder;

    public VideoEncoderWin(MfH264Encoder encoder)
    {
        _encoder = encoder;
    }

    public int Width => _encoder.Width;
    public int Height => _encoder.Height;
    public string Name => _encoder.Name;

    public byte[] Encode(SKBitmap frame, bool forceKeyFrame, out bool isKeyFrame)
    {
        if (frame.Width < Width || frame.Height < Height)
        {
            throw new InvalidOperationException("A tela mudou de tamanho.");
        }

        if (frame.ColorType == SKColorType.Bgra8888)
        {
            return _encoder.Encode(frame.GetPixels(), frame.RowBytes, forceKeyFrame, out isKeyFrame);
        }

        using var converted = frame.Copy(SKColorType.Bgra8888)
            ?? throw new InvalidOperationException("Formato de imagem não suportado: " + frame.ColorType);
        return _encoder.Encode(converted.GetPixels(), converted.RowBytes, forceKeyFrame, out isKeyFrame);
    }

    public void Dispose() => _encoder.Dispose();
}
