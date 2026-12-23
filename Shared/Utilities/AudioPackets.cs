using System.Buffers.Binary;

namespace Monitaris.Shared.Utilities;

/// <summary>
/// Som do computador para o visualizador: PCM de 16 bits compactado em IMA ADPCM (4 bits por amostra).
/// Cada pacote leva no cabeçalho o estado do codificador de cada canal, então pode ser decodificado
/// sozinho: um pacote perdido não estraga os seguintes.
///
/// Formato (little-endian):
///   0  "RA"           marca
///   2  versão (1)
///   3  canais (1 ou 2)
///   4  amostras por segundo (uint32)
///   8  quadros (uint32, amostras por canal)
///   12 por canal: preditor (int16), índice (byte), 0 (byte)
///   .. por canal: ceil(quadros / 2) bytes, nibble baixo primeiro
/// </summary>
public static class AudioPackets
{
    public const byte Version = 1;
    public const int HeaderSize = 12;
    public const int ChannelHeaderSize = 4;

    private static readonly int[] _indexTable = [-1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8];

    private static readonly int[] _stepTable =
    [
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97,
        107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724,
        796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026,
        4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500,
        20350, 22385, 24623, 27086, 29794, 32767
    ];

    /// <summary>Estado do ADPCM de um canal; continua de um pacote para o outro.</summary>
    public struct ChannelState
    {
        public int Predictor;
        public int Index;
    }

    public static bool IsPacket(ReadOnlySpan<byte> data) =>
        data.Length >= HeaderSize && data[0] == (byte)'R' && data[1] == (byte)'A' && data[2] == Version;

    /// <summary>Compacta amostras intercaladas (L, R, L, R...) de 16 bits.</summary>
    public static byte[] Encode(ReadOnlySpan<short> interleaved, int channels, int sampleRate, ChannelState[] states)
    {
        if (channels is < 1 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(channels));
        }
        if (states.Length < channels)
        {
            throw new ArgumentException("Um estado por canal.", nameof(states));
        }

