namespace Remotely.Shared.Protocol;

// Valores que viajam entre servidor, agente, app desktop e visualizador.
// Os dois lados de cada conversa usam estas constantes: mudar aqui muda nos dois.
// O visualizador (TypeScript) tem a cópia em Server/wwwroot/src/Contracts.ts, conferida por WireContractTests.

/// <summary>Ações de energia que o painel e o visualizador pedem ao agente.</summary>
public static class PowerActionNames
{
    public const string Restart = "restart";
    public const string Shutdown = "shutdown";

    /// <summary>Reinicia em modo de segurança com rede (só Windows).</summary>
    public const string RestartSafeMode = "restart-safe";

    public static bool IsValid(string? action) => action is Restart or Shutdown or RestartSafeMode;
}

/// <summary>Tipos de mensagem do chat avulso (agente ↔ servidor ↔ app do usuário).</summary>
public static class ChatKinds
{
    public const string Message = "message";

    /// <summary>"Digitando...": não aparece na conversa.</summary>
    public const string Typing = "typing";

    /// <summary>Confirmação de leitura: o id da mensagem lida vai no texto.</summary>
    public const string Read = "read";

    /// <summary>Qualquer valor desconhecido vira mensagem comum.</summary>
    public static string Normalize(string? kind) => kind is Typing or Read ? kind : Message;
}

/// <summary>Recursos que o agente anuncia ao conectar (agentes antigos não mandam nenhum).</summary>
public static class AgentCapabilities
{
    /// <summary>Chat com anexos, "digitando" e leitura.</summary>
    public const string Chat2 = "chat2";

    /// <summary>Abas Processos e Serviços.</summary>
    public const string SystemTools = "tools1";

    /// <summary>Aba Arquivos.</summary>
    public const string Files = "files1";

    /// <summary>Distribuição de software (pacotes).</summary>
    public const string Deploy = "deploy1";

    /// <summary>Aba Registro (Windows).</summary>
    public const string Registry = "registry1";

    /// <summary>Aba Contas (usuários locais, sessões e perfis).</summary>
    public const string Accounts = "accounts1";

    /// <summary>Localização, bloqueio e modo perdido.</summary>
    public const string Mdm = "mdm1";

    /// <summary>Relatório de conformidade e chaves do BitLocker.</summary>
    public const string Compliance = "compliance1";

    /// <summary>Termo de uso na tela de entrada, com aceite registrado.</summary>
    public const string Terms = "terms1";

    /// <summary>Apagar dados à distância (pastas ou restaurar de fábrica).</summary>
    public const string Wipe = "wipe1";

    public static readonly string[] All = [Chat2, SystemTools, Files, Deploy, Registry, Accounts, Mdm, Compliance, Terms, Wipe];
}

/// <summary>Pacotes de atualização do agente: o id que o agente pede e o arquivo que o servidor entrega.</summary>
public static class AgentPackages
{
    public const string WindowsX64 = "win-x64";
    public const string WindowsX86 = "win-x86";
    public const string Linux = "linux";
    public const string MacOsX64 = "macos-x64";
    public const string MacOsArm64 = "macos-arm64";

    /// <summary>Arquivo em wwwroot/Content para cada pacote, ou null se o id não existe.</summary>
    public static string? FileName(string? packageId) => packageId?.ToLowerInvariant() switch
    {
        WindowsX64 => "Remotely-Win-x64.zip",
        WindowsX86 => "Remotely-Win-x86.zip",
        Linux => "Remotely-Linux.zip",
        MacOsX64 => "Remotely-MacOS-x64.zip",
        MacOsArm64 => "Remotely-MacOS-arm64.zip",
        _ => null
    };
}

/// <summary>Modo de aceite do usuário antes do acesso (configuração do servidor e dos grupos).</summary>
public static class ConsentModes
{
    /// <summary>Pergunta e aceita sozinho depois de alguns segundos.</summary>
    public const string AutoAccept = "AutoAccept";

    /// <summary>Só entra se o usuário aceitar.</summary>
    public const string Ask = "Ask";

    /// <summary>Não pergunta.</summary>
    public const string Never = "Never";
}

