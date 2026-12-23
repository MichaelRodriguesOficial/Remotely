using Monitaris.Desktop.Shared.Abstractions;
using Monitaris.Desktop.Shared.Services;
using System.Diagnostics;

namespace Monitaris.Desktop.Win.Services;

/// <summary>
/// Evita várias cópias do app do modo autônomo na mesma sessão do Windows.
/// Cada cópia autônoma abre um evento nomeado só dela. Ao iniciar, a cópia nova sinaliza as mais antigas
/// da mesma sessão: as que não têm técnico conectado saem na hora (antes esperavam 30 s); as que ainda
/// atendem alguém continuam até ele sair. O app do modo assistido e o do chat não participam.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static class InstanceCoordinator
{
    private const string Prefix = @"Local\Monitaris_Desktop_Unattended_";

    public static void Start(IAppState appState, IShutdownService shutdownService, ILogger logger, CancellationToken cancellationToken)
    {
        using var current = Process.GetCurrentProcess();
        var myId = current.Id;
        var mySession = current.SessionId;
        var myStart = SafeStartTime(current) ?? DateTime.Now;

        EventWaitHandle signal;
        try
        {
            signal = new EventWaitHandle(false, EventResetMode.AutoReset, Prefix + myId);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not create the instance coordination event.");
            return;
        }

        _ = Task.Run(async () =>
        {
            using (signal)
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    if (!signal.WaitOne(TimeSpan.FromSeconds(1)))
                    {
                        continue;
                    }

                    // Um técnico pode estar a caminho: pedido de acesso na tela do usuário ou transmissão
                    // começando. Antes, a cópia mais nova derrubava a mais velha nesse meio-tempo e o pedido
                    // de acesso sumia antes do usuário aceitar. Uma cópia recém-aberta também espera o técnico chegar.
                    var now = DateTimeOffset.Now;
                    foreach (var pending in appState.PendingViewers)
                    {
                        if (appState.Viewers.ContainsKey(pending.Key) || now - pending.Value > TimeSpan.FromSeconds(30))
                        {
                            appState.PendingViewers.TryRemove(pending.Key, out _);
                        }
                    }
                    var justStarted = DateTime.Now - myStart < TimeSpan.FromSeconds(20);

                    if (appState.Viewers.IsEmpty && appState.PendingViewers.IsEmpty && !justStarted)
                    {
                        logger.LogInformation("A newer unattended instance started in this session and no viewer is connected here. Shutting down.");
                        await shutdownService.Shutdown();
                        return;
                    }

                    logger.LogInformation("A newer unattended instance started, but this one has (or is about to have) viewers. Staying until they leave.");
                }
            }
        }, CancellationToken.None);

        foreach (var process in Process.GetProcessesByName(current.ProcessName))
        {
            using (process)
            {
                try
                {
                    if (process.Id == myId || process.SessionId != mySession)
                    {
                        continue;
                    }

                    if (SafeStartTime(process) is { } started && started > myStart)
                    {
                        continue;
                    }

                    if (EventWaitHandle.TryOpenExisting(Prefix + process.Id, out var older))
                    {
                        using (older)
                        {
                            older.Set();
                        }
                        logger.LogInformation("Asked older unattended instance {pid} to yield.", process.Id);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Could not signal process {pid}.", process.Id);
                }
            }
        }
    }

    private static DateTime? SafeStartTime(Process process)
    {
        try
        {
            return process.StartTime;
        }
        catch
        {
            return null;
        }
    }
}