        var frames = interleaved.Length / channels;
        var channelBytes = (frames + 1) / 2;
        var packet = new byte[HeaderSize + channels * (ChannelHeaderSize + channelBytes)];
        packet[0] = (byte)'R';
        packet[1] = (byte)'A';
        packet[2] = Version;
        packet[3] = (byte)channels;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), (uint)sampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), (uint)frames);

        for (var c = 0; c < channels; c++)
        {
            var header = packet.AsSpan(HeaderSize + c * ChannelHeaderSize, ChannelHeaderSize);
            BinaryPrimitives.WriteInt16LittleEndian(header, (short)states[c].Predictor);
            header[2] = (byte)states[c].Index;

            var data = packet.AsSpan(HeaderSize + channels * ChannelHeaderSize + c * channelBytes, channelBytes);
            ref var state = ref states[c];
            for (var i = 0; i < frames; i++)
            {
                var nibble = EncodeSample(interleaved[i * channels + c], ref state);
                if ((i & 1) == 0)
                {
                    data[i >> 1] = (byte)nibble;
                }
                else
                {
                    data[i >> 1] |= (byte)(nibble << 4);
                }
            }
        }
        return packet;
    }

    /// <summary>Volta às amostras intercaladas de 16 bits. Null se o pacote estiver quebrado.</summary>
    public static short[]? Decode(ReadOnlySpan<byte> packet, out int channels, out int sampleRate)
    {
        channels = 0;
        sampleRate = 0;
        if (!IsPacket(packet))
        {
            return null;
        }
        channels = packet[3];
        sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(packet[4..]);
        var frames = (int)BinaryPrimitives.ReadUInt32LittleEndian(packet[8..]);
        var channelBytes = (frames + 1) / 2;
        if (channels is < 1 or > 2 || sampleRate <= 0 ||
            packet.Length < HeaderSize + channels * (ChannelHeaderSize + channelBytes))
        {
            return null;
        }

        var output = new short[frames * channels];
        for (var c = 0; c < channels; c++)
        {
            var header = packet.Slice(HeaderSize + c * ChannelHeaderSize, ChannelHeaderSize);
            var state = new ChannelState
            {
                Predictor = BinaryPrimitives.ReadInt16LittleEndian(header),
                Index = Math.Clamp((int)header[2], 0, 88)
            };
            var data = packet.Slice(HeaderSize + channels * ChannelHeaderSize + c * channelBytes, channelBytes);
            for (var i = 0; i < frames; i++)
            {
                var nibble = (i & 1) == 0 ? data[i >> 1] & 0x0F : data[i >> 1] >> 4;
                output[i * channels + c] = DecodeNibble(nibble, ref state);
            }
        }
        return output;
    }

    private static int EncodeSample(short sample, ref ChannelState state)
    {
        var step = _stepTable[state.Index];
        var diff = sample - state.Predictor;
        var nibble = 0;
        if (diff < 0)
        {
            nibble = 8;
            diff = -diff;
        }

        var delta = step >> 3;
        if (diff >= step)
        {
            nibble |= 4;
            diff -= step;
            delta += step;
        }
        step >>= 1;
        if (diff >= step)
        {
            nibble |= 2;
            diff -= step;
            delta += step;
        }
        step >>= 1;
        if (diff >= step)
        {
            nibble |= 1;
            delta += step;
        }

        state.Predictor = Math.Clamp(state.Predictor + ((nibble & 8) != 0 ? -delta : delta), short.MinValue, short.MaxValue);
        state.Index = Math.Clamp(state.Index + _indexTable[nibble], 0, 88);
        return nibble;
    }

    private static short DecodeNibble(int nibble, ref ChannelState state)
    {
        var step = _stepTable[state.Index];
        var delta = step >> 3;
        if ((nibble & 4) != 0) delta += step;
        if ((nibble & 2) != 0) delta += step >> 1;
        if ((nibble & 1) != 0) delta += step >> 2;
        state.Predictor = Math.Clamp(state.Predictor + ((nibble & 8) != 0 ? -delta : delta), short.MinValue, short.MaxValue);
        state.Index = Math.Clamp(state.Index + _indexTable[nibble], 0, 88);
        return (short)state.Predictor;
    }
}

/// <summary>
/// Leva o som capturado (normalmente 48 kHz em ponto flutuante) para 16 bits em ~24 kHz, estéreo no máximo.
/// Reduz a taxa por um divisor inteiro (48→24, 44,1→22,05, 96→24) tirando a média de cada grupo de amostras,
/// o que já filtra boa parte do que ficaria acima da nova faixa. Guarda as sobras entre chamadas.
/// </summary>
public sealed class AudioDownsampler
{
    public const int TargetRate = 24_000;

    private readonly int _inputChannels;
    private readonly int _factor;
    private readonly double[] _sums;
    private int _pending;

    public AudioDownsampler(int inputRate, int inputChannels)
    {
        if (inputRate <= 0 || inputChannels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(inputRate));
        }
        _inputChannels = inputChannels;
        _factor = Math.Max(1, (int)Math.Round(inputRate / (double)TargetRate));
        OutputRate = inputRate / _factor;
        OutputChannels = Math.Min(2, inputChannels);
        _sums = new double[OutputChannels];
    }

    public int OutputRate { get; }
    public int OutputChannels { get; }

    /// <summary>Recebe amostras intercaladas entre -1 e 1 e acrescenta as de 16 bits em <paramref name="output"/>.</summary>
    public void Process(ReadOnlySpan<float> interleaved, List<short> output)
    {
        var frames = interleaved.Length / _inputChannels;
        for (var f = 0; f < frames; f++)
        {
            var offset = f * _inputChannels;
            for (var c = 0; c < OutputChannels; c++)
            {
                _sums[c] += interleaved[offset + c];
            }
            if (++_pending < _factor)
            {
                continue;
            }
            for (var c = 0; c < OutputChannels; c++)
            {
                var value = _sums[c] / _factor;
                output.Add((short)Math.Clamp(Math.Round(value * short.MaxValue), short.MinValue, short.MaxValue));
                _sums[c] = 0;
            }
            _pending = 0;
        }
    }
}
