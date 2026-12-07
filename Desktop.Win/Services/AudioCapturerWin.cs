using NAudio.Wave;
using Remotely.Desktop.Shared.Abstractions;
using Remotely.Shared.Utilities;
using System.Buffers.Binary;

namespace Remotely.Desktop.Win.Services;

/// <summary>
/// Captura o som que o Windows está tocando (WASAPI loopback) e manda em pacotes de ~40 ms:
/// 16 bits, ~24 kHz, estéreo, compactado em ADPCM (≈ 200 kbps). Antes ia em 8 bits, 16 kHz e mono,
/// cada pedaço convertido separadamente (com estalos entre eles).
/// </summary>
public sealed class AudioCapturerWin : IAudioCapturer, IDisposable
{
    private const int PacketMilliseconds = 40;

    /// <summary>KSDATAFORMAT_SUBTYPE_IEEE_FLOAT: o formato de mixagem do Windows (ponto flutuante de 32 bits).</summary>
    private static readonly Guid IeeeFloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");

    private readonly ILogger<AudioCapturerWin> _logger;
    private readonly object _sync = new();
    private readonly HashSet<string> _viewers = new(StringComparer.Ordinal);
    private readonly List<short> _pending = new();
    private WasapiLoopbackCapture? _capturer;
    private AudioDownsampler? _downsampler;
    private AudioPackets.ChannelState[] _states = [];
    private float[] _floats = [];
    private Func<byte[], int, int, float[], int>? _convert;
    private int _bytesPerSample;
    private int _restarts;

    public AudioCapturerWin(ILogger<AudioCapturerWin> logger)
    {
        _logger = logger;
    }

    public event EventHandler<byte[]>? AudioSampleReady;

    public bool IsEnabled(string viewerId)
    {
        lock (_sync)
        {
            return _viewers.Contains(viewerId);
        }
    }

    public void SetEnabled(string viewerId, bool enabled)
    {
        WasapiLoopbackCapture? stopped = null;
        lock (_sync)
        {
            if (enabled)
            {
                _viewers.Add(viewerId);
            }
            else
            {
                _viewers.Remove(viewerId);
            }

            if (_viewers.Count > 0)
            {
                Start();
            }
            else
            {
                stopped = Detach();
            }
        }
        Release(stopped);
    }

    public void Dispose()
    {
        WasapiLoopbackCapture? stopped;
        lock (_sync)
        {
            _viewers.Clear();
            stopped = Detach();
        }
        Release(stopped);
    }

    // Chamado com _sync travado.
    private void Start()
    {
        if (_capturer is not null)
        {
            return;
        }
        WasapiLoopbackCapture? capturer = null;
        try
        {
            capturer = new WasapiLoopbackCapture();
            var format = capturer.WaveFormat;
            _convert = CreateConverter(format, out _bytesPerSample);
            if (_convert is null)
            {
                _logger.LogWarning("Unsupported audio format: {encoding}, {bits} bits.", format.Encoding, format.BitsPerSample);
                capturer.Dispose();
                return;
            }

            _downsampler = new AudioDownsampler(format.SampleRate, format.Channels);
            _states = new AudioPackets.ChannelState[_downsampler.OutputChannels];
            _pending.Clear();
            capturer.DataAvailable += Capturer_DataAvailable;
            capturer.RecordingStopped += Capturer_RecordingStopped;
            capturer.StartRecording();
            _capturer = capturer;
            _logger.LogInformation("Audio capture started: {rate} Hz, {channels} channel(s), {bits} bits {encoding} -> {outRate} Hz.",
                format.SampleRate, format.Channels, format.BitsPerSample, format.Encoding, _downsampler.OutputRate);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while creating audio capturer.  Make sure a sound device is installed and working.");
            if (capturer is not null && !ReferenceEquals(capturer, _capturer))
            {
                capturer.DataAvailable -= Capturer_DataAvailable;
                capturer.RecordingStopped -= Capturer_RecordingStopped;
                try { capturer.Dispose(); } catch { }
            }
        }
    }

    // Chamado com _sync travado. Só desliga os eventos: quem chama libera a captura depois de soltar a trava,
    // porque liberar espera a thread de captura, que pode estar esperando a trava (travaria os dois).
    private WasapiLoopbackCapture? Detach()
    {
        var capturer = _capturer;
        _capturer = null;
        _pending.Clear();
        if (capturer is not null)
        {
            capturer.DataAvailable -= Capturer_DataAvailable;
            capturer.RecordingStopped -= Capturer_RecordingStopped;
        }
        return capturer;
    }

