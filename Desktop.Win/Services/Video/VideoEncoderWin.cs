using Microsoft.Extensions.Logging;
using Monitaris.Desktop.Shared.Abstractions;
using Monitaris.Shared.Models.Dtos;
using SkiaSharp;
using System.Collections.Concurrent;
using System.Runtime.Versioning;

namespace Monitaris.Desktop.Win.Services.Video;

/// <summary>Codificador H.264 do Windows para o acesso remoto (experimental).</summary>
[SupportedOSPlatform("windows")]
public sealed class VideoEncoderFactoryWin : IVideoEncoderFactory
{
    private readonly ILogger<VideoEncoderFactoryWin> _logger;
    private readonly Lazy<bool> _supported;
    private readonly Lazy<bool> _hevc;

    public VideoEncoderFactoryWin(ILogger<VideoEncoderFactoryWin> logger)
    {
        _logger = logger;
        _supported = new Lazy<bool>(() =>
        {
            using var thread = new MtaThread("H.264 probe");
            var available = thread.Run(MfH264Encoder.IsAvailable);
            _logger.LogInformation("H.264 encoder available: {available}.", available);
            return available;
        });
        _hevc = new Lazy<bool>(() =>
        {
            using var thread = new MtaThread("H.265 probe");
            var available = thread.Run(MfH264Encoder.IsHevcAvailable);
            _logger.LogInformation("H.265 (HEVC) hardware encoder available: {available}.", available);
            return available;
        });
    }

    public bool IsSupported => _supported.Value;

    public bool SupportsHevc => _hevc.Value;

    public IVideoEncoder? CreateHevc(int width, int height, int bitrate, int frameRate, out string? error)
    {
        var thread = new MtaThread("H.265 encoder");
        try
        {
            var encoder = thread.Run(() => new MfH264Encoder(width, height, bitrate, frameRate, allowHardware: true, hevc: true));
            error = null;
            _logger.LogInformation("H.265 encoder: {name} ({width}x{height}, {bitrate} bps).", encoder.Name, width, height, bitrate);
            return new VideoEncoderWin(encoder, thread, VideoCodecs.Hevc);
        }
        catch (Exception ex)
        {
            thread.Dispose();
            _logger.LogWarning(ex, "Could not open an H.265 encoder.");
            error = "Não foi possível abrir o codificador H.265: " + ex.Message;
            return null;
        }
    }

    public IVideoEncoder? Create(int width, int height, int bitrate, int frameRate, out string? error)
    {
        var thread = new MtaThread("H.264 encoder");
        try
        {
            var encoder = thread.Run(() => new MfH264Encoder(width, height, bitrate, frameRate));
            error = null;
            _logger.LogInformation("H.264 encoder: {name} ({width}x{height}, {bitrate} bps).", encoder.Name, width, height, bitrate);
            return new VideoEncoderWin(encoder, thread);
        }
        catch (Exception ex)
        {
            thread.Dispose();
            _logger.LogWarning(ex, "Could not open an H.264 encoder.");
            error = "Não foi possível abrir o codificador H.264: " + ex.Message;
            return null;
        }
    }
}

/// <summary>
/// Todo acesso ao codificador acontece numa única thread MTA: os objetos COM do Media Foundation
/// não podem ser usados de outra thread (o fluxo da tela troca de thread a cada await, e a thread
/// da interface é STA, o que fazia o Windows tentar empacotar as chamadas e falhar).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class MtaThread : IDisposable
{
    private readonly BlockingCollection<Action> _work = new();
    private readonly Thread _thread;

    public MtaThread(string name)
    {
        _thread = new Thread(() =>
        {
            foreach (var item in _work.GetConsumingEnumerable())
            {
                item();
            }
        })
        {
            IsBackground = true,
            Name = name
        };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public T Run<T>(Func<T> func, int timeoutMs = 10_000)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Add(() =>
        {
            try
            {
                done.SetResult(func());
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        });
        if (!done.Task.Wait(timeoutMs))
        {
            throw new TimeoutException("O codificador H.264 não respondeu a tempo.");
        }
        return done.Task.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _work.CompleteAdding();
        _thread.Join(2000);
        _work.Dispose();
    }
}

[SupportedOSPlatform("windows")]
internal sealed class VideoEncoderWin : IVideoEncoder
{
    private MfH264Encoder _encoder;
    private readonly MtaThread _thread;

    public VideoEncoderWin(MfH264Encoder encoder, MtaThread thread, string codec = VideoCodecs.H264)
    {
        _encoder = encoder;
        _thread = thread;
        Codec = codec;
    }

    public string Codec { get; }

    public int Width => _encoder.Width;
    public int Height => _encoder.Height;
    public string Name => _encoder.Name;

    public byte[] Encode(SKBitmap frame, bool forceKeyFrame, out bool isKeyFrame)
    {
        if (frame.Width < Width || frame.Height < Height)
        {
            throw new InvalidOperationException("A tela mudou de tamanho.");
        }

        SKBitmap? converted = null;
        try
        {
            var source = frame;
            if (frame.ColorType != SKColorType.Bgra8888)
            {
                converted = frame.Copy(SKColorType.Bgra8888)
                    ?? throw new InvalidOperationException("Formato de imagem não suportado: " + frame.ColorType);
                source = converted;
            }

            var pixels = source.GetPixels();
            var stride = source.RowBytes;
            var (data, key) = _thread.Run(() =>
            {
                try
                {
                    var bytes = _encoder.Encode(pixels, stride, forceKeyFrame, out var isKey);
                    return (bytes, isKey);
                }
                catch when (_encoder.IsHardware && Codec == VideoCodecs.H264)
                {
                    // A placa de vídeo falhou no meio: tenta o de software da Microsoft antes de voltar ao JPEG.
                    var software = new MfH264Encoder(_encoder.Width, _encoder.Height, _encoder.Bitrate, _encoder.FrameRate, allowHardware: false);
                    var failed = _encoder;
                    _encoder = software;
                    failed.Dispose();
                    var bytes = _encoder.Encode(pixels, stride, forceKeyFrame: true, out var isKey);
                    return (bytes, isKey);
                }
            });
            isKeyFrame = key;
            return data;
        }
        finally
        {
            converted?.Dispose();
        }
    }

    public void Dispose()
    {
        try
        {
            _thread.Run(() =>
            {
                _encoder.Dispose();
                return true;
            });
        }
        catch
        {
            // Sem resposta: a thread é de fundo e morre com o processo.
        }
        _thread.Dispose();
    }
}
