using Concentus;
using Concentus.Enums;
using NAudio.Wave;
using Monitaris.Desktop.Shared.Abstractions;
using Monitaris.Shared.Utilities;
using System.Buffers.Binary;

namespace Monitaris.Desktop.Win.Services;

/// <summary>
/// Captura o som que o Windows está tocando (WASAPI loopback) e manda em pacotes de ~40 ms.
/// Em Opus (48 kHz, estéreo, ~96 kbps, quadros de 20 ms) quando todos os visualizadores que estão ouvindo
/// tocam Opus; senão, como antes: 16 bits, ~24 kHz, estéreo, em ADPCM (≈ 200 kbps).
/// </summary>
public sealed class AudioCapturerWin : IAudioCapturer, IDisposable
{
    private const int PacketMilliseconds = 40;

    /// <summary>KSDATAFORMAT_SUBTYPE_IEEE_FLOAT: o formato de mixagem do Windows (ponto flutuante de 32 bits).</summary>
    private static readonly Guid IeeeFloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");

    private readonly ILogger<AudioCapturerWin> _logger;
    private readonly object _sync = new();
    private const int OpusBitrate = 96_000;

    private readonly HashSet<string> _viewers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _opusViewers = new(StringComparer.Ordinal);
    private bool _opusMode;
    private AudioResampler48k? _resampler;
    private IOpusEncoder? _opus;
    private readonly byte[] _opusBuffer = new byte[4000];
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

    public void SetEnabled(string viewerId, bool enabled, bool opus = false)
    {
        WasapiLoopbackCapture? stopped = null;
        lock (_sync)
        {
            if (enabled)
            {
                _viewers.Add(viewerId);
                if (opus)
                {
                    _opusViewers.Add(viewerId);
                }
                else
                {
                    _opusViewers.Remove(viewerId);
                }
            }
            else
            {
                _viewers.Remove(viewerId);
                _opusViewers.Remove(viewerId);
            }

            // Um só formato para todos: Opus só se todo mundo que está ouvindo toca Opus.
            var opusMode = _viewers.Count > 0 && _viewers.All(_opusViewers.Contains);
            if (opusMode != _opusMode)
            {
                _opusMode = opusMode;
                _pending.Clear();
                _states = [];
                if (_downsampler is not null)
                {
                    _states = new AudioPackets.ChannelState[_downsampler.OutputChannels];
                }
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
            _resampler = new AudioResampler48k(format.SampleRate, format.Channels);
            _opus?.Dispose();
            _opus = null;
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
        _opus?.Dispose();
        _opus = null;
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
            if (_opusMode && _resampler is not null)
            {
                _resampler.Process(_floats.AsSpan(0, count), _pending);
                EncodeOpus(packets);
            }
            else
            {
                EncodeAdpcm(_floats.AsSpan(0, count), packets);
            }
            _restarts = 0;
        }

        foreach (var packet in packets)
        {
            AudioSampleReady?.Invoke(this, packet);
        }
    }

    // Chamado com _sync travado.
    private void EncodeAdpcm(ReadOnlySpan<float> samples, List<byte[]> packets)
    {
        if (_downsampler is null)
        {
            return;
        }
        {
            _downsampler.Process(samples, _pending);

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

    // Chamado com _sync travado. Junta 2 quadros de 20 ms por pacote (40 ms, como o ADPCM).
    private void EncodeOpus(List<byte[]> packets)
    {
        if (_resampler is null)
        {
            return;
        }
        var channels = _resampler.OutputChannels;
        if (_opus is null)
        {
            try
            {
                _opus = OpusCodecFactory.CreateEncoder(OpusPackets.SampleRate, channels, OpusApplication.OPUS_APPLICATION_AUDIO);
                _opus.Bitrate = channels == 2 ? OpusBitrate : OpusBitrate / 2;
                _opus.Complexity = 5;
                _opus.SignalType = OpusSignal.OPUS_SIGNAL_AUTO;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not start the Opus encoder. Falling back to ADPCM.");
                _opusMode = false;
                _opusViewers.Clear();
                _pending.Clear();
                return;
            }
        }

        var frameSamples = OpusPackets.FrameSamples * channels;
        var frames = new List<byte[]>(2);
        var offset = 0;
        while (_pending.Count - offset >= frameSamples)
        {
            var chunk = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_pending).Slice(offset, frameSamples);
            offset += frameSamples;
            if (IsSilent(chunk))
            {
                if (frames.Count > 0)
                {
                    packets.Add(OpusPackets.Build(frames, channels));
                    frames = new List<byte[]>(2);
                }
                continue;
            }
            var length = _opus.Encode(chunk, OpusPackets.FrameSamples, _opusBuffer, _opusBuffer.Length);
            if (length > 0)
            {
                frames.Add(_opusBuffer.AsSpan(0, length).ToArray());
            }
            if (frames.Count == 2)
            {
                packets.Add(OpusPackets.Build(frames, channels));
                frames = new List<byte[]>(2);
            }
        }
        if (frames.Count > 0)
        {
            packets.Add(OpusPackets.Build(frames, channels));
        }
        _pending.RemoveRange(0, offset);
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
