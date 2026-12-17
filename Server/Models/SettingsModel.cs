using System.Text.Json.Serialization;
using Remotely.Server.Services;
using Remotely.Shared.Enums;

namespace Remotely.Server.Models;

public class SettingsModel
{
    public static Guid DbKey { get; } = Guid.Parse("a35d6212-c0b7-49b2-89e1-7ba497f94a35");

    public bool AllowApiLogin { get; set; }
    public List<string> BannedDevices { get; set; } = [];
    /// <summary>Dias que alertas, resultados, arquivos compartilhados e gravações ficam guardados. Zero ou menos: para sempre.</summary>
    public double DataRetentionInDays { get; set; } = 90;

    /// <summary>Retenção zero ou negativa: nada é apagado por idade.</summary>
    [JsonIgnore]
    public bool KeepsDataForever => DataRetentionInDays <= 0;

    /// <summary>Registros mais antigos que isto podem ser apagados (nunca, se <see cref="KeepsDataForever"/>).</summary>
    public DateTimeOffset RetentionCutoff(DateTimeOffset now) =>
        KeepsDataForever ? DateTimeOffset.MinValue : now.AddDays(-DataRetentionInDays);

    /// <summary>Dias que a fila de e-mails (enviados e com falha) fica guardada. Zero ou menos: para sempre.</summary>
    public double EmailLogRetentionInDays { get; set; } = 30;

    /// <summary>Tentativas de envio antes de marcar o e-mail como falho.</summary>
    public int EmailMaxAttempts { get; set; } = 5;

    /// <summary>
    /// Conexão direta (beta): a imagem e o som vão do computador direto para o navegador do técnico (WebRTC),
    /// sem passar pelo servidor. Teclado, mouse e permissões continuam passando pelo servidor.
    /// Se a conexão direta não abrir, tudo segue pelo servidor como antes.
    /// </summary>
    public bool RemoteControlDirectConnection { get; set; } = true;

    /// <summary>
    /// Servidores STUN: ajudam a achar caminho direto quando o técnico está fora da rede (ex.: 4G).
    /// Vazio: só a rede local/VPN.
    /// </summary>
    public string RtcStunUrls { get; set; } = "stun:stun.l.google.com:19302";

    /// <summary>Servidores TURN (ex.: turn:turn.empresa.com.br:3478?transport=udp), para quando não há caminho direto.</summary>
    public string RtcTurnUrls { get; set; } = string.Empty;

    /// <summary>Segredo do TURN (o mesmo do <c>static-auth-secret</c> do coturn). Fica só no servidor.</summary>
    public string RtcTurnSecret { get; set; } = string.Empty;

    /// <summary>Textos editados em Servidor › Modelos de e-mail, por tipo. Tipo ausente = texto padrão.</summary>
    public Dictionary<string, Remotely.Server.Services.Email.EmailTemplateOverride> EmailTemplates { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Moldura de todos os e-mails (logo, cor e rodapé).</summary>
    public Remotely.Server.Services.Email.EmailLayoutSettings EmailLayout { get; set; } = new();
    public bool EnableRemoteControlRecording { get; set; }
    public bool EnableWindowsEventLog { get; set; }
    public bool EnforceAttendedAccess { get; set; }

    /// <summary>
    /// Recusa agentes sem chave (versões antigas). Ligue depois que todos os computadores atualizarem:
    /// computadores já registrados sempre precisam da chave certa.
    /// </summary>
    public bool RequireAgentKey { get; set; }
    public bool ForceClientHttps { get; set; }
    public List<string> KnownProxies { get; set; } = [];
    public int MaxConcurrentUpdates { get; set; } = 10;

    /// <summary>Agente que conecta numa versão mais antiga que a deste servidor é atualizado sozinho.</summary>
    public bool AutoUpdateAgents { get; set; } = true;
    public int MaxOrganizationCount { get; set; } = 1;
    public string MessageOfTheDay { get; set; } = string.Empty;
    public bool RedirectToHttps { get; set; } = true;
    public bool RemoteControlNotifyUser { get; set; } = true;

    /// <summary>
    /// Localização: completa com o endereço (OpenStreetMap/Nominatim) e usa o IP público (ipwho.is)
    /// quando o computador não tem serviço de localização.
    /// </summary>
    public bool LocationExternalLookups { get; set; } = true;

    /// <summary>Guarda no servidor (criptografadas) as chaves de recuperação do BitLocker lidas na conformidade.</summary>
    public bool EscrowBitLockerKeys { get; set; } = true;

    /// <summary>Aceite do usuário: um de <see cref="ConsentModes"/>.</summary>
    public string RemoteControlConsent { get; set; } = ConsentModes.AutoAccept;

    /// <summary>Segundos até o aceite automático (modo AutoAccept).</summary>
    public int RemoteControlConsentSeconds { get; set; } = 30;

    /// <summary>Encerra a sessão sem mouse/teclado do técnico por este tempo (0 = nunca).</summary>
    public int RemoteControlIdleMinutes { get; set; } = 15;

    /// <summary>URL (ex.: webhook do n8n) chamada quando uma sessão começa em grupo com aviso ligado.</summary>
    public string RemoteControlNotifyWebhook { get; set; } = string.Empty;

    /// <summary>E-mails (separados por vírgula ou ;) avisados quando uma sessão começa em grupo com aviso ligado.</summary>
    public string RemoteControlNotifyEmails { get; set; } = string.Empty;

    /// <summary>GLPI para registrar a anotação da sessão como chamado ou acompanhamento (ex.: https://glpi.empresa.com.br).</summary>
    public string GlpiUrl { get; set; } = string.Empty;

    /// <summary>App-Token do cliente de API do GLPI (Configurar → Geral → API).</summary>
    public string GlpiAppToken { get; set; } = string.Empty;

    /// <summary>Token de API do usuário do GLPI que abre os chamados.</summary>
    public string GlpiUserToken { get; set; } = string.Empty;
    /// <summary>Mantido só por compatibilidade com configurações salvas: o controle remoto sempre exige login.</summary>
    public bool RemoteControlRequiresAuthentication { get; set; } = true;

    // ----- Política de senha (vale para senhas novas; a validade vale para todos) -----
    // Padrões iguais ao que o servidor já exigia: 8 caracteres com maiúscula, minúscula e número.

    /// <summary>Tamanho mínimo da senha (6 a 128).</summary>
    public int PasswordMinLength { get; set; } = 8;
    public bool PasswordRequireUppercase { get; set; } = true;
    public bool PasswordRequireLowercase { get; set; } = true;
    public bool PasswordRequireDigit { get; set; } = true;
    public bool PasswordRequireSymbol { get; set; }

    /// <summary>A senha não pode conter o e-mail nem o nome da pessoa.</summary>
    public bool PasswordDisallowPersonalInfo { get; set; } = true;

    /// <summary>Dias até a senha vencer e precisar ser trocada (0 = não vence).</summary>
    public int PasswordMaxAgeDays { get; set; }

    /// <summary>Tentativas erradas seguidas até bloquear a conta (0 = não bloqueia).</summary>
    public int LockoutMaxFailedAttempts { get; set; } = 5;

    /// <summary>Minutos que a conta fica bloqueada depois das tentativas erradas.</summary>
    public int LockoutMinutes { get; set; } = 15;
    public bool Require2FA { get; set; }
    public string ServerUrl { get; set; } = string.Empty;

    /// <summary>Roda os testes rápidos de diagnóstico sozinho nos dispositivos online.</summary>
    public bool ScheduledDiagnosticsEnabled { get; set; }

    /// <summary>Intervalo entre os diagnósticos automáticos de cada dispositivo (1 a 30 dias).</summary>
    public int ScheduledDiagnosticsIntervalDays { get; set; } = 7;

    /// <summary>Só dispara de segunda a sexta, das 8h às 18h (horário do servidor).</summary>
    public bool ScheduledDiagnosticsBusinessHoursOnly { get; set; } = true;
    public bool SmtpCheckCertificateRevocation { get; set; } = true;
    public string SmtpDisplayName { get; set; } = string.Empty;
    public string SmtpEmail { get; set; } = string.Empty;
    public string SmtpHost { get; set; } = string.Empty;
    public string SmtpLocalDomain { get; set; } = string.Empty;
    public string SmtpPassword { get; set; } = string.Empty;
    public int SmtpPort { get; set; } = 587;
    public string SmtpUserName { get; set; } = string.Empty;
    public Theme Theme { get; set; } = Theme.Dark;
    public List<string> TrustedCorsOrigins { get; set; } = [];
    public bool UseHsts { get; set; }
    public bool UseHttpLogging { get; set; }
    public UserNameDisplayFormat UserNameDisplayFormat { get; set; } = UserNameDisplayFormat.FirstLast;

    /// <summary>
    /// Deixa os valores dentro dos limites e converte opções antigas. Roda ao ler e ao salvar,
    /// então quem usa a configuração não precisa conferir de novo.
    /// </summary>
    public SettingsModel Normalize()
    {
        if (EnforceAttendedAccess)
        {
            // Opção antiga "Pedir consentimento": hoje é o modo "Sempre exigir o aceite".
            RemoteControlConsent = ConsentModes.Ask;
            EnforceAttendedAccess = false;
        }

        RemoteControlConsent = RemoteControlPolicy.Normalize(RemoteControlConsent);
        RemoteControlConsentSeconds = Math.Clamp(RemoteControlConsentSeconds, 5, 300);
        RemoteControlIdleMinutes = Math.Clamp(RemoteControlIdleMinutes, 0, 480);
        ScheduledDiagnosticsIntervalDays = Math.Clamp(ScheduledDiagnosticsIntervalDays, 1, 30);
        MaxConcurrentUpdates = MaxConcurrentUpdates <= 0 ? 10 : MaxConcurrentUpdates;
        RemoteControlNotifyWebhook = RemoteControlNotifyWebhook?.Trim() ?? string.Empty;
        RemoteControlNotifyEmails = RemoteControlNotifyEmails?.Trim() ?? string.Empty;
        GlpiUrl = GlpiUrl?.Trim().TrimEnd('/') ?? string.Empty;
        GlpiAppToken = GlpiAppToken?.Trim() ?? string.Empty;
        GlpiUserToken = GlpiUserToken?.Trim() ?? string.Empty;
        PasswordMinLength = Math.Clamp(PasswordMinLength, 6, 128);
        PasswordMaxAgeDays = Math.Clamp(PasswordMaxAgeDays, 0, 3650);
        LockoutMaxFailedAttempts = Math.Clamp(LockoutMaxFailedAttempts, 0, 100);
        LockoutMinutes = Math.Clamp(LockoutMinutes, 1, 1440);
        return this;
    }
}

/// <summary>
/// Como o nome do usuário conectado aparece nos cartões e detalhes dos dispositivos.
/// </summary>
public enum UserNameDisplayFormat
{
    /// <summary>"Michael Silva" (padrão no Brasil).</summary>
    FirstLast = 0,
    /// <summary>"Silva, Michael" (comum nos EUA).</summary>
    LastCommaFirst = 1,
    /// <summary>Exatamente como o Windows/Linux informa.</summary>
    Original = 2
}
