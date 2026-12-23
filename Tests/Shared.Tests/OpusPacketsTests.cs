using Monitaris.Shared.Utilities;

namespace Monitaris.Shared.Tests;

[TestClass]
public class OpusPacketsTests
{
    [TestMethod]
    public void Build_ThenRead_KeepsTheFrames()
    {
        var frames = new List<byte[]> { new byte[] { 1, 2, 3 }, new byte[] { 9, 8, 7, 6, 5 } };
        var packet = OpusPackets.Build(frames, 2);

        Assert.IsTrue(OpusPackets.IsPacket(packet));
        Assert.IsFalse(AudioPackets.IsPacket(packet));
        var read = OpusPackets.ReadFrames(packet, out var channels);
        Assert.IsNotNull(read);
        Assert.AreEqual(2, channels);
        Assert.AreEqual(2, read!.Count);
        CollectionAssert.AreEqual(frames[0], read[0]);
        CollectionAssert.AreEqual(frames[1], read[1]);
    }

    [TestMethod]
    public void ReadFrames_RejectsTruncatedPacket()
    {
        var packet = OpusPackets.Build([new byte[50]], 1);
        Assert.IsNull(OpusPackets.ReadFrames(packet.AsSpan(0, packet.Length - 10), out _));
    }

    [TestMethod]
    public void Resampler_44100To48000_KeepsDurationAndShape()
    {
        const int inputRate = 44_100;
        var resampler = new AudioResampler48k(inputRate, 2);
        var output = new List<short>();

        // 1 s de seno de 440 Hz, em pedaços de tamanhos diferentes (como chega da placa de som).
        var input = new float[inputRate * 2];
        for (var i = 0; i < inputRate; i++)
        {
            var value = (float)Math.Sin(2 * Math.PI * 440 * i / inputRate) * 0.5f;
            input[i * 2] = value;
            input[i * 2 + 1] = value;
        }
        var position = 0;
        foreach (var size in Enumerable.Repeat(new[] { 441, 1000, 37 }, 1000).SelectMany(x => x))
        {
            if (position >= inputRate)
            {
                break;
            }
            var frames = Math.Min(size, inputRate - position);
            resampler.Process(input.AsSpan(position * 2, frames * 2), output);
            position += frames;
        }

        var outFrames = output.Count / 2;
        Assert.IsTrue(Math.Abs(outFrames - 48_000) <= 2, $"Quadros: {outFrames}");

        // Compara com o seno ideal a 48 kHz (a saída começa uma amostra de entrada atrás).
        double error = 0, power = 0;
        for (var i = 1; i < outFrames; i++)
        {
            var inputPosition = i * (inputRate / 48_000.0) - 1;
            var expected = Math.Sin(2 * Math.PI * 440 * inputPosition / inputRate) * 0.5 * short.MaxValue;
            error += Math.Pow(output[i * 2] - expected, 2);
            power += expected * expected;
        }
        var snr = 10 * Math.Log10(power / error);
        Assert.IsTrue(snr > 30, $"SNR {snr:F1} dB");
    }

    [TestMethod]
    public void Resampler_48000_IsPassThrough()
    {
        var resampler = new AudioResampler48k(48_000, 1);
        var output = new List<short>();
        var input = Enumerable.Range(0, 960).Select(i => (float)Math.Sin(i / 10.0) * 0.3f).ToArray();
        resampler.Process(input, output);
        Assert.AreEqual(960, output.Count);
        for (var i = 1; i < 960; i++)
        {
            Assert.AreEqual(input[i - 1] * short.MaxValue, output[i], 2);
        }
    }
}
