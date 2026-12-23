using Monitaris.Desktop.Shared.Abstractions;
using Monitaris.Desktop.Shared.Services;
using Monitaris.Shared.Services;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Bitbound.SimpleMessenger;

namespace Monitaris.Desktop.Shared.Startup;

public static class IServiceCollectionExtensions
{
    internal static void AddRemoteControlXplat(
        this IServiceCollection services)
    {
        services.AddLogging(builder =>
        {
            builder.AddConsole().AddDebug();
        });

        services.AddSingleton<ISystemTime, SystemTime>();
        services.AddSingleton<IDesktopHubConnection, DesktopHubConnection>();
        services.AddSingleton<IIdleTimer, IdleTimer>();
        services.AddSingleton<IImageHelper, ImageHelper>();
        services.AddSingleton<IChatHostService, ChatHostService>();
        services.AddSingleton(s => WeakReferenceMessenger.Default);
        services.AddSingleton<IDesktopEnvironment, DesktopEnvironment>();
        services.AddSingleton<IDtoMessageHandler, DtoMessageHandler>();
        services.AddSingleton<IBrandingProvider, BrandingProvider>();
        services.AddSingleton<IAppState, AppState>();
        services.AddSingleton<IAgentInstaller, AgentInstaller>();
        services.AddSingleton<ISelfUpdater, SelfUpdater>();
        services.AddSingleton<IViewerFactory, ViewerFactory>();
        services.AddTransient<IScreenCaster, ScreenCaster>();
        services.AddSingleton<IPrivacyScreen, UnsupportedPrivacyScreen>();
        services.AddSingleton<IVideoEncoderFactory, UnsupportedVideoEncoderFactory>();
        services.AddSingleton<ISessionChat, SessionChat>();
        services.AddSingleton<IUserFiles, DefaultUserFiles>();
        services.AddSingleton<ISessionPresence, UnsupportedSessionPresence>();
        services.AddTransient<IHubConnectionBuilder>(s => new HubConnectionBuilder());
    }
}
