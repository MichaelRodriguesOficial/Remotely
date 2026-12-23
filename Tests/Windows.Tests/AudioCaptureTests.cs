using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Desktop.Win.Services;

namespace Monitaris.Windows.Tests;

/// <summary>As máquinas do GitHub podem não ter placa de som: aqui o que importa é ligar e desligar sem travar.</summary>
[TestClass]
public class AudioCaptureTests
{
    [TestMethod]
    [Timeout(15_000)]
    public void TurnOnAndOff_PerViewer_DoesNotHang()
    {
        using var capturer = new AudioCapturerWin(NullLogger<AudioCapturerWin>.Instance);
        capturer.SetEnabled("a", true);
        capturer.SetEnabled("b", true);
        Assert.IsTrue(capturer.IsEnabled("a"));

        // Um visualizador desligar não desliga o outro.
        capturer.SetEnabled("a", false);
        Assert.IsFalse(capturer.IsEnabled("a"));
        Assert.IsTrue(capturer.IsEnabled("b"));

        for (var i = 0; i < 5; i++)
        {
            capturer.SetEnabled("b", i % 2 == 0);
        }
        capturer.SetEnabled("b", false);
        Assert.IsFalse(capturer.IsEnabled("b"));
    }
}
