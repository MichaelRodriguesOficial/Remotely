using System.Runtime.Serialization;

namespace Monitaris.Shared.Models;

[DataContract]
public class RemoteControlViewerOptions
{
    [DataMember]
    public bool ShouldRecordSession { get; init; }

    // Permissões do técnico nesta sessão (perfil de acesso). O servidor também as confere.
    [DataMember]
    public bool AllowInput { get; init; } = true;

    /// <summary>Aberta em "Somente visualizar" e o perfil permite controlar: mostra "Assumir controle".</summary>
    // Sem [DataMember] o campo não ia para o visualizador e o botão "Assumir controle" nunca aparecia.
    [DataMember]
    public bool CanTakeControl { get; init; }

    /// <summary>Mensagem de boas-vindas (Personalização) que o visualizador manda no chat ao começar. Null = nenhuma.</summary>
    [DataMember]
    public string? WelcomeMessage { get; init; }

    [DataMember]
    public bool AllowFiles { get; init; } = true;

    [DataMember]
    public bool AllowClipboard { get; init; } = true;

    [DataMember]
    public bool AllowSystemActions { get; init; } = true;

    /// <summary>Sessão assistida num computador com o agente: mostra "Permissão de administrador".</summary>
    [DataMember]
    public bool CanElevate { get; init; }

    /// <summary>Minutos sem mouse ou teclado até a sessão ser encerrada (0 = nunca).</summary>
    [DataMember]
    public int IdleTimeoutMinutes { get; init; }

    /// <summary>Computador da sessão aberta pelo painel (para o painel lateral do visualizador).</summary>
    [DataMember]
    public string? DeviceId { get; init; }

    [DataMember]
    public string? DeviceName { get; init; }

    /// <summary>Nome de quem está logado no computador agora ("Michael Silva"), quando se sabe.</summary>
    [DataMember]
    public string? RemoteUserName { get; init; }

    /// <summary>Login de quem está logado no computador ("ums112"), quando se sabe.</summary>
    [DataMember]
    public string? RemoteUserLogin { get; init; }

    /// <summary>Windows, Linux... (o modo de segurança só aparece no Windows).</summary>
    [DataMember]
    public string? DevicePlatform { get; init; }

    /// <summary>Tela preta: um de <see cref="Protocol.PrivacyScreenModes"/>.</summary>
    [DataMember]
    public string PrivacyScreen { get; init; } = Protocol.PrivacyScreenModes.Allow;

    /// <summary>GLPI configurado: ao encerrar, a anotação pode virar chamado ou acompanhamento.</summary>
    [DataMember]
    public bool GlpiEnabled { get; init; }

    /// <summary>Sessão registrada no histórico: ao encerrar, o técnico pode anotar o que fez.</summary>
    [DataMember]
    public bool AllowNote { get; init; }

    /// <summary>Pelo inventário, o computador está só no Wi-Fi (sem cabo): o modo de segurança pode ficar sem rede.</summary>
    [DataMember]
    public bool DeviceOnWifi { get; init; }
}
