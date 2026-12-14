using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Remotely.Shared.Entities;

namespace Remotely.Server.Services;

public interface IEmailSenderEx
{
    Task<bool> SendEmailAsync(string email, string replyTo, string subject, string htmlMessage, string? organizationID = null);

    Task<bool> SendEmailAsync(string email, string subject, string htmlMessage, string? organizationID = null);

    /// <summary>E-mail com anexos (relatórios exportados).</summary>
    Task<bool> SendEmailAsync(string email, string subject, string htmlMessage, IReadOnlyCollection<EmailAttachment> attachments);
}

public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

/// <summary>
/// Envia pela fila (Servidor › Fila de e-mails): grava, tenta na hora e, se o SMTP falhar, a fila tenta de novo.
/// </summary>
public class EmailSenderEx : IEmailSenderEx, IEmailSender<RemotelyUser>
{
    private readonly IDataService _dataService;
    private readonly IEmailQueue _queue;

    public EmailSenderEx(
        IDataService dataService,
        IEmailQueue queue)
    {
        _dataService = dataService;
        _queue = queue;
    }

    public async Task SendConfirmationLinkAsync(RemotelyUser user, string email, string confirmationLink)
    {
        // O link já chega codificado para HTML (páginas de conta).
        var link = confirmationLink;
        await _queue.EnqueueAndSend(
            email,
            null,
            "Confirme sua conta",
            "Para confirmar sua conta, clique no link abaixo:<br/><br/>" +
            $"<a href=\"{link}\">{link}</a>",
            [],
            user.OrganizationID,
            "Conta",
            isSensitive: true);
    }

    public Task<bool> SendEmailAsync(
        string toEmail,
        string replyTo,
        string subject,
        string htmlMessage,
        string? organizationID = null) =>
        _queue.EnqueueAndSend(toEmail, replyTo, subject, htmlMessage, [], organizationID, null, isSensitive: false);

    public Task<bool> SendEmailAsync(string email, string subject, string htmlMessage, IReadOnlyCollection<EmailAttachment> attachments) =>
        _queue.EnqueueAndSend(email, null, subject, htmlMessage, attachments, null, attachments.Count > 0 ? "Relatório" : null, isSensitive: false);

    public async Task<bool> SendEmailAsync(string email, string subject, string htmlMessage, string? organizationID = null)
    {
        var settings = await _dataService.GetSettings();
        return await SendEmailAsync(email, settings.SmtpEmail, subject, htmlMessage, organizationID);
    }

    public async Task SendPasswordResetCodeAsync(RemotelyUser user, string email, string resetCode)
    {
        await _queue.EnqueueAndSend(
            email,
            null,
            "Código para redefinir a senha",
            $"Foi pedido um código para redefinir a senha da sua conta. Código: <strong>{System.Net.WebUtility.HtmlEncode(resetCode)}</strong>",
            [],
            user.OrganizationID,
            "Senha",
            isSensitive: true);
    }

    public async Task SendPasswordResetLinkAsync(RemotelyUser user, string email, string resetLink)
    {
        // O link já chega codificado para HTML (Esqueci a senha).
        var link = resetLink;
        await _queue.EnqueueAndSend(
            email,
            null,
            "Redefinir a senha",
            "Foi pedida a redefinição da senha da sua conta. Se não foi você, ignore este e-mail.<br/><br/>" +
            $"Para criar uma senha nova, abra o link: <a href=\"{link}\">{link}</a>",
            [],
            user.OrganizationID,
            "Senha",
            isSensitive: true);
    }
}

public class EmailSenderFake(ILogger<EmailSenderFake> _logger) : IEmailSenderEx
{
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