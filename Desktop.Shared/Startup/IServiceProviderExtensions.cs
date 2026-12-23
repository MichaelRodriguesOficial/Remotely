using Monitaris.Desktop.Shared.Abstractions;
using Monitaris.Desktop.Shared.Enums;
using Monitaris.Desktop.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Monitaris.Shared.Primitives;
using Monitaris.Shared.Protocol;
using System.CommandLine;
using System.Runtime.Versioning;
using Monitaris.Desktop.Native.Windows;

namespace Monitaris.Desktop.Shared.Startup;

public static class IServiceProviderExtensions
{
    /// <summary>
    /// Runs the remote control startup with the specified arguments.
    /// </summary>
    public static async Task<Result> UseRemoteControlClient(
        this IServiceProvider services,
        string host,
        AppMode mode,
        string pipeName,
        string sessionId,
        string accessKey,
        string requesterName,
        string organizationName,
        bool relaunch,
        string viewers,
        bool elevate)
    {
        try
        {
            var logger = services.GetRequiredService<ILogger<IServiceProvider>>();
            TaskScheduler.UnobservedTaskException += (object? sender, UnobservedTaskExceptionEventArgs e) =>
            {
                HandleUnobservedTask(e, logger);
            };

            if (OperatingSystem.IsWindows() && elevate)
            {
                RelaunchElevated();
                return Result.Ok();
            }

            // O agente passa o ID da sessão e a chave de acesso por variável de ambiente, fora da linha de comando.
            sessionId = TakeEnvironmentValue(LaunchEnvironment.SessionId, sessionId);
            accessKey = TakeEnvironmentValue(LaunchEnvironment.AccessKey, accessKey);

            var appState = services.GetRequiredService<IAppState>();
            appState.Configure(
                host ?? string.Empty,
                mode,
                sessionId ?? string.Empty,
                accessKey ?? string.Empty,
                requesterName ?? string.Empty,
                organizationName ?? string.Empty,
                pipeName ?? string.Empty,
                relaunch,
                viewers ?? string.Empty,
                elevate);

            StaticServiceProvider.Instance = services;

            var appStartup = services.GetRequiredService<IAppStartup>();
            await appStartup.Run();
            return Result.Ok();
        }
        catch (Exception ex)
        {
            services.GetService<ILogger<IServiceProvider>>()?
                .LogError(ex, "Error while starting the remote control client.");
            return Result.Fail(ex);
        }
       
    }

    /// <summary>
    /// Runs the remote control startup as a root command.  This uses the System.CommandLine package.
    /// </summary>
    /// <param name="services">The service provider fo rthe app using this library.</param>
    /// <param name="args">The original command line arguments passed into the app.</param>
    /// <param name="commandLineDescription">The description to use for the remote control command.</param>
    /// <param name="serverUri">
    /// Servidor confiável (do agente instalado ou embutido no download). Quando informado, o --host da
    /// linha de comando é ignorado: o servidor nunca vem de fora (ver <see cref="Utilities.TrustedServer"/>).
    /// </param>
    /// <param name="allowHostArgument">Só em desenvolvimento: aceita --host quando não há servidor confiável.</param>
    public static async Task<Result> UseRemoteControlClient(
        this IServiceProvider services,
        string[] args,
        string commandLineDescription,
        string serverUri = "",
        bool treatUnmatchedArgsAsErrors = true,
        bool allowHostArgument = false)
    {
        try
        {
            var rootCommand = CommandProvider.CreateRemoteControlCommand(true, commandLineDescription);

            rootCommand.SetAction(async (parseResult, cancellationToken) =>
            {
                var argumentHost = parseResult.GetValue<string>("--host") ?? string.Empty;
                var host = serverUri;
                if (string.IsNullOrWhiteSpace(host) && allowHostArgument)
                {
                    host = argumentHost;
                }
                else if (!string.IsNullOrWhiteSpace(argumentHost) &&
                    !string.Equals(argumentHost.TrimEnd('/'), host.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
                {
                    services.GetService<ILogger<IServiceProvider>>()?
                        .LogWarning("Ignoring --host {argumentHost}: the server comes from the installed agent or the downloaded file.", argumentHost);
                }

                // Como na versão anterior, uma falha durante a partida não derruba o processo:
                // ela já foi registrada no log, e o próprio cliente encerra a sessão pelos
                // caminhos normais (ShutdownService e timer de inatividade). Só erros de
                // argumentos devolvem código diferente de zero.
                await services.UseRemoteControlClient(
                    host,
                    parseResult.GetValue<AppMode>("--mode"),
                    parseResult.GetValue<string>("--pipe-name") ?? string.Empty,
                    parseResult.GetValue<string>("--session-id") ?? string.Empty,
                    parseResult.GetValue<string>("--access-key") ?? string.Empty,
                    parseResult.GetValue<string>("--requester-name") ?? string.Empty,
                    parseResult.GetValue<string>("--org-name") ?? string.Empty,
                    parseResult.GetValue<bool>("--relaunch"),
                    parseResult.GetValue<string>("--viewers") ?? string.Empty,
                    parseResult.GetValue<bool>("--elevate"));
                return 0;
            });

            rootCommand.TreatUnmatchedTokensAsErrors = treatUnmatchedArgsAsErrors;

            // Arquivos de resposta ("@arquivo") ficam desligados: um valor vindo do servidor
            // (como o nome do técnico) que comece com "@" não pode virar novos argumentos.
            var parsed = rootCommand.Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
            var result = await parsed.InvokeAsync();

            if (result == 0)
            {
                return Result.Ok();
            }

            return Result.Fail($"Remote control command returned code {result}.");
        }
        catch (Exception ex)
        {
            return Result.Fail(ex);
        }
    }

    private static string TakeEnvironmentValue(string name, string current)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (value is not null)
        {
            Environment.SetEnvironmentVariable(name, null);
        }
        return string.IsNullOrWhiteSpace(current) ? value ?? string.Empty : current;
    }

    // This shouldn't be required in modern .NET to prevent the app from crashing,
    // but it could be useful to log it.
    private static void HandleUnobservedTask(
        UnobservedTaskExceptionEventArgs e, 
        ILogger<IServiceProvider> logger)
    {
        e.SetObserved();
        logger.LogError(e.Exception, "An unobserved task exception occurred.");
    }

    [SupportedOSPlatform("windows")]
    private static void RelaunchElevated()
    {
        var commandLine = Win32Interop.GetCommandLine().Replace(" --elevate", "");

        Console.WriteLine($"Elevating process {commandLine}.");
        var result = Win32Interop.CreateInteractiveSystemProcess(
            commandLine,
            -1,
            false,
            out var procInfo);
        Console.WriteLine($"Elevate result: {result}. Process ID: {procInfo.dwProcessId}.");
        Environment.Exit(0);
    }
}
