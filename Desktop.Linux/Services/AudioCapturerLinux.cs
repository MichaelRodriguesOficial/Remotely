using Remotely.Desktop.Shared.Abstractions;

namespace Remotely.Desktop.Linux.Services;

public class AudioCapturerLinux : IAudioCapturer
{
#pragma warning disable CS0067
    public event EventHandler<byte[]>? AudioSampleReady;
#pragma warning restore

    // Som do computador ainda não existe no Linux.
    public bool IsEnabled(string viewerId) => false;

    public void SetEnabled(string viewerId, bool enabled, bool opus = false)
    {
    }
}
