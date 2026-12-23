using System.Text.Json;
using MailKit.Net.Smtp;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using Monitaris.Server.Data;
using Monitaris.Server.Models;
using Monitaris.Server.Services.Email;
using Monitaris.Shared.Entities;

namespace Monitaris.Server.Services;

/// <summary>Linha da tela Servidor › Fila de e-mails (sem o corpo, para a lista ficar leve).</summary>
public sealed record EmailQueueRow(
    string ID,
    string To,
    string Subject,
    string? Source,
    EmailQueueStatus Status,
    int Attempts,
    string? LastError,
    string? AttachmentNames,
    bool IsSensitive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastAttemptAt,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? SentAt);

public sealed record EmailQueueCounts(int Pending, int Sent, int Failed);

/// <summary>
/// Fila de e-mails, como a fila de notificações do GLPI: todo e-mail é gravado, tentado na hora e,
/// se o SMTP falhar, tentado de novo em intervalos crescentes até o limite de tentativas.
/// </summary>
public interface IEmailQueue
{
    /// <summary>Grava o e-mail e tenta enviar na hora. Retorna se saiu nesta primeira tentativa.</summary>
    /// <param name="secrets">Links de acesso e códigos: saem no e-mail, mas são tirados do registro assim que ele é enviado.</param>
    Task<bool> EnqueueAndSend(
        string to,
        string? replyTo,
        string subject,
        string htmlBody,
        IReadOnlyCollection<EmailAttachment> attachments,
        string? organizationId,
        string? source,
        IReadOnlyCollection<string>? secrets = null);

    /// <summary>Tenta os e-mails pendentes cuja hora de nova tentativa chegou.</summary>
    Task<int> ProcessDue(CancellationToken cancellationToken);

    /// <summary>Volta um e-mail (falho ou pendente) para a fila e tenta na hora.</summary>
    Task<bool> Resend(string id);

    Task<bool> Delete(string id);

    /// <summary>Apaga enviados e falhos mais antigos que a retenção configurada.</summary>
    Task<int> Prune();

    Task<(IReadOnlyList<EmailQueueRow> Rows, int Total)> List(EmailQueueStatus? status, string? search, int skip, int take);

    Task<EmailQueueCounts> Counts();

    /// <summary>O e-mail como saiu (com o logo), para abrir na tela. Links de acesso aparecem removidos.</summary>
    Task<string?> GetBody(string id);
}

public class EmailQueueService : IEmailQueue
{
    public const string SensitiveBodyPlaceholder = "Conteúdo não guardado: este e-mail tinha um link de acesso (senha ou confirmação de conta).";
    public const string SecretMask = "[removido por segurança]";
    private const string PendingSensitiveMessage =
        "<p style=\"font-family:Segoe UI,Arial,sans-serif\">Este e-mail tem um link de acesso (senha, convite ou confirmação). " +
        "Ele aparece aqui depois de enviado, já sem o link.</p>";

