namespace Remotely.Desktop.Shared.Abstractions;

/// <summary>
/// Som do computador para os visualizadores. A captura fica ligada enquanto algum visualizador quiser ouvir;
/// cada visualizador só recebe o som se ele mesmo ligou (antes, um desligava para todos).
/// </summary>
public interface IAudioCapturer
{
    /// <summary>Pacote de som pronto (ver <see cref="Remotely.Shared.Utilities.AudioPackets"/>).</summary>
    event EventHandler<byte[]> AudioSampleReady;

    bool IsEnabled(string viewerId);

    void SetEnabled(string viewerId, bool enabled);
}
