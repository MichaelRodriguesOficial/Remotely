using System.Buffers.Binary;

namespace Remotely.Shared.Utilities;

/// <summary>
/// Pacote de som em Opus ("RO"): vários quadros de 20 ms juntos, para mandar menos mensagens.
/// Cabeçalho: 'R' 'O' versão, canais, taxa (uint32), duração de cada quadro em ms (uint16), quantidade de quadros (uint16).
/// Depois, para cada quadro: tamanho (uint16) e os bytes do Opus.
/// O navegador decodifica com o AudioDecoder (WebCodecs). Quem não tem recebe o ADPCM ("RA", <see cref="AudioPackets"/>).
/// </summary>
public static class OpusPackets
{
    public const byte Version = 1;
    public const int HeaderSize = 12;
    public const int SampleRate = 48_000;
    public const int FrameMilliseconds = 20;
    public const int FrameSamples = SampleRate * FrameMilliseconds / 1000;

    public static bool IsPacket(ReadOnlySpan<byte> data) =>
        data.Length >= HeaderSize && data[0] == (byte)'R' && data[1] == (byte)'O' && data[2] == Version;

    public static byte[] Build(IReadOnlyList<byte[]> frames, int channels)
    {
        var size = HeaderSize + frames.Sum(x => 2 + x.Length);
        var packet = new byte[size];
        packet[0] = (byte)'R';
        packet[1] = (byte)'O';
        packet[2] = Version;
        packet[3] = (byte)channels;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), SampleRate);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(8), FrameMilliseconds);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(10), (ushort)frames.Count);
        var offset = HeaderSize;
        foreach (var frame in frames)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(offset), (ushort)frame.Length);
            frame.CopyTo(packet, offset + 2);
            offset += 2 + frame.Length;
        }
        return packet;
    }

    /// <summary>Separa os quadros de um pacote (para testes e diagnóstico). Null se estiver quebrado.</summary>
    public static List<byte[]>? ReadFrames(ReadOnlySpan<byte> packet, out int channels)
    {
        channels = 0;
        if (!IsPacket(packet))
        {
            return null;
        }
        channels = packet[3];
        var count = BinaryPrimitives.ReadUInt16LittleEndian(packet[10..]);
        var frames = new List<byte[]>(count);
        var offset = HeaderSize;
        for (var i = 0; i < count; i++)
        {
            if (offset + 2 > packet.Length)
            {
                return null;
            }
            var length = BinaryPrimitives.ReadUInt16LittleEndian(packet[offset..]);
            offset += 2;
            if (offset + length > packet.Length)
            {
                return null;
            }
            frames.Add(packet.Slice(offset, length).ToArray());
            offset += length;
        }
        return frames;
    }
}

/// <summary>
/// Converte o som capturado (qualquer taxa, ponto flutuante intercalado) para 48 kHz e no máximo 2 canais,
/// como o Opus pede. Interpolação linear entre as amostras; a fase fica guardada entre as chamadas.
/// </summary>
public sealed class AudioResampler48k
{
    private readonly int _inputChannels;
    private readonly double _step;
    private readonly float[] _last;
    private double _position;
    private bool _hasLast;

    public AudioResampler48k(int inputRate, int inputChannels)
    {
        if (inputRate <= 0 || inputChannels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(inputRate));
        }
        _inputChannels = inputChannels;
        OutputChannels = Math.Min(2, inputChannels);
        _step = inputRate / (double)OpusPackets.SampleRate;
        _last = new float[OutputChannels];
    }

    public int OutputChannels { get; }

    /// <summary>Recebe amostras intercaladas entre -1 e 1 e acrescenta as convertidas (16 bits) em <paramref name="output"/>.</summary>
    public void Process(ReadOnlySpan<float> interleaved, List<short> output)
    {
        var frames = interleaved.Length / _inputChannels;
        if (frames == 0)
        {
            return;
        }

        // Quadro "-1" é o último da chamada anterior: assim a interpolação não tem emenda.
        float Sample(int frame, int channel) =>
            frame < 0 ? _last[channel] : interleaved[frame * _inputChannels + channel];

        if (!_hasLast)
        {
            for (var c = 0; c < OutputChannels; c++)
            {
                _last[c] = interleaved[c];
            }
            _hasLast = true;
        }

        // _position conta a partir do quadro -1.
        while (_position < frames)
        {
            var index = (int)Math.Floor(_position) - 1;
            var fraction = (float)(_position - Math.Floor(_position));
            for (var c = 0; c < OutputChannels; c++)
            {
                var a = Sample(index, c);
                var b = Sample(index + 1, c);
                var value = a + (b - a) * fraction;
                output.Add((short)Math.Clamp(Math.Round(value * short.MaxValue), short.MinValue, short.MaxValue));
            }
            _position += _step;
        }
        _position -= frames;
        for (var c = 0; c < OutputChannels; c++)
        {
            _last[c] = interleaved[(frames - 1) * _inputChannels + c];
        }
    }
}
