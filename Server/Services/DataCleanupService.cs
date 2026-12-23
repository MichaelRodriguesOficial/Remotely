using Monitaris.Shared.Services;

namespace Monitaris.Server.Services;

public class DataCleanupService : BackgroundService, IDisposable
{
    private readonly ILogger<DataCleanupService> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ISystemTime _systemTime;

    public DataCleanupService(
        IServiceScopeFactory scopeFactory,
        ISystemTime systemTime,
        ILogger<DataCleanupService> logger)
    {
        _scopeFactory = scopeFactory;
        _systemTime = systemTime;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        await CloseOrphanSessionLogs();
        await PerformCleanup();

        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                _ = await timer.WaitForNextTickAsync(stoppingToken);
                await PerformCleanup();
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Application is shutting down.  Stopping data cleanup service.");
            }

        }
    }

    private async Task PerformCleanup()
    {
        try
        {
            await RemoveExpiredDbRecords();
            await RemoveExpiredRecordings();
            await RemoveExpiredSessionLogs();
            await RemoveExpiredEmails();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during data cleanup.");
        }
    }

    private async Task RemoveExpiredDbRecords()
    {
        using var scope = _scopeFactory.CreateScope();
        var dataService = scope.ServiceProvider.GetRequiredService<IDataService>();
        await dataService.CleanupOldRecords();
    }

    private async Task CloseOrphanSessionLogs()
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var audit = scope.ServiceProvider.GetRequiredService<IRemoteControlAuditService>();
            var closed = await audit.CloseOrphans();
            if (closed > 0)
            {
                _logger.LogInformation("Marked {count} remote control session log(s) left open by a restart.", closed);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while closing orphan remote control session logs.");
        }
    }

    /// <summary>Histórico de sessões remotas: guarda pelo menos 1 ano (ou mais, se a retenção for maior).</summary>
    private async Task RemoveExpiredSessionLogs()
    {
        using var scope = _scopeFactory.CreateScope();
        var dataService = scope.ServiceProvider.GetRequiredService<IDataService>();
        var audit = scope.ServiceProvider.GetRequiredService<IRemoteControlAuditService>();
        var settings = await dataService.GetSettings();
        if (settings.KeepsDataForever)
        {
            return;
        }
        var days = Math.Max(365, settings.DataRetentionInDays);
        var removed = await audit.Prune(TimeSpan.FromDays(days));
        if (removed > 0)
        {
            _logger.LogInformation("Removed {count} remote control session log(s) older than {days} days.", removed, days);
        }
    }

    /// <summary>Fila de e-mails: enviados e falhos saem depois da retenção própria (Servidor › Configuração › E-mail).</summary>
    private async Task RemoveExpiredEmails()
    {
        using var scope = _scopeFactory.CreateScope();
        var queue = scope.ServiceProvider.GetRequiredService<IEmailQueue>();
        var removed = await queue.Prune();
        if (removed > 0)
        {
            _logger.LogInformation("Removed {count} e-mail(s) from the queue log.", removed);
        }
    }

    private async Task RemoveExpiredRecordings()
    {
        using var scope = _scopeFactory.CreateScope();
        var dataService = scope.ServiceProvider.GetRequiredService<IDataService>();
        var settings = await dataService.GetSettings();

        if (!Directory.Exists(SessionRecordingSink.RecordingsDirectory))
        {
            return;
        }

        if (settings.KeepsDataForever)
        {
            return;
        }
        var expirationDate = settings.RetentionCutoff(_systemTime.Now).UtcDateTime;

        var files = Directory
            .GetFiles(
                SessionRecordingSink.RecordingsDirectory,
                "*.webm",
                SearchOption.AllDirectories)
            .Select(x => new FileInfo(x))
            .Where(x => x.CreationTimeUtc < expirationDate)
            .ToList();

        foreach (var file in files)
        {
            try
            {
                file.Delete();
                _logger.LogInformation("Expired recording deleted: {file}", file.FullName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while deleting expired recording: {file}", file);
            }
        }
    }
}
