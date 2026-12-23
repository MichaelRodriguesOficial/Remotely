using System.Net;
using System.Text.RegularExpressions;
using Monitaris.Server.Models;

namespace Monitaris.Server.Services.Email;

public sealed record RenderedEmail(string Subject, string Html, string Source, IReadOnlyList<string> Secrets);

/// <summary>Monta o e-mail final: modelo (padrão ou editado), variáveis e a moldura com logo, cor e rodapé.</summary>
public interface IEmailRenderer
{
    /// <param name="subjectOverride">Para a pré-visualização da tela de modelos (texto ainda não salvo).</param>
    Task<RenderedEmail> Render(
        string templateKey,
        IReadOnlyDictionary<string, string?> values,
        string? organizationId,
        string? subjectOverride = null,
        string? bodyOverride = null,
        EmailLayoutSettings? layoutOverride = null);

    /// <summary>E-mail sem modelo (alertas da API, por exemplo): só ganha a moldura.</summary>
    Task<string> ApplyLayout(string subject, string bodyHtml, string? organizationId, EmailLayoutSettings? layoutOverride = null);

    /// <summary>Logo da Personalização para ir junto no e-mail (cid:monitaris-logo).</summary>
    Task<byte[]?> GetLogo(string? organizationId);

    /// <summary>HTML para abrir no navegador: troca cid:monitaris-logo pela imagem.</summary>
    Task<string> ForPreview(string html, string? organizationId);
}

public partial class EmailRenderer : IEmailRenderer
{
    public const string LogoContentId = "monitaris-logo";
    private const string DefaultAccent = "#4f46e5";

    private readonly IServiceScopeFactory _scopeFactory;

    public EmailRenderer(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task<RenderedEmail> Render(
        string templateKey,
        IReadOnlyDictionary<string, string?> values,
        string? organizationId,
        string? subjectOverride = null,
        string? bodyOverride = null,
        EmailLayoutSettings? layoutOverride = null)
    {
        var definition = EmailTemplateCatalog.Get(templateKey)
            ?? throw new ArgumentException($"Modelo de e-mail desconhecido: {templateKey}", nameof(templateKey));

        var context = await GetContext(organizationId);
        context.Settings.EmailTemplates.TryGetValue(definition.Key, out var saved);

        var subjectTemplate = FirstFilled(subjectOverride, saved?.Subject, definition.DefaultSubject);
        var bodyTemplate = FirstFilled(bodyOverride, saved?.Body, definition.DefaultBody);

        var all = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["empresa"] = context.CompanyName,
            ["painel"] = context.PanelUrl,
            ["data"] = DateTimeOffset.Now.ToString("dd/MM/yyyy HH:mm"),
        };
        foreach (var (key, value) in values)
        {
            all[key] = value;
        }

        var htmlVariables = definition.Variables.Where(x => x.IsHtml).Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var subject = Replace(subjectTemplate, all, _ => false, encode: false);
        subject = Regex.Replace(subject, @"\s+", " ").Trim();
        var body = Replace(bodyTemplate, all, htmlVariables.Contains, encode: true);
        // Botão ou link sem endereço (ex.: servidor sem "Endereço do servidor" configurado) não aparece.
        body = EmptyLinkRegex().Replace(body, string.Empty);
        body = EmptyParagraphRegex().Replace(body, string.Empty);


        var secrets = (definition.Secrets ?? [])
            .Select(name => all.TryGetValue(name, out var v) ? v : null)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .SelectMany(v => new[] { v!, WebUtility.HtmlEncode(v!) })
            .Distinct()
            .ToList();

        var html = BuildLayout(subject, body, context, layoutOverride ?? context.Settings.EmailLayout);
        return new RenderedEmail(subject, html, definition.Name, secrets);
    }

    public async Task<string> ApplyLayout(string subject, string bodyHtml, string? organizationId, EmailLayoutSettings? layoutOverride = null)
    {
        var context = await GetContext(organizationId);
        return BuildLayout(subject, bodyHtml, context, layoutOverride ?? context.Settings.EmailLayout);
    }

    public async Task<byte[]?> GetLogo(string? organizationId)
    {
        var context = await GetContext(organizationId);
        return context.Logo is { Length: > 0 } ? context.Logo : null;
    }

