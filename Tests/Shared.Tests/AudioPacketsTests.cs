using Monitaris.Shared.Utilities;

namespace Monitaris.Shared.Tests;

[TestClass]
public class AudioPacketsTests
{
    [TestMethod]
    public void RoundTrip_KeepsTheSound()
    {
        var pcm = Sine(24_000, 2, frames: 2400);
        var states = new AudioPackets.ChannelState[2];
        var packet = AudioPackets.Encode(pcm, 2, 24_000, states);

        // 4 bits por amostra: quase 4x menor que 16 bits.
        Assert.IsTrue(packet.Length < pcm.Length * 2 / 3.5, $"Pacote grande demais: {packet.Length}");

        var decoded = AudioPackets.Decode(packet, out var channels, out var rate);
        Assert.IsNotNull(decoded);
        Assert.AreEqual(2, channels);
        Assert.AreEqual(24_000, rate);
        Assert.AreEqual(pcm.Length, decoded!.Length);
        Assert.IsTrue(Snr(pcm, decoded) > 25, $"SNR {Snr(pcm, decoded):F1} dB");
    }

    [TestMethod]
    public void EachPacket_DecodesAlone()
    {
        var pcm = Sine(24_000, 1, frames: 4800);
        var states = new AudioPackets.ChannelState[1];
        var first = AudioPackets.Encode(pcm.AsSpan(0, 2400), 1, 24_000, states);
        var second = AudioPackets.Encode(pcm.AsSpan(2400), 1, 24_000, states);

        // O segundo pacote não depende do primeiro: dá o mesmo resultado decodificado sozinho ou em sequência.
        var alone = AudioPackets.Decode(second, out _, out _)!;
        var all = AudioPackets.Decode(first, out _, out _)!.Concat(alone).ToArray();
        Assert.IsTrue(Snr(pcm, all) > 25);
        Assert.IsNull(AudioPackets.Decode(first.AsSpan(0, first.Length - 10), out _, out _), "Pacote cortado deve ser recusado.");
        Assert.IsNull(AudioPackets.Decode("RIFF0000WAVE"u8, out _, out _));
    }

    [TestMethod]
    [DataRow(48_000, 2, 24_000, 2)]
    [DataRow(44_100, 2, 22_050, 2)]
    [DataRow(96_000, 2, 24_000, 2)]
    [DataRow(48_000, 6, 24_000, 2)]
    [DataRow(16_000, 1, 16_000, 1)]
    public void Downsampler_PicksRateAndChannels(int inputRate, int inputChannels, int outputRate, int outputChannels)
    {
        var downsampler = new AudioDownsampler(inputRate, inputChannels);
        Assert.AreEqual(outputRate, downsampler.OutputRate);
        Assert.AreEqual(outputChannels, downsampler.OutputChannels);
    }

    [TestMethod]
    public void Downsampler_KeepsLeftoversBetweenCalls()
    {
        var downsampler = new AudioDownsampler(48_000, 2);
        var output = new List<short>();
        // 3 quadros e depois 1: com divisor 2, saem 2 quadros (4 amostras), nenhum perdido.
        downsampler.Process(new float[] { 1, -1, 1, -1, 0.5f, -0.5f }, output);
        Assert.AreEqual(2, output.Count);
        downsampler.Process(new float[] { 0.5f, -0.5f }, output);
        Assert.AreEqual(4, output.Count);
        Assert.AreEqual(short.MaxValue, output[0]);
        Assert.AreEqual(-short.MaxValue, output[1]);
        Assert.AreEqual((short)Math.Round(0.5 * short.MaxValue), output[2]);
    }

    private static short[] Sine(int rate, int channels, int frames)
    {
        var samples = new short[frames * channels];
        for (var i = 0; i < frames; i++)
        {
            for (var c = 0; c < channels; c++)
            {
                samples[i * channels + c] = (short)(12_000 * Math.Sin(2 * Math.PI * (440 + 300 * c) * i / rate));
            }
        }
        return samples;
    }

    private static double Snr(short[] original, short[] decoded)
    {
        double signal = 0, error = 0;
        for (var i = 0; i < original.Length; i++)
        {
            signal += original[i] * (double)original[i];
            error += (original[i] - decoded[i]) * (double)(original[i] - decoded[i]);
        }
        return 10 * Math.Log10(signal / Math.Max(1, error));
    }
}