/// <summary>Tela preta (privacidade) durante o acesso.</summary>
public static class PrivacyScreenModes
{
    /// <summary>O técnico pode ligar.</summary>
    public const string Allow = "Allow";

    /// <summary>Liga sozinha ao conectar.</summary>
    public const string Auto = "Auto";

    /// <summary>Proibida.</summary>
    public const string Deny = "Deny";
}

/// <summary>O que fazer com a anotação da sessão no GLPI.</summary>
public static class GlpiModes
{
    public const string None = "none";
    public const string Followup = "followup";
    public const string Ticket = "ticket";
}

/// <summary>Limites de texto que o servidor guarda e as telas respeitam.</summary>
public static class TextLimits
{
    /// <summary>Anotação da sessão de acesso.</summary>
    public const int SessionNote = 4000;

    /// <summary>Nome da organização.</summary>
    public const int OrganizationName = 25;

    /// <summary>Etiquetas do dispositivo (todas juntas).</summary>
    public const int DeviceTags = 200;
}

/// <summary>
/// Variáveis de ambiente com que o agente passa a sessão ao app desktop, fora da linha de comando
/// (que outros programas do computador conseguem ler). O app as apaga ao ler.
/// </summary>
public static class LaunchEnvironment
{
    public const string SessionId = "REMOTELY_SESSION_ID";
    public const string AccessKey = "REMOTELY_ACCESS_KEY";
}

/// <summary>Estado de um serviço, igual no Windows e no Linux.</summary>
public static class ServiceStates
{
    public const string Running = "Running";
    public const string Stopped = "Stopped";
    public const string Starting = "Starting";
    public const string Stopping = "Stopping";
    public const string Paused = "Paused";

    /// <summary>Linux: a unidade falhou.</summary>
    public const string Failed = "Failed";
}

/// <summary>Como o serviço inicia.</summary>
public static class ServiceStartupTypes
{
    public const string Automatic = "Automatic";

    /// <summary>Windows: automático com atraso.</summary>
    public const string AutomaticDelayed = "AutomaticDelayed";
    public const string Manual = "Manual";
    public const string Disabled = "Disabled";

    /// <summary>Linux: unidade sem instalação própria (só sobe como dependência).</summary>
    public const string Static = "Static";
    public const string Other = "Other";
}

/// <summary>Ações das abas Processos e Serviços.</summary>
public static class ServiceActions
{
    public const string Start = "start";
    public const string Stop = "stop";
    public const string Restart = "restart";

    public static bool IsKnown(string action) => action is Start or Stop or Restart;
}

/// <summary>Nome do serviço do agente em cada sistema (não pode ser parado pelas abas).</summary>
public static class AgentServiceNames
{
    public const string Windows = "Remotely_Service";
    public const string Linux = "remotely-agent.service";

    public static bool IsAgent(string name) =>
        string.Equals(name, Windows, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, Linux, StringComparison.Ordinal) ||
        string.Equals(name, "remotely-agent", StringComparison.Ordinal);
}

/// <summary>Limites da aba Arquivos.</summary>
public static class FileManagerLimits
{
    /// <summary>Itens por pasta enviados ao painel (pastas enormes vêm cortadas, com aviso).</summary>
    public const int MaxEntries = 3000;

    /// <summary>Maior arquivo (ou pasta compactada) que dá para baixar: o mesmo limite do envio.</summary>
    public const long MaxDownloadBytes = Remotely.Shared.AppConstants.MaxUploadFileSize;

    /// <summary>Nome de arquivo ou pasta aceitável para criar ou renomear (sem caminho).</summary>
    public static bool IsValidName(string? name, out string error)
    {
        error = string.Empty;
        var value = name?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            error = "Informe um nome.";
            return false;
        }
        if (value.Length > 255)
        {
            error = "Nome longo demais.";
            return false;
        }
        if (value is "." or "..")
        {
            error = "Nome inválido.";
            return false;
        }
        // Barras e caracteres que o Windows não aceita, valendo também no Linux para o nome
        // funcionar nos dois.
        if (value.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|', '\0']) >= 0)
        {
            error = "O nome não pode ter / \\ : * ? \" < > |";
            return false;
        }
        return true;
    }
}