    public async Task<string> ForPreview(string html, string? organizationId)
    {
        if (!html.Contains($"cid:{LogoContentId}", StringComparison.Ordinal))
        {
            return html;
        }
        var logo = await GetLogo(organizationId);
        var src = logo is null ? "" : "data:image/png;base64," + Convert.ToBase64String(logo);
        return html.Replace($"cid:{LogoContentId}", src, StringComparison.Ordinal);
    }

    private static string FirstFilled(params string?[] values) =>
        values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? string.Empty;

    private static string Replace(string template, IReadOnlyDictionary<string, string?> values, Func<string, bool> isHtml, bool encode)
    {
        return VariableRegex().Replace(template, match =>
        {
            var name = match.Groups[1].Value;
            if (!values.TryGetValue(name, out var value))
            {
                // Variável que não existe neste e-mail: some, em vez de aparecer "{{x}}" para o destinatário.
                return string.Empty;
            }
            value ??= string.Empty;
            if (!encode)
            {
                return value;
            }
            if (isHtml(name))
            {
                return value;
            }
            // Quebras de linha viram <br> (mensagens de erro, saída de script).
            return WebUtility.HtmlEncode(value).Replace("\r\n", "\n").Replace("\n", "<br>");
        });
    }

    private string BuildLayout(string subject, string body, EmailContext context, EmailLayoutSettings layout)
    {
        body = InlineStyles(body, Accent(context, layout));

        if (!layout.Enabled)
        {
            return $"""
                <!DOCTYPE html>
                <html lang="pt-BR"><head><meta charset="utf-8"><title>{WebUtility.HtmlEncode(subject)}</title></head>
                <body style="font-family:Segoe UI,Arial,sans-serif;font-size:14px;line-height:1.5;color:#1f2937">{body}</body></html>
                """;
        }

        var accent = Accent(context, layout);
        var header = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(layout.HeaderText) ? context.CompanyName : Simple(layout.HeaderText, context));
        var footer = WebUtility.HtmlEncode(Simple(string.IsNullOrWhiteSpace(layout.FooterText) ? EmailLayoutSettings.DefaultFooter : layout.FooterText, context))
            .Replace("\n", "<br>");
        var logo = layout.ShowLogo && context.Logo is { Length: > 0 }
            ? $"""<img src="cid:{LogoContentId}" alt="" width="36" height="36" style="display:block;width:36px;height:36px;border-radius:8px;border:0">"""
            : string.Empty;
        var logoCell = logo.Length > 0 ? $"""<td width="48" style="padding-right:12px">{logo}</td>""" : string.Empty;

        return $"""
            <!DOCTYPE html>
            <html lang="pt-BR">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>{WebUtility.HtmlEncode(subject)}</title></head>
            <body style="margin:0;padding:0;background:#f3f4f6">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f3f4f6;padding:24px 12px">
              <tr><td align="center">
                <table role="presentation" width="600" cellpadding="0" cellspacing="0" style="width:100%;max-width:600px;background:#ffffff;border-radius:12px;overflow:hidden;border:1px solid #e5e7eb">
                  <tr><td style="background:{accent};padding:16px 24px">
                    <table role="presentation" cellpadding="0" cellspacing="0"><tr>
                      {logoCell}
                      <td style="font-family:Segoe UI,Arial,sans-serif;font-size:18px;font-weight:600;color:#ffffff">{header}</td>
                    </tr></table>
                  </td></tr>
                  <tr><td style="padding:24px;font-family:Segoe UI,Arial,sans-serif;font-size:14px;line-height:1.55;color:#1f2937">
            {body}
                  </td></tr>
                  <tr><td style="padding:14px 24px;background:#f9fafb;border-top:1px solid #e5e7eb;font-family:Segoe UI,Arial,sans-serif;font-size:12px;color:#6b7280">{footer}</td></tr>
                </table>
              </td></tr>
            </table>
            </body>
            </html>
            """;
    }

    private static string Accent(EmailContext context, EmailLayoutSettings layout)
    {
        foreach (var candidate in new[] { layout.AccentColor, context.BrandingAccent })
        {
            if (!string.IsNullOrWhiteSpace(candidate) && ColorRegex().IsMatch(candidate.Trim()))
            {
                return candidate.Trim();
            }
        }
        return DefaultAccent;
    }

    private static string Simple(string text, EmailContext context) =>
        text.Replace("{{empresa}}", context.CompanyName, StringComparison.OrdinalIgnoreCase)
            .Replace("{{painel}}", context.PanelUrl, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Os programas de e-mail (Outlook, Gmail) ignoram boa parte do CSS em &lt;style&gt;. As classes
    /// simples dos modelos (botao, discreto, destaque, selo, dados) viram estilo na própria tag.
    /// </summary>
    private static string InlineStyles(string body, string accent)
    {
        var styles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["botao"] = $"display:inline-block;background:{accent};color:#ffffff;text-decoration:none;padding:10px 18px;border-radius:8px;font-weight:600",
            ["discreto"] = "color:#6b7280;font-size:12px",
            ["destaque"] = "font-size:26px;font-weight:700;letter-spacing:4px;margin:12px 0",
            ["selo"] = "display:inline-block;color:#ffffff;border-radius:4px;padding:2px 8px;font-weight:600",
            ["dados"] = "border-collapse:collapse;margin:8px 0 12px;font-size:13px",
        };

        body = ClassRegex().Replace(body, match =>
        {
            var tag = match.Groups["tag"].Value;
            var attrs = match.Groups["attrs"].Value;
            var classMatch = Regex.Match(attrs, "\\sclass=\"([^\"]*)\"");
            if (!classMatch.Success)
            {
                return match.Value;
            }
            var css = string.Join(";", classMatch.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(styles.ContainsKey).Select(c => styles[c]));
            if (css.Length == 0)
            {
                return match.Value;
            }
            var styleMatch = Regex.Match(attrs, "\\sstyle=\"([^\"]*)\"");
            if (styleMatch.Success)
            {
                attrs = attrs.Replace(styleMatch.Value, $" style=\"{css};{styleMatch.Groups[1].Value}\"");
            }
            else
            {
                attrs += $" style=\"{css}\"";
            }
            return $"<{tag}{attrs}>";
        });

        // Células sem estilo (tabelas de dados) ganham borda e espaço.
        body = Regex.Replace(body, "<td>", "<td style=\"padding:6px 10px;border:1px solid #e5e7eb;vertical-align:top\">", RegexOptions.IgnoreCase);
        body = Regex.Replace(body, "<pre>", "<pre style=\"background:#f3f4f6;border-radius:6px;padding:10px;font-size:12px;white-space:pre-wrap;word-break:break-word\">", RegexOptions.IgnoreCase);
        return body;
    }

    private async Task<EmailContext> GetContext(string? organizationId)
    {
        using var scope = _scopeFactory.CreateScope();
        var dataService = scope.ServiceProvider.GetRequiredService<IDataService>();
        var settings = await dataService.GetSettings();

        if (string.IsNullOrWhiteSpace(organizationId))
        {
            var defaultOrg = await dataService.GetDefaultOrganization();
            organizationId = defaultOrg.IsSuccess ? defaultOrg.Value.ID : null;
        }

        string companyName = "Monitaris";
        string? accent = null;
        byte[]? logo = null;
        if (!string.IsNullOrWhiteSpace(organizationId))
        {
            var orgName = await dataService.GetOrganizationNameById(organizationId);
            if (orgName.IsSuccess && !string.IsNullOrWhiteSpace(orgName.Value))
            {
                companyName = orgName.Value;
            }
            var branding = await dataService.GetBrandingInfo(organizationId);
            if (branding.IsSuccess)
            {
                if (!string.IsNullOrWhiteSpace(branding.Value.PanelName))
                {
                    companyName = branding.Value.PanelName.Trim();
                }
                accent = branding.Value.AccentColor;
                logo = branding.Value.Icon;
            }
        }

        return new EmailContext(settings, companyName, settings.ServerUrl?.TrimEnd('/') ?? string.Empty, accent, logo);
    }

    private sealed record EmailContext(SettingsModel Settings, string CompanyName, string PanelUrl, string? BrandingAccent, byte[]? Logo);

    [GeneratedRegex(@"\{\{\s*([a-zA-Z_]+)\s*\}\}")]
    private static partial Regex VariableRegex();

    [GeneratedRegex(@"<(?<tag>[a-zA-Z][a-zA-Z0-9]*)(?<attrs>\s[^<>]*?class=""[^""]*""[^<>]*?)\s*/?>")]
    private static partial Regex ClassRegex();

    [GeneratedRegex(@"<a\b[^>]*\bhref=""\s*""[^>]*>.*?</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex EmptyLinkRegex();

    [GeneratedRegex(@"<p\b[^>]*>\s*</p>", RegexOptions.IgnoreCase)]
    private static partial Regex EmptyParagraphRegex();

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColorRegex();
}
