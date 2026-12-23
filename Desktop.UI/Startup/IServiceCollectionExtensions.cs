using Monitaris.Desktop.Shared.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Monitaris.Desktop.UI.Startup;

public static class IServiceCollectionExtensions
{
    public static void AddRemoteControlUi(
       this IServiceCollection services)
    {
        services.AddSingleton<IUiDispatcher, UiDispatcher>();
        services.AddSingleton<IChatUiService, ChatUiService>();
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<IFileTransferProgressService, FileTransferProgressService>();
        services.AddSingleton<ISessionIndicator, SessionIndicator>();
        services.AddSingleton<IRemoteControlAccessService, RemoteControlAccessService>();
        services.AddSingleton<IViewModelFactory, ViewModelFactory>();
        services.AddSingleton<IMainWindowViewModel, MainWindowViewModel>();
        services.AddSingleton<IMainViewViewModel, MainViewViewModel>();
        services.AddSingleton<ISessionIndicatorWindowViewModel, SessionIndicatorWindowViewModel>();
        services.AddTransient<IMessageBoxViewModel, MessageBoxViewModel>();
        services.AddSingleton<IDialogProvider, DialogProvider>();
        services.AddSingleton<ITrayIconService, TrayIconService>();
    }
}
