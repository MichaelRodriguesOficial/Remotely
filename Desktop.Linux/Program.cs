using Monitaris.Desktop.Shared.Abstractions;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Monitaris.Shared.Services;
using Monitaris.Desktop.Shared.Services;
using System.Diagnostics;
using Monitaris.Shared.Utilities;
using Monitaris.Desktop.Shared.Utilities;
using Monitaris.Desktop.Shared.Startup;
using Monitaris.Desktop.Linux.Startup;
using Monitaris.Desktop.UI.Services;
using Avalonia;
using Monitaris.Desktop.UI;

namespace Monitaris.Desktop.Linux;

public class Program
{
    // This is needed for the visual designer to work.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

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

        services.AddSingleton<IEmbeddedServerDataProvider, EmbeddedServerDataProvider>();
        services.AddRemoteControlLinux();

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


        Console.WriteLine("Press Ctrl + C to exit.");

        var shutdownService = provider.GetRequiredService<IShutdownService>();
        Console.CancelKeyPress += async (s, e) =>
        {
            await shutdownService.Shutdown();
        };

        var dispatcher = provider.GetRequiredService<IUiDispatcher>();
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, dispatcher.ApplicationExitingToken);
        }
        catch (TaskCanceledException) { }
    }
}