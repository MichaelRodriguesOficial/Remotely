namespace Monitaris.Desktop.Shared.Abstractions;

/// <summary>
/// Som do computador para os visualizadores. A captura fica ligada enquanto algum visualizador quiser ouvir;
/// cada visualizador só recebe o som se ele mesmo ligou (antes, um desligava para todos).
/// </summary>
public interface IAudioCapturer
{
    /// <summary>Pacote de som pronto (ver <see cref="Monitaris.Shared.Utilities.AudioPackets"/>).</summary>
    event EventHandler<byte[]> AudioSampleReady;

    bool IsEnabled(string viewerId);

    /// <param name="opus">O visualizador toca Opus. O som sai em Opus só quando todos os que estão ouvindo tocam.</param>
    void SetEnabled(string viewerId, bool enabled, bool opus = false);
}
