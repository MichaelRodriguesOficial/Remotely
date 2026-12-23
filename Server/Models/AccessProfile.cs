namespace Monitaris.Server.Models;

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

    /// <summary>Perfil pronto (Suporte N1/N2/N3 ou Somente leitura): permissões fixas, não pode ser excluído.</summary>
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
/// marcas de administrador do servidor e da organização); Suporte N1, N2, N3 e Somente leitura são
/// perfis com permissões fixas. Quem não é administrador e não está em nenhum perfil conta como
/// Suporte N3 (o antigo "Técnico", com o mesmo acesso de antes).
/// </summary>
public static class BuiltInProfiles
{
    public const string SupportN1 = "support-n1";
    public const string SupportN2 = "support-n2";
    /// <summary>Suporte N3 (a chave e o ID são os do antigo perfil Técnico: os membros continuam).</summary>
    public const string Technician = "technician";
    public const string ReadOnly = "readonly";

    public const string SupportN1Id = "builtin-support-n1";
    public const string SupportN2Id = "builtin-support-n2";
    public const string TechnicianId = "builtin-technician";
    public const string ReadOnlyId = "builtin-readonly";

    /// <summary>Valores do campo "Perfil" do cadastro de usuário para os papéis de administrador.</summary>
    public const string SuperAdminRole = "superadmin";
    public const string AdminRole = "admin";

    /// <summary>Os perfis prontos, na ordem em que aparecem.</summary>
    public static readonly (string Key, string Id)[] All =
    [
        (SupportN1, SupportN1Id),
        (SupportN2, SupportN2Id),
        (Technician, TechnicianId),
        (ReadOnly, ReadOnlyId)
    ];

    public static bool IsBuiltInId(string? id) => All.Any(x => x.Id == id);

    public static bool IsSupport(string? id) => id is SupportN1Id or SupportN2Id or TechnicianId;

    public static int Order(string? builtIn) => Array.FindIndex(All, x => x.Key == builtIn) is var i and >= 0 ? i : All.Length;

    public static AccessProfile Create(string builtIn) => builtIn switch
    {
        SupportN1 => new AccessProfile
        {
            Id = SupportN1Id,
            BuiltIn = SupportN1,
            Name = "Suporte N1",
            Description = "Primeiro atendimento: controle remoto e chat nos computadores dos seus grupos, com área de transferência e arquivos na sessão. Não roda scripts, diagnósticos nem reparos e não mexe no computador.",
            AllowRemoteControl = true,
            AllowScripts = false,
            AllowDeviceManagement = false,
            AllowRepairs = false,
            AllowRemoteInput = true,
            AllowRemoteFiles = true,
            AllowRemoteClipboard = true,
            AllowRemoteSystemActions = false,
            RestrictToGroups = false,
            // Vê os recém-instalados (sem grupo) para atender, mesmo sem poder mover de grupo.
            ShowUngroupedDevices = true
        },
        SupportN2 => new AccessProfile
        {
            Id = SupportN2Id,
            BuiltIn = SupportN2,
            Name = "Suporte N2",
            Description = "N1 mais diagnóstico e reparos, processos, serviços, eventos, arquivos, registro e contas, reiniciar, mover de grupo e instalar agentes. Não roda scripts nem terminal.",
            AllowRemoteControl = true,
            AllowScripts = false,
            AllowDeviceManagement = true,
            AllowRepairs = true,
            AllowRemoteInput = true,
            AllowRemoteFiles = true,
            AllowRemoteClipboard = true,
            AllowRemoteSystemActions = true,
            RestrictToGroups = false,
            ShowUngroupedDevices = true
        },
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
            Name = "Suporte N3",
            Description = "N2 mais terminal, scripts e implantações (Deploy). Tudo o que se faz num computador, sem administrar a organização.",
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

    /// <summary>Os perfis prontos, com os membros guardados (as permissões são sempre as de fábrica).</summary>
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
