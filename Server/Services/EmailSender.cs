using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Monitaris.Server.Services.Email;
using Monitaris.Shared.Entities;

namespace Monitaris.Server.Services;

public interface IEmailSenderEx
{
    /// <summary>E-mail de um modelo (Servidor › Modelos de e-mail), com a moldura da organização.</summary>
    Task<bool> SendTemplateAsync(
        string to,
        string templateKey,
        IReadOnlyDictionary<string, string?> values,
        string? organizationId,
        IReadOnlyCollection<EmailAttachment>? attachments = null,
        string? replyTo = null);

    Task<bool> SendEmailAsync(string email, string replyTo, string subject, string htmlMessage, string? organizationID = null);

    Task<bool> SendEmailAsync(string email, string subject, string htmlMessage, string? organizationID = null);

    /// <summary>E-mail com anexos.</summary>
    Task<bool> SendEmailAsync(string email, string subject, string htmlMessage, IReadOnlyCollection<EmailAttachment> attachments);
}

public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

/// <summary>
/// Envia pela fila (Servidor › Fila de e-mails): grava, tenta na hora e, se o SMTP falhar, a fila tenta de novo.
/// Todo e-mail sai com a moldura (logo, cor e rodapé) e, quando tem modelo, com o texto editado em Modelos de e-mail.
/// </summary>
public class EmailSenderEx : IEmailSenderEx, IEmailSender<MonitarisUser>
{
    private readonly IDataService _dataService;
    private readonly IEmailQueue _queue;
    private readonly IEmailRenderer _renderer;

    public EmailSenderEx(
        IDataService dataService,
        IEmailQueue queue,
        IEmailRenderer renderer)
    {
        _dataService = dataService;
        _queue = queue;
        _renderer = renderer;
    }

    public async Task<bool> SendTemplateAsync(
        string to,
        string templateKey,
        IReadOnlyDictionary<string, string?> values,
        string? organizationId,
        IReadOnlyCollection<EmailAttachment>? attachments = null,
        string? replyTo = null)
    {
        var email = await _renderer.Render(templateKey, values, organizationId);
        return await _queue.EnqueueAndSend(to, replyTo, email.Subject, email.Html, attachments ?? [], organizationId, email.Source, email.Secrets);
    }

    // As páginas de conta entregam o link já codificado para HTML; o modelo codifica de novo, então volta ao texto.
    public Task SendConfirmationLinkAsync(MonitarisUser user, string email, string confirmationLink) =>
        SendTemplateAsync(email, EmailTemplateCatalog.ConfirmAccount,
            new Dictionary<string, string?> { ["link"] = WebUtility.HtmlDecode(confirmationLink) },
            user.OrganizationID);

    public Task SendPasswordResetCodeAsync(MonitarisUser user, string email, string resetCode) =>
        SendTemplateAsync(email, EmailTemplateCatalog.PasswordResetCode,
            new Dictionary<string, string?> { ["codigo"] = resetCode },
            user.OrganizationID);

    public Task SendPasswordResetLinkAsync(MonitarisUser user, string email, string resetLink) =>
        SendTemplateAsync(email, EmailTemplateCatalog.PasswordResetLink,
            new Dictionary<string, string?> { ["link"] = WebUtility.HtmlDecode(resetLink) },
            user.OrganizationID);

    public async Task<bool> SendEmailAsync(
        string toEmail,
        string replyTo,
        string subject,
        string htmlMessage,
        string? organizationID = null)
    {
        var html = await _renderer.ApplyLayout(subject, htmlMessage, organizationID);
        return await _queue.EnqueueAndSend(toEmail, replyTo, subject, html, [], organizationID, null);
    }

    public async Task<bool> SendEmailAsync(string email, string subject, string htmlMessage, IReadOnlyCollection<EmailAttachment> attachments)
    {
        var html = await _renderer.ApplyLayout(subject, htmlMessage, null);
        return await _queue.EnqueueAndSend(email, null, subject, html, attachments, null, null);
    }

    public async Task<bool> SendEmailAsync(string email, string subject, string htmlMessage, string? organizationID = null)
    {
        var settings = await _dataService.GetSettings();
        return await SendEmailAsync(email, settings.SmtpEmail, subject, htmlMessage, organizationID);
    }
}

public class EmailSenderFake(ILogger<EmailSenderFake> _logger) : IEmailSenderEx
{
    public Task<bool> SendTemplateAsync(
        string to,
        string templateKey,
        IReadOnlyDictionary<string, string?> values,
        string? organizationId,
        IReadOnlyCollection<EmailAttachment>? attachments = null,
        string? replyTo = null)
    {
        _logger.LogInformation(
            "Fake email (template {template}) sent to {email}. Values: {values}",
            templateKey,
            to,
            string.Join(", ", values.Select(x => $"{x.Key}={x.Value}")));
        return Task.FromResult(true);
    }

    public Task<bool> SendEmailAsync(string email, string subject, string htmlMessage, IReadOnlyCollection<EmailAttachment> attachments)
    {
        _logger.LogInformation(
            "Fake email sent.  To: {email}. Subject: {subject}. Attachments: {attachments}.",
            email,
            subject,
            string.Join(", ", attachments.Select(x => x.FileName)));
        return Task.FromResult(true);
    }

    public Task<bool> SendEmailAsync(string email, string replyTo, string subject, string htmlMessage, string? organizationID = null)
    {
        _logger.LogInformation(
            "Fake EmailSender registered in dev mode. " +
            "Email would have been sent to {email}." +
            "\n\nSubject: {EmailSubject}. " +
            "\n\nMessage: {EmailMessage}",
            email,
            subject,
            htmlMessage);
        return Task.FromResult(true);
    }

    public Task<bool> SendEmailAsync(string email, string subject, string htmlMessage, string? organizationID = null)
    {
        return SendEmailAsync(email, "", subject, htmlMessage, organizationID);
    }
}
