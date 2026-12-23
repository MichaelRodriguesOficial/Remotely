using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Desktop.Win.Services.Video;
using Monitaris.Shared.Utilities;
using SkiaSharp;
using System.Runtime.InteropServices;

namespace Monitaris.Windows.Tests;

/// <summary>
/// Codifica quadros sintéticos com o Media Foundation de verdade. Nas máquinas do GitHub não há placa de vídeo,
/// então roda o codificador de software da Microsoft (o mesmo caminho de código do de hardware, menos os eventos).
/// </summary>
[TestClass]
public class H264EncoderTests
{
    private const int Width = 320;
    private const int Height = 240;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void ListsEncoders()
    {
        using var thread = new MtaThread("test");
        var encoders = thread.Run(() => MfH264Encoder.ListEncoders());
        foreach (var encoder in encoders)
        {
            TestContext.WriteLine(encoder);
        }
        if (encoders.Count == 0)
        {
            Assert.Inconclusive("Este Windows não tem codificador H.264 (Media Foundation ausente).");
        }
    }

    [TestMethod]
    public void SoftwareEncoder_ProducesPlayableStream()
    {
        using var thread = new MtaThread("test");
        MfH264Encoder encoder;
        try
        {
            encoder = thread.Run(() => new MfH264Encoder(Width, Height, VideoFrames.Bitrate(Width, Height, 60), 30, allowHardware: false));
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or DllNotFoundException)
        {
            Assert.Inconclusive("Sem codificador H.264 neste Windows: " + ex.Message);
            return;
        }

        using (encoder)
        {
            TestContext.WriteLine(encoder.Name);
            var chunks = EncodeFrames(thread, encoder, frames: 30, forceKeyAt: 15);
            AssertStream(chunks, expectSecondKey: true);
        }
    }

    [TestMethod]
    public void Factory_EncodesThroughProductionPath()
    {
        var factory = new VideoEncoderFactoryWin(NullLogger<VideoEncoderFactoryWin>.Instance);
        if (!factory.IsSupported)
        {
            Assert.Inconclusive("Sem codificador H.264 neste Windows.");
        }

        using var encoder = factory.Create(Width, Height, VideoFrames.Bitrate(Width, Height, 60), 30, out var error);
        Assert.IsNotNull(encoder, error);
        TestContext.WriteLine(encoder.Name);

        var chunks = new List<(byte[] Data, bool Key)>();
        for (var i = 0; i < 20; i++)
        {
            using var bitmap = DrawFrame(i);
            var data = encoder.Encode(bitmap, forceKeyFrame: i == 0, out var key);
            chunks.Add((data, key));
        }
        AssertStream(chunks, expectSecondKey: false);
    }

    [TestMethod]
    public void OddScreenSize_IsRoundedDown()
    {
        Assert.AreEqual((1366, 768), VideoFrames.EvenSize(1367, 769));
    }

    private static List<(byte[] Data, bool Key)> EncodeFrames(MtaThread thread, MfH264Encoder encoder, int frames, int forceKeyAt)
    {
        var result = new List<(byte[] Data, bool Key)>();
        for (var i = 0; i < frames; i++)
        {
            using var bitmap = DrawFrame(i);
            var index = i;
            result.Add(thread.Run(() =>
            {
                var bytes = encoder.Encode(bitmap.GetPixels(), bitmap.RowBytes, index == forceKeyAt, out var key);
                return (bytes, key);
            }));
        }
        return result;
    }

    private static void AssertStream(List<(byte[] Data, bool Key)> chunks, bool expectSecondKey)
    {
        var produced = chunks.Where(x => x.Data.Length > 0).ToList();
        Assert.IsTrue(produced.Count >= chunks.Count / 2, $"Poucos quadros codificados: {produced.Count} de {chunks.Count}.");

        var first = produced[0];
        Assert.IsTrue(first.Key, "O primeiro quadro precisa ser quadro-chave.");
        Assert.IsTrue(VideoFrames.HasParameterSets(first.Data), "O quadro-chave precisa trazer SPS e PPS para o navegador.");
        CollectionAssert.Contains(VideoFrames.NalTypes(first.Data), 5, "Faltou a fatia IDR.");

        foreach (var chunk in produced)
        {
            Assert.AreEqual(chunk.Key, VideoFrames.IsKeyFrame(chunk.Data), "A marca de quadro-chave não bate com o conteúdo.");
            // Annex B: começa com 00 00 01 ou 00 00 00 01.
            Assert.IsTrue(chunk.Data[0] == 0 && chunk.Data[1] == 0, "Saída fora do formato Annex B.");
        }

        if (expectSecondKey)
        {
            Assert.IsTrue(produced.Skip(1).Any(x => x.Key), "Pedir quadro-chave no meio não gerou um.");
        }
    }

    /// <summary>Gradiente com um quadrado andando, para o codificador ter movimento de verdade.</summary>
    private static SKBitmap DrawFrame(int index)
    {
        var bitmap = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(Width, Height),
                [new SKColor(20, 40, 90), new SKColor(220, 120, 40)], SKShaderTileMode.Clamp)
        };
        canvas.DrawRect(0, 0, Width, Height, paint);
        using var box = new SKPaint { Color = SKColors.White };
        canvas.DrawRect(index * 8 % (Width - 40), 100, 40, 40, box);
        return bitmap;
    }
}
