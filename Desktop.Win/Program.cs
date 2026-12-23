using Avalonia;
using Monitaris.Desktop.Shared.Services;
using Monitaris.Desktop.Shared.Startup;
using Monitaris.Desktop.UI;
using Monitaris.Desktop.UI.Services;
using Microsoft.Extensions.DependencyInjection;
using Monitaris.Desktop.Win.Startup;
using Monitaris.Shared.Services;
using Monitaris.Shared.Utilities;
using Monitaris.Desktop.Shared.Utilities;
using System.Diagnostics;
using System.Runtime.Versioning;
using Monitaris.Desktop.UI.Startup;

namespace Monitaris.Desktop.Win;

public class Program
{
    // This is needed for the visual designer to work.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();


    [SupportedOSPlatform("windows")]
    public static async Task Main(string[] args)
    {
        var version = AppVersionHelper.GetAppVersion();
        var logger = new FileLogger("Monitaris_Desktop", version, "Program.cs");
        var filePath = Environment.ProcessPath ?? Environment.GetCommandLineArgs().First();
        var getEmbeddedResult = EmbeddedServerDataProvider.Instance.TryGetEmbeddedData(filePath);
        if (!getEmbeddedResult.IsSuccess && !TrustedServer.IsRunningFromAgent(filePath))
        {
            logger.LogWarning(getEmbeddedResult.Exception, "Failed to extract embedded server data.");
        }
        // O servidor nunca vem do usuário: do agente instalado ou embutido no download (ver TrustedServer).
        var isDevelopment = Debugger.IsAttached || EnvironmentHelper.IsDebug;
        var trusted = TrustedServer.Resolve(
            filePath,
            getEmbeddedResult.IsSuccess ? getEmbeddedResult.Value : null,
            developmentHost: null,
            isDevelopment: false);
        var serverUrl = trusted?.Host ?? string.Empty;
        var services = new ServiceCollection();

        services.AddSingleton<IEmbeddedServerDataProvider>(EmbeddedServerDataProvider.Instance);

        services.AddRemoteControlXplat();
        services.AddRemoteControlUi();
        services.AddRemoteControlWindows();

        services.AddLogging(builder =>
        {
            if (EnvironmentHelper.IsDebug)
            {
                builder.SetMinimumLevel(LogLevel.Debug);
            }
            builder.AddProvider(new FileLoggerProvider("Monitaris_Desktop", version));
        });

        var provider = services.BuildServiceProvider();

        var appState = provider.GetRequiredService<IAppState>();

        if (trusted is not null)
        {
            appState.OrganizationId = trusted.OrganizationId;
            appState.Host = trusted.Host;
            appState.ServerSource = trusted.Source;
        }
        else if (isDevelopment && appState.ArgDict.TryGetValue("org-id", out var orgId))
        {
            appState.OrganizationId = orgId;
        }

        var result = await provider.UseRemoteControlClient(
            args,
            "The remote control client for Monitaris.",
            serverUrl,
            false,
            allowHostArgument: isDevelopment);

        if (!result.IsSuccess)
        {
            logger.LogError(result.Exception, "Failed to start remote control client.");
            Environment.Exit(1);
        }

        var dispatcher = provider.GetRequiredService<IUiDispatcher>();

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, dispatcher.ApplicationExitingToken);
        }
        catch (OperationCanceledException) { }

        // Output type is WinExe, so we need to explicitly exit.
        Environment.Exit(0);
    }
}