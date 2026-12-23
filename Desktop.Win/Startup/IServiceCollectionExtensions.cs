using Monitaris.Desktop.Shared.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Monitaris.Desktop.Shared.Startup;
using Monitaris.Desktop.UI.Startup;
using System.Runtime.Versioning;
using Monitaris.Desktop.Win.Services;

namespace Monitaris.Desktop.Win.Startup;

public static class IServiceCollectionExtensions
{
    /// <summary>
    /// Adds Windows and cross-platform remote control services to the service collection.
    /// All methods on <see cref="IRemoteControlClientBuilder"/> must be called to register
    /// required services.
    /// </summary>
    /// <param name="services"></param>
    /// <param name="clientConfig"></param>
    [SupportedOSPlatform("windows")]
    public static void AddRemoteControlWindows(this IServiceCollection services)
    {
        services.AddRemoteControlXplat();
        services.AddRemoteControlUi();

        services.AddSingleton<ICursorIconWatcher, CursorIconWatcherWin>();
        services.AddSingleton<IKeyboardMouseInput, KeyboardMouseInputWin>();
        // Substitui a área de transferência do Avalonia (nula no acesso pelo painel, que roda sem janela).
        services.AddSingleton<IClipboardService, ClipboardServiceWin>();
        services.AddSingleton<IPrivacyScreen, PrivacyScreenWin>();
        services.AddSingleton<IVideoEncoderFactory, Monitaris.Desktop.Win.Services.Video.VideoEncoderFactoryWin>();
        services.AddSingleton<IUserFiles, UserFilesWin>();
        services.AddSingleton<ISessionPresence, SessionPresenceWin>();
        services.AddSingleton<IAudioCapturer, AudioCapturerWin>();
        services.AddSingleton<IShutdownService, ShutdownServiceWin>();
        services.AddSingleton<IMessageLoop, MessageLoop>();
        services.AddSingleton<IAppStartup, AppStartup>();
        services.AddTransient<IFileTransferService, FileTransferServiceWin>();
        services.AddTransient<IScreenCapturer, ScreenCapturerWin>();
    }
}