    private void Release(WasapiLoopbackCapture? capturer)
    {
        if (capturer is null)
        {
            return;
        }
        try
        {
            capturer.Dispose();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while stopping audio capture.");
        }
    }

    private void Capturer_DataAvailable(object? sender, WaveInEventArgs args)
    {
        var packets = new List<byte[]>();
        lock (_sync)
        {
            if (!ReferenceEquals(sender, _capturer) || _downsampler is null || _convert is null || args.BytesRecorded <= 0)
            {
                return;
            }

            var samples = args.BytesRecorded / _bytesPerSample;
            if (_floats.Length < samples)
            {
                _floats = new float[samples];
            }
            var count = _convert(args.Buffer, args.BytesRecorded, _bytesPerSample, _floats);
            _downsampler.Process(_floats.AsSpan(0, count), _pending);

            var channels = _downsampler.OutputChannels;
            var packetSamples = _downsampler.OutputRate * PacketMilliseconds / 1000 * channels;
            var offset = 0;
            while (_pending.Count - offset >= packetSamples)
            {
                var chunk = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_pending).Slice(offset, packetSamples);
                offset += packetSamples;
                if (IsSilent(chunk))
                {
                    // Nada tocando: não gasta rede. O visualizador recomeça a fila quando o som voltar.
                    continue;
                }
                packets.Add(AudioPackets.Encode(chunk, channels, _downsampler.OutputRate, _states));
            }
            _pending.RemoveRange(0, offset);
            _restarts = 0;
        }

        foreach (var packet in packets)
        {
            AudioSampleReady?.Invoke(this, packet);
        }
    }

    private void Capturer_RecordingStopped(object? sender, StoppedEventArgs args)
    {
        if (args.Exception is null)
        {
            return;
        }
        // Ex.: trocaram o dispositivo de saída (fone, HDMI). Tenta de novo com o novo padrão.
        _logger.LogWarning(args.Exception, "Audio capture stopped unexpectedly.");
        _ = Task.Run(async () =>
        {
            await Task.Delay(1000);
            WasapiLoopbackCapture? stopped;
            lock (_sync)
            {
                if (!ReferenceEquals(sender, _capturer) || _viewers.Count == 0 || ++_restarts > 3)
                {
                    return;
                }
                stopped = Detach();
                Start();
            }
            Release(stopped);
        });
    }

    private static bool IsSilent(ReadOnlySpan<short> samples)
    {
        foreach (var sample in samples)
        {
            if (sample is > 2 or < -2)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Converte os bytes do formato do Windows (quase sempre ponto flutuante de 32 bits) para -1..1.</summary>
    private static Func<byte[], int, int, float[], int>? CreateConverter(WaveFormat format, out int bytesPerSample)
    {
        bytesPerSample = format.BitsPerSample / 8;
        var isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat ||
            (format.Encoding == WaveFormatEncoding.Extensible && format is WaveFormatExtensible extensible &&
             extensible.SubFormat == IeeeFloatSubtype);
        var isPcm = format.Encoding == WaveFormatEncoding.Pcm ||
            (format.Encoding == WaveFormatEncoding.Extensible && !isFloat);

        return (isFloat, isPcm, format.BitsPerSample) switch
        {
            (true, _, 32) => static (buffer, length, size, output) =>
            {
                var count = length / size;
                for (var i = 0; i < count; i++)
                {
                    output[i] = BinaryPrimitives.ReadSingleLittleEndian(buffer.AsSpan(i * 4));
                }
                return count;
            },
            (_, true, 16) => static (buffer, length, size, output) =>
            {
                var count = length / size;
                for (var i = 0; i < count; i++)
                {
                    output[i] = BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(i * 2)) / 32768f;
                }
                return count;
            },
            (_, true, 24) => static (buffer, length, size, output) =>
            {
                var count = length / size;
                for (var i = 0; i < count; i++)
                {
                    var o = i * 3;
                    var value = (buffer[o] << 8 | buffer[o + 1] << 16 | buffer[o + 2] << 24) >> 8;
                    output[i] = value / 8388608f;
                }
                return count;
            },
            (_, true, 32) => static (buffer, length, size, output) =>
            {
                var count = length / size;
                for (var i = 0; i < count; i++)
                {
                    output[i] = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(i * 4)) / 2147483648f;
                }
                return count;
            },
            _ => null
        };
    }
}