    private static readonly TimeSpan[] _retryDelays =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15),
        TimeSpan.FromHours(1),
        TimeSpan.FromHours(4),
    ];

    // Um e-mail nunca é enviado por duas tentativas ao mesmo tempo (envio na hora x tarefa de fundo).
    private static readonly SemaphoreSlim _deliveryLock = new(1, 1);

    // Segredos dos e-mails ainda não enviados. Ficam só na memória: depois do envio, saem do corpo gravado.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> _pendingSecrets = new();

    private readonly IAppDbFactory _dbFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IEmailRenderer _renderer;
    private readonly ILogger<EmailQueueService> _logger;

    public EmailQueueService(
        IAppDbFactory dbFactory,
        IServiceScopeFactory scopeFactory,
        IEmailRenderer renderer,
        ILogger<EmailQueueService> logger)
    {
        _dbFactory = dbFactory;
        _scopeFactory = scopeFactory;
        _renderer = renderer;
        _logger = logger;
    }

    public async Task<bool> EnqueueAndSend(
        string to,
        string? replyTo,
        string subject,
        string htmlBody,
        IReadOnlyCollection<EmailAttachment> attachments,
        string? organizationId,
        string? source,
        IReadOnlyCollection<string>? secrets = null)
    {
        var secretList = (secrets ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().OrderByDescending(x => x.Length).ToArray();
        var isSensitive = secretList.Length > 0;
        var now = DateTimeOffset.UtcNow;
        var item = new EmailQueueItem
        {
            To = Truncate(to, 320),
            ReplyTo = string.IsNullOrWhiteSpace(replyTo) ? null : Truncate(replyTo, 320),
            Subject = Truncate(subject, 500),
            Body = htmlBody,
            OrganizationID = organizationId,
            Source = string.IsNullOrWhiteSpace(source) ? null : Truncate(source, 60),
            IsSensitive = isSensitive,
            Status = EmailQueueStatus.Pending,
            CreatedAt = now,
            // A tentativa na hora é feita logo abaixo; a tarefa de fundo só pega este e-mail se ela travar.
            NextAttemptAt = now.AddMinutes(3),
        };

        if (attachments.Count > 0)
        {
            item.AttachmentNames = Truncate(string.Join(", ", attachments.Select(x => x.FileName)), 1000);
            item.AttachmentsJson = JsonSerializer.Serialize(attachments);
        }

        try
        {
            using var db = _dbFactory.GetContext();
            db.EmailQueue.Add(item);
            await db.SaveChangesAsync();
            if (isSensitive)
            {
                _pendingSecrets[item.ID] = secretList;
            }
        }
        catch (Exception ex)
        {
            // Sem banco não há fila, mas o e-mail não pode deixar de sair por isso.
            _logger.LogError(ex, "Could not record e-mail in the queue. Sending without queue.");
            var settings = await GetSettings();
            var (ok, _) = await TrySend(settings, item, attachments);
            return ok;
        }

        return await Deliver(item.ID);
    }

    public async Task<int> ProcessDue(CancellationToken cancellationToken)
    {
        List<string> dueIds;
        using (var db = _dbFactory.GetContext())
        {
            var now = DateTimeOffset.UtcNow;
            dueIds = (await db.EmailQueue
                    .AsNoTracking()
                    .Where(x => x.Status == EmailQueueStatus.Pending)
                    .Select(x => new { x.ID, x.NextAttemptAt, x.CreatedAt })
                    .ToListAsync(cancellationToken))
                .Where(x => x.NextAttemptAt is null || x.NextAttemptAt <= now)
                .OrderBy(x => x.CreatedAt)
                .Take(50)
                .Select(x => x.ID)
                .ToList();
        }

        var sent = 0;
        foreach (var id in dueIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await Deliver(id))
            {
                sent++;
            }
        }
        return sent;
    }

    public async Task<bool> Resend(string id)
    {
        using (var db = _dbFactory.GetContext())
        {
            var item = await db.EmailQueue.FirstOrDefaultAsync(x => x.ID == id);
            if (item is null || item.Status == EmailQueueStatus.Sent)
            {
                return false;
            }
            if (item.IsSensitive && item.Body == SensitiveBodyPlaceholder)
            {
                return false;
            }
            item.Status = EmailQueueStatus.Pending;
            item.Attempts = 0;
            item.NextAttemptAt = DateTimeOffset.UtcNow.AddMinutes(3);
            await db.SaveChangesAsync();
        }
        return await Deliver(id);
    }

    public async Task<bool> Delete(string id)
    {
        using var db = _dbFactory.GetContext();
        var item = await db.EmailQueue.FirstOrDefaultAsync(x => x.ID == id);
        if (item is null)
        {
            return false;
        }
        db.EmailQueue.Remove(item);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<int> Prune()
    {
        var settings = await GetSettings();
        if (settings.EmailLogRetentionInDays <= 0)
        {
            return 0;
        }

        var cutoff = DateTimeOffset.UtcNow.AddDays(-settings.EmailLogRetentionInDays);
        using var db = _dbFactory.GetContext();
        var oldIds = (await db.EmailQueue
                .AsNoTracking()
                .Where(x => x.Status != EmailQueueStatus.Pending)
                .Select(x => new { x.ID, x.CreatedAt })
                .ToListAsync())
            .Where(x => x.CreatedAt < cutoff)
            .Select(x => x.ID)
            .ToList();

        var removed = 0;
        foreach (var chunk in oldIds.Chunk(500))
        {
            var items = await db.EmailQueue.Where(x => chunk.Contains(x.ID)).ToListAsync();
            db.EmailQueue.RemoveRange(items);
            removed += await db.SaveChangesAsync();
        }
        return removed;
    }

    public async Task<(IReadOnlyList<EmailQueueRow> Rows, int Total)> List(EmailQueueStatus? status, string? search, int skip, int take)
    {
        using var db = _dbFactory.GetContext();
        var query = db.EmailQueue.AsNoTracking();
        if (status is not null)
        {
            query = query.Where(x => x.Status == status);
        }

        var rows = (await query
                .Select(x => new EmailQueueRow(
                    x.ID, x.To, x.Subject, x.Source, x.Status, x.Attempts, x.LastError, x.AttachmentNames,
                    x.IsSensitive, x.CreatedAt, x.LastAttemptAt, x.NextAttemptAt, x.SentAt))
                .ToListAsync())
            .AsEnumerable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            rows = rows.Where(x =>
                x.To.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.Subject.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (x.Source?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        var list = rows.OrderByDescending(x => x.CreatedAt).ToList();
        return (list.Skip(skip).Take(take).ToList(), list.Count);
    }

    public async Task<EmailQueueCounts> Counts()
    {
        using var db = _dbFactory.GetContext();
        var groups = await db.EmailQueue
            .AsNoTracking()
            .GroupBy(x => x.Status)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync();
        int Get(EmailQueueStatus s) => groups.FirstOrDefault(g => g.Key == s)?.Count ?? 0;
        return new EmailQueueCounts(Get(EmailQueueStatus.Pending), Get(EmailQueueStatus.Sent), Get(EmailQueueStatus.Failed));
    }

    public async Task<string?> GetBody(string id)
    {
        using var db = _dbFactory.GetContext();
        var item = await db.EmailQueue.AsNoTracking().FirstOrDefaultAsync(x => x.ID == id);
        if (item is null)
        {
            return null;
        }
        if (item.IsSensitive && item.Status != EmailQueueStatus.Sent)
        {
            return _pendingSecrets.TryGetValue(item.ID, out var secretValues)
                ? await _renderer.ForPreview(Mask(item.Body, secretValues), item.OrganizationID)
                : PendingSensitiveMessage;
        }
        return await _renderer.ForPreview(item.Body, item.OrganizationID);
    }

    private static string Mask(string body, IEnumerable<string> secrets)
    {
        foreach (var secret in secrets.OrderByDescending(x => x.Length))
        {
            body = body.Replace(secret, SecretMask, StringComparison.Ordinal);
        }
        return body;
    }

    private async Task<bool> Deliver(string id)
    {
        await _deliveryLock.WaitAsync();
        try
        {
            using var db = _dbFactory.GetContext();
            var item = await db.EmailQueue.FirstOrDefaultAsync(x => x.ID == id);
            if (item is null || item.Status != EmailQueueStatus.Pending)
            {
                return item?.Status == EmailQueueStatus.Sent;
            }

            var settings = await GetSettings();
            var attachments = ReadAttachments(item);
            var (ok, error) = await TrySend(settings, item, attachments);

            var now = DateTimeOffset.UtcNow;
            item.Attempts++;
            item.LastAttemptAt = now;

            if (ok)
            {
                item.Status = EmailQueueStatus.Sent;
                item.SentAt = now;
                item.NextAttemptAt = null;
                item.LastError = null;
                // Não guarda o que não precisa mais: anexos e links de acesso (o resto do e-mail fica para consulta).
                item.AttachmentsJson = null;
                if (item.IsSensitive)
                {
                    item.Body = _pendingSecrets.TryRemove(item.ID, out var secretValues)
                        ? Mask(item.Body, secretValues)
                        : SensitiveBodyPlaceholder;
                }
            }
            else
            {
                item.LastError = Truncate(error ?? "Erro desconhecido.", 2000);
                var maxAttempts = Math.Clamp(settings.EmailMaxAttempts, 1, 20);
                if (item.Attempts >= maxAttempts)
                {
                    item.Status = EmailQueueStatus.Failed;
                    item.NextAttemptAt = null;
                }
                else
                {
                    var delay = _retryDelays[Math.Min(item.Attempts - 1, _retryDelays.Length - 1)];
                    item.NextAttemptAt = now + delay;
                }
            }

            await db.SaveChangesAsync();
            return ok;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while delivering queued e-mail {id}.", id);
            return false;
        }
        finally
        {
            _deliveryLock.Release();
        }
    }

    private async Task<(bool Ok, string? Error)> TrySend(
        SettingsModel settings,
        EmailQueueItem item,
        IReadOnlyCollection<EmailAttachment> attachments)
    {
        if (string.IsNullOrWhiteSpace(settings.SmtpHost) || string.IsNullOrWhiteSpace(settings.SmtpEmail))
        {
            return (false, "SMTP não configurado (Servidor › Configuração › E-mail).");
        }

        try
        {
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(settings.SmtpDisplayName, settings.SmtpEmail));
            message.To.Add(MailboxAddress.Parse(item.To));
            message.ReplyTo.Add(MailboxAddress.Parse(string.IsNullOrWhiteSpace(item.ReplyTo) ? settings.SmtpEmail : item.ReplyTo));
            message.Subject = item.Subject;

            var builder = new BodyBuilder { HtmlBody = item.Body };
            if (item.Body.Contains($"cid:{EmailRenderer.LogoContentId}", StringComparison.Ordinal))
            {
                // Logo da Personalização vai junto no e-mail: imagem de fora costuma ser bloqueada pelo Outlook e Gmail.
                var logo = await _renderer.GetLogo(item.OrganizationID);
                if (logo is not null)
                {
                    var resource = builder.LinkedResources.Add("logo.png", logo, new ContentType("image", "png"));
                    resource.ContentId = EmailRenderer.LogoContentId;
                }
                else
                {
                    builder.HtmlBody = item.Body.Replace($"cid:{EmailRenderer.LogoContentId}", "", StringComparison.Ordinal);
                }
            }
            foreach (var attachment in attachments)
            {
                builder.Attachments.Add(attachment.FileName, attachment.Content, ContentType.Parse(attachment.ContentType));
            }
            message.Body = builder.ToMessageBody();

            using var client = new SmtpClient { Timeout = 60_000 };
            if (!string.IsNullOrWhiteSpace(settings.SmtpLocalDomain))
            {
                client.LocalDomain = settings.SmtpLocalDomain;
            }
            client.CheckCertificateRevocation = settings.SmtpCheckCertificateRevocation;

            await client.ConnectAsync(settings.SmtpHost, settings.SmtpPort);
            if (!string.IsNullOrWhiteSpace(settings.SmtpUserName) &&
                !string.IsNullOrWhiteSpace(settings.SmtpPassword))
            {
                await client.AuthenticateAsync(settings.SmtpUserName, settings.SmtpPassword);
            }
            await client.SendAsync(message);
            await client.DisconnectAsync(true);

            _logger.LogInformation("Email successfully sent to {toEmail}.  Subject: \"{subject}\".", item.To, item.Subject);
            return (true, null);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while sending email to {toEmail}.", item.To);
            return (false, ex.Message);
        }
    }

    private IReadOnlyCollection<EmailAttachment> ReadAttachments(EmailQueueItem item)
    {
        if (string.IsNullOrWhiteSpace(item.AttachmentsJson))
        {
            return [];
        }
        try
        {
            return JsonSerializer.Deserialize<List<EmailAttachment>>(item.AttachmentsJson) ?? [];
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read attachments of queued e-mail {id}.", item.ID);
            return [];
        }
    }

    private async Task<SettingsModel> GetSettings()
    {
        using var scope = _scopeFactory.CreateScope();
        var dataService = scope.ServiceProvider.GetRequiredService<IDataService>();
        return await dataService.GetSettings();
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];
}

/// <summary>Tenta de novo, a cada minuto, os e-mails que falharam e ainda têm tentativas.</summary>
public class EmailQueueWorker : BackgroundService
{
    private readonly IEmailQueue _queue;
    private readonly ILogger<EmailQueueWorker> _logger;

    public EmailQueueWorker(IEmailQueue queue, ILogger<EmailQueueWorker> logger)
    {
        _queue = queue;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Dá tempo do banco migrar na subida.
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                var sent = await _queue.ProcessDue(stoppingToken);
                if (sent > 0)
                {
                    _logger.LogInformation("Sent {count} queued e-mail(s) on retry.", sent);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while processing the e-mail queue.");
            }
        }
        while (await WaitNext(timer, stoppingToken));
    }

    private static async Task<bool> WaitNext(PeriodicTimer timer, CancellationToken token)
    {
        try
        {
            return await timer.WaitForNextTickAsync(token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
