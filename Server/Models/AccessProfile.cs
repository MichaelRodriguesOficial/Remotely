namespace Remotely.Server.Models;

/// <summary>
/// Perfil de acesso de uma organização. Define o que os usuários do perfil podem fazer
/// e, opcionalmente, quais grupos de dispositivos eles enxergam.
/// Administradores da organização não são afetados por perfis.
/// </summary>
public class AccessProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>Perfil pronto (Técnico ou Somente leitura): permissões fixas, não pode ser excluído.</summary>
    public string? BuiltIn { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsBuiltIn => !string.IsNullOrEmpty(BuiltIn);

    /// <summary>Controle remoto, somente visualizar e chat.</summary>
    public bool AllowRemoteControl { get; set; } = true;

    /// <summary>Terminal, executar, criar e agendar scripts.</summary>
    public bool AllowScripts { get; set; } = true;

    /// <summary>Editar dispositivos, enviar arquivos, ligar (WoL), desinstalar e remover agentes.</summary>
    public bool AllowDeviceManagement { get; set; } = true;

    /// <summary>
    /// Executar os reparos da aba Diagnóstico (reiniciar, verificar disco, limpar, redefinir rede etc.).
    /// Desligado por padrão: perfis criados antes desta opção não ganham a permissão sozinhos.
    /// </summary>
    public bool AllowRepairs { get; set; }

    // Detalhes do acesso remoto (valem quando AllowRemoteControl está ligado). Ligados por padrão:
    // perfis criados antes destas opções continuam com o mesmo acesso de antes.

    /// <summary>Controlar mouse e teclado. Desligado = só visualizar.</summary>
    public bool AllowRemoteInput { get; set; } = true;

    /// <summary>Enviar e baixar arquivos durante a sessão.</summary>
    public bool AllowRemoteFiles { get; set; } = true;

    /// <summary>Área de transferência e "digitar" texto.</summary>
    public bool AllowRemoteClipboard { get; set; } = true;

    /// <summary>Ctrl+Alt+Del, bloquear teclado e mouse e trocar a sessão do Windows.</summary>
    public bool AllowRemoteSystemActions { get; set; } = true;

    /// <summary>
    /// Quando ligado, os usuários do perfil passam a enxergar só os grupos em <see cref="DeviceGroupIds"/>.
    /// </summary>
    public bool RestrictToGroups { get; set; }

    public List<string> DeviceGroupIds { get; set; } = new();

    /// <summary>
    /// Os usuários do perfil veem os computadores que ainda não estão em nenhum grupo, para colocá-los no
    /// grupo certo. Ligado por padrão (perfis antigos passam a enxergar os computadores sem grupo).
    /// </summary>
    public bool ShowUngroupedDevices { get; set; } = true;

    public List<string> UserIds { get; set; } = new();

    public AccessProfile Clone()
    {
        var clone = (AccessProfile)MemberwiseClone();
        clone.DeviceGroupIds = new List<string>(DeviceGroupIds);
        clone.UserIds = new List<string>(UserIds);
        return clone;
    }
}

/// <summary>
/// Perfis prontos de toda organização. SuperAdmin e Administrador não são perfis de acesso (são as
/// marcas de administrador do servidor e da organização); Técnico e Somente leitura são perfis com
/// permissões fixas. Quem não é administrador e não está em nenhum perfil conta como Técnico.
/// </summary>
public static class BuiltInProfiles
{
    public const string Technician = "technician";
    public const string ReadOnly = "readonly";

    public const string TechnicianId = "builtin-technician";
    public const string ReadOnlyId = "builtin-readonly";

    /// <summary>Valores do campo "Perfil" do cadastro de usuário para os papéis de administrador.</summary>
    public const string SuperAdminRole = "superadmin";
    public const string AdminRole = "admin";

    public static bool IsBuiltInId(string? id) => id is TechnicianId or ReadOnlyId;

    public static AccessProfile Create(string builtIn) => builtIn switch
    {
        ReadOnly => new AccessProfile
        {
            Id = ReadOnlyId,
            BuiltIn = ReadOnly,
            Name = "Somente leitura",
            Description = "Vê os computadores dos seus grupos, inventário, diagnósticos, monitoramento e histórico. Não conecta, não roda scripts e não muda nada.",
            AllowRemoteControl = false,
            AllowScripts = false,
            AllowDeviceManagement = false,
            AllowRepairs = false,
            AllowRemoteInput = false,
            AllowRemoteFiles = false,
            AllowRemoteClipboard = false,
            AllowRemoteSystemActions = false,
            RestrictToGroups = false,
            ShowUngroupedDevices = false
        },
        _ => new AccessProfile
        {
            Id = TechnicianId,
            BuiltIn = Technician,
            Name = "Técnico",
            Description = "Atende os computadores dos seus grupos: controle remoto, chat, terminal e scripts, diagnóstico e reparos, arquivos, processos e serviços. Não administra a organização.",
            AllowRemoteControl = true,
            AllowScripts = true,
            AllowDeviceManagement = true,
            AllowRepairs = true,
            AllowRemoteInput = true,
            AllowRemoteFiles = true,
            AllowRemoteClipboard = true,
            AllowRemoteSystemActions = true,
            RestrictToGroups = false,
            ShowUngroupedDevices = true
        }
    };

    /// <summary>Os dois perfis prontos, com os membros guardados (as permissões são sempre as de fábrica).</summary>
    public static AccessProfile Normalize(AccessProfile stored)
    {
        var canonical = Create(stored.BuiltIn ?? Technician);
        canonical.UserIds = new List<string>(stored.UserIds);
        return canonical;
    }
}

/// <summary>
/// Permissões efetivas de um usuário depois de aplicar o perfil.
/// </summary>
public record UserPermissions(
    bool RemoteControl,
    bool Scripts,
    bool ManageDevices,
    bool Repairs,
    string? ProfileName)
{
    public static UserPermissions Full { get; } = new(true, true, true, true, null);
}

public enum AccessPermission
{
    RemoteControl,
    Scripts,
    ManageDevices,
    Repairs
}
