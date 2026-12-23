using Monitaris.Shared.Utilities;
using System;

namespace Monitaris.Shared.Tests;

[TestClass]
public class VideoFramesTests
{
    [TestMethod]
    public void NalTypes_FindsIdrAndParameterSets()
    {
        byte[] key = [0, 0, 0, 1, 0x67, 0x42, 0, 0, 0, 1, 0x68, 0xCE, 0, 0, 1, 0x65, 0x88, 0x84];
        byte[] delta = [0, 0, 0, 1, 0x41, 0x9A, 0x22];

        CollectionAssert.AreEqual(new[] { 7, 8, 5 }, VideoFrames.NalTypes(key));
        Assert.IsTrue(VideoFrames.IsKeyFrame(key));
        Assert.IsTrue(VideoFrames.HasParameterSets(key));
        Assert.IsFalse(VideoFrames.IsKeyFrame(delta));
        Assert.IsFalse(VideoFrames.HasParameterSets(delta));
    }

    [TestMethod]
    public void HevcNalTypes_FindsIrapAndParameterSets()
    {
        // VPS (32 → 0x40), SPS (33 → 0x42), PPS (34 → 0x44), IDR_W_RADL (19 → 0x26).
        byte[] key = [0, 0, 0, 1, 0x40, 0x01, 0, 0, 0, 1, 0x42, 0x01, 0, 0, 0, 1, 0x44, 0x01, 0, 0, 1, 0x26, 0x01, 0xAF];
        // TRAIL_R (1 → 0x02).
        byte[] delta = [0, 0, 0, 1, 0x02, 0x01, 0xD0];

        CollectionAssert.AreEqual(new[] { 32, 33, 34, 19 }, VideoFrames.HevcNalTypes(key));
        Assert.IsTrue(VideoFrames.IsKeyFrame(key, hevc: true));
        Assert.IsTrue(VideoFrames.HasParameterSets(key, hevc: true));
        Assert.IsFalse(VideoFrames.IsKeyFrame(delta, hevc: true));
        Assert.IsFalse(VideoFrames.HasParameterSets(delta, hevc: true));
    }

    [TestMethod]
    public void Bitrate_StaysInRange()
    {
        Assert.AreEqual(6_220_800, VideoFrames.Bitrate(1920, 1080, 80));
        Assert.AreEqual(1_500_000, VideoFrames.Bitrate(320, 240, 80));
        Assert.AreEqual(20_000_000, VideoFrames.Bitrate(7680, 4320, 100));
        Assert.AreEqual((1920, 1080), VideoFrames.EvenSize(1921, 1081));
    }

    [TestMethod]
    public void BgraToNv12_ConvertsKnownColors()
    {
        // 2x2 pixels: branco, preto, vermelho, azul (BGRA).
        byte[] bgra =
        [
            255, 255, 255, 255, 0, 0, 0, 255,
            0, 0, 255, 255, 255, 0, 0, 255
        ];
        var nv12 = new byte[2 * 2 * 3 / 2];

        VideoFrames.BgraToNv12(bgra, 8, 2, 2, nv12);

        Assert.AreEqual(235, nv12[0], 1, "Y do branco");
        Assert.AreEqual(16, nv12[1], 1, "Y do preto");
        Assert.AreEqual(82, nv12[2], 1, "Y do vermelho");
        Assert.AreEqual(41, nv12[3], 1, "Y do azul");
        // U/V da média dos quatro: um pouco acima de 128 em U (azul) e em V (vermelho).
        Assert.IsTrue(nv12[4] > 128 && nv12[5] > 128);

        Assert.ThrowsException<ArgumentException>(() => VideoFrames.BgraToNv12(bgra, 8, 2, 2, new byte[3]));
    }
}
