using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Remotely.Server.Components.ModalContents;
using Remotely.Server.Enums;
using Remotely.Server.Models;
using Remotely.Server.Services;
using Remotely.Shared.Entities;
using Remotely.Shared.Models;
using Remotely.Shared.ViewModels;
using System.Text;
using System.Text.Encodings.Web;
using AuditAreas = Remotely.Shared.Models.AuditAreas;

namespace Remotely.Server.Components.Pages;

public partial class ManageOrganization : AuthComponentBase
{
    private readonly List<DeviceGroup> _deviceGroups = new();
    private readonly List<InviteLink> _invites = new();
    private readonly List<RemotelyUser> _orgUsers = new();
    private bool _inviteAsAdmin;
    private string _inviteEmail = string.Empty;
    private bool _isLoading = true;
    private Organization? _organization;
    private string _selectedDeviceGroupId = string.Empty;
    private readonly List<AccessProfile> _profiles = new();
    private AccessProfile? _editingProfile;
    private bool _isNewProfile;
    private static readonly (string Key, string Label, string Icon)[] OrgTabs =
    [
        ("overview", "Visão geral", "fa-solid fa-gauge"),
        ("users", "Usuários", "fa-solid fa-users"),
        ("invites", "Convites", "fa-solid fa-envelope-open-text"),
        ("profiles", "Perfis de acesso", "fa-solid fa-id-badge"),
        ("groups", "Grupos de dispositivos", "fa-solid fa-layer-group"),
        ("activity", "Atividade", "fa-solid fa-clock-rotate-left")
    ];

    // Aba Usuários: busca, filtro e o painel lateral de cadastro.
    private string _userSearch = string.Empty;
    private string _userFilter = "all";
    private UserEditor? _editor;

    private sealed class UserEditor
    {
        public RemotelyUser? Target { get; init; }
        public bool IsNew => Target is null;
        public string Email { get; set; } = string.Empty;
        public bool IsAdmin { get; set; }
        public string ProfileId { get; set; } = string.Empty;
        public HashSet<string> GroupIds { get; init; } = new();
        public UserProfileModel Profile { get; set; } = new();
        public bool SendEmail { get; set; } = true;
        public string? Error { get; set; }
        public bool Saving { get; set; }
    }

    private IEnumerable<RemotelyUser> FilteredUsers
    {
        get
        {
            IEnumerable<RemotelyUser> users = _orgUsers;
            users = _userFilter switch
            {
                "admins" => users.Where(x => x.IsAdministrator),
                "profile" => users.Where(x => !x.IsAdministrator && GetUserProfileId(x) is not null),
                "noprofile" => users.Where(x => !x.IsAdministrator && GetUserProfileId(x) is null),
                "nologin" => users.Where(x => x.LastLoginAt is null),
                _ => users
            };
            var term = Fold(_userSearch);
            if (term.Length > 0)
            {
                users = users.Where(x => Fold(string.Join(' ', x.FullName, x.Email, x.UserName, x.JobTitle, x.Department,
                    x.EmployeeId, x.PhoneNumber, x.MobilePhone, x.City)).Contains(term));
            }
            return users.OrderBy(x => x.FullName, StringComparer.CurrentCultureIgnoreCase);
        }
    }

    private static string Fold(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }
        var normalized = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c);
            }
        }
        return builder.ToString();
    }

    private static string Initials(RemotelyUser user)
    {
        var first = user.FirstName?.Trim();
        var last = user.LastName?.Trim();
        if (!string.IsNullOrEmpty(first))
        {
            return (first[..1] + (string.IsNullOrEmpty(last) ? "" : last[..1])).ToUpperInvariant();
        }
        var name = user.Email ?? user.UserName ?? "?";
        return name[..1].ToUpperInvariant();
    }

    private static bool HasName(RemotelyUser user) =>
        !string.IsNullOrWhiteSpace(user.FirstName) || !string.IsNullOrWhiteSpace(user.LastName);

    private static string When(DateTimeOffset? value)
    {
        if (value is not { } date)
        {
            return "nunca";
        }
        var diff = DateTimeOffset.Now - date;
        if (diff.TotalMinutes < 1) return "agora";
        if (diff.TotalHours < 1) return $"há {(int)diff.TotalMinutes} min";
        if (diff.TotalDays < 1) return $"há {(int)diff.TotalHours} h";
        if (diff.TotalDays < 30) return $"há {(int)diff.TotalDays} dia(s)";
        return date.ToLocalTime().ToString("dd/MM/yyyy");
    }

    private IEnumerable<DeviceGroup> GroupsOf(RemotelyUser user) =>
        _deviceGroups.Where(g => g.Users?.Any(u => u.Id == user.Id) == true);

    private string? ProfileName(RemotelyUser user)
    {
        var id = GetUserProfileId(user);
        return id is null ? null : _profiles.FirstOrDefault(x => x.Id == id)?.Name;
    }

    private void NewUser()
    {
        _editor = new UserEditor();
    }

    private void OpenUser(RemotelyUser user)
    {
        _editor = new UserEditor
        {
            Target = user,
            Email = user.Email ?? user.UserName ?? string.Empty,
            IsAdmin = user.IsAdministrator,
            ProfileId = GetUserProfileId(user) ?? string.Empty,
            GroupIds = GroupsOf(user).Select(x => x.ID).ToHashSet(),
            Profile = UserProfileModel.From(user)
        };
    }

    private void CloseEditor() => _editor = null;

    private void EditorKeyDown(KeyboardEventArgs args)
    {
        if (args.Key == "Escape")
        {
            CloseEditor();
        }
    }

    private void ToggleEditorGroup(string groupId, ChangeEventArgs args)
    {
        if (_editor is null)
        {
            return;
        }
        if (args.Value is true)
        {
            _editor.GroupIds.Add(groupId);
        }
        else
        {
            _editor.GroupIds.Remove(groupId);
        }
    }

    private async Task SaveEditor()
    {
        EnsureUserSet();
        if (_editor is null || !User.IsAdministrator || _editor.Saving)
        {
            return;
        }

        _editor.Error = null;
        _editor.Saving = true;
        try
        {
            if (_editor.IsNew)
            {
                await CreateUserFromEditor(_editor);
            }
            else
            {
                await UpdateUserFromEditor(_editor);
            }
        }
        finally
        {
            if (_editor is not null)
            {
                _editor.Saving = false;
            }
        }
    }

    private async Task CreateUserFromEditor(UserEditor editor)
    {
        var email = editor.Email.Trim().ToLowerInvariant();
        if (!System.Net.Mail.MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
        {
            editor.Error = "Informe um e-mail válido. Ele é o login da pessoa.";
            return;
        }

        if (DataService.DoesUserExist(email))
        {
            editor.Error = "Já existe uma conta com este e-mail. Para trazê-la para esta organização, envie um convite na aba Convites.";
            return;
        }

        var result = await DataService.CreateUser(email, editor.IsAdmin, User!.OrganizationID, editor.Profile);
        if (!result.IsSuccess)
        {
            editor.Error = "Não foi possível criar o usuário. Veja o log do servidor.";
            return;
        }

        var userResult = await DataService.GetUserByName(email);
        if (!userResult.IsSuccess)
        {
            editor.Error = userResult.Reason;
            return;
        }
        var user = userResult.Value;
        await ApplyGroupsAndProfile(user, editor, isNew: true);

        var details = new List<string>();
        if (editor.IsAdmin) details.Add("administrador");
        if (!string.IsNullOrWhiteSpace(editor.Profile.FirstName)) details.Add($"nome: {user.FullName}");
        await Audit(AuditAreas.Users, "Criou o usuário", email, details.Count > 0 ? string.Join("; ", details) : null);

        // Link para a pessoa criar a própria senha (o painel nunca define senha por ela).
        var code = await UserManager.GeneratePasswordResetTokenAsync(user);
        code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));
        var resetUrl = $"{NavManager.BaseUri}Account/ResetPassword?code={code}";

        var emailSent = false;
        if (editor.SendEmail)
        {
            var orgName = HtmlEncoder.Default.Encode(_organization?.OrganizationName ?? "Remotely");
            var greeting = HtmlEncoder.Default.Encode(string.IsNullOrWhiteSpace(editor.Profile.FirstName) ? "Olá!" : $"Olá, {editor.Profile.FirstName.Trim()}!");
            emailSent = await EmailSender.SendEmailAsync(email, $"Sua conta no Remotely ({_organization?.OrganizationName})",
                $@"{greeting}
                <br><br>
                Uma conta foi criada para você na organização <strong>{orgName}</strong> no Remotely.
                <br><br>
                Seu login é <strong>{HtmlEncoder.Default.Encode(email)}</strong>. Para criar sua senha, <a href='{HtmlEncoder.Default.Encode(resetUrl)}'>clique aqui</a>.",
                User!.OrganizationID);
        }

        _editor = null;
        await RefreshData();
        ToastService.ShowToast2("Usuário criado.", ToastType.Success);

        var emailNote = !editor.SendEmail
            ? "Envie este link para a pessoa criar a senha."
            : emailSent
                ? "O link também foi enviado para o e-mail da pessoa."
                : "O e-mail não pôde ser enviado (confira o SMTP em Configuração do servidor). Envie o link manualmente.";
        await ModalService.ShowModal("Usuário criado", builder =>
        {
            builder.AddMarkupContent(0, $@"<div class=""mb-2""><strong>{HtmlEncoder.Default.Encode(user.FullName)}</strong> já pode entrar depois de criar a senha neste link:</div>
                    <input readonly value=""{HtmlEncoder.Default.Encode(resetUrl)}"" class=""form-control mono"" onclick=""this.select()"" />
                    <div class=""mt-3 text-muted"">{HtmlEncoder.Default.Encode(emailNote)} O link precisa ser aberto com a sessão do painel encerrada.</div>");
        });
    }

    private async Task UpdateUserFromEditor(UserEditor editor)
    {
        var target = editor.Target!;
        var changes = new List<string>();

        var profileResult = await DataService.UpdateUserProfile(User!.OrganizationID, target.Id, editor.Profile, includeAdminFields: true);
        if (!profileResult.IsSuccess)
        {
            editor.Error = profileResult.Reason;
            return;
        }
        changes.AddRange(profileResult.Value);

        if (target.Id != User.Id && editor.IsAdmin != target.IsAdministrator)
        {
            await DataService.ChangeUserIsAdmin(User.OrganizationID, target.Id, editor.IsAdmin);
            changes.Add(editor.IsAdmin ? "virou administrador" : "deixou de ser administrador");
        }

        changes.AddRange(await ApplyGroupsAndProfile(target, editor, isNew: false));

        if (changes.Count > 0)
        {
            await Audit(AuditAreas.Users, "Alterou o usuário", target.UserName, string.Join("; ", changes));
        }

        _editor = null;
        await RefreshData();
        ToastService.ShowToast2(changes.Count > 0 ? "Usuário salvo." : "Nada mudou.", changes.Count > 0 ? ToastType.Success : ToastType.Info);
    }

    /// <summary>Acerta grupos e perfil de acesso conforme o painel. Retorna o que mudou.</summary>
    private async Task<List<string>> ApplyGroupsAndProfile(RemotelyUser user, UserEditor editor, bool isNew)
    {
        var changes = new List<string>();
        var current = isNew ? new HashSet<string>() : GroupsOf(user).Select(x => x.ID).ToHashSet();

        // Com perfil que define os grupos, quem manda é o perfil (aplicado logo abaixo).
        var profileOwnsGroups = !editor.IsAdmin && _profiles.Any(x => x.Id == editor.ProfileId && x.RestrictToGroups);
        if (!profileOwnsGroups)
        {
            foreach (var groupId in editor.GroupIds.Except(current))
            {
                if (DataService.AddUserToDeviceGroup(User!.OrganizationID, groupId, user.UserName!, out _))
                {
                    changes.Add($"entrou no grupo {GetGroupName(groupId)}");
                }
            }
            foreach (var groupId in current.Except(editor.GroupIds))
            {
                if (await DataService.RemoveUserFromDeviceGroup(User!.OrganizationID, groupId, user.Id))
                {
                    changes.Add($"saiu do grupo {GetGroupName(groupId)}");
                }
            }
        }

        var wantedProfile = editor.IsAdmin || string.IsNullOrWhiteSpace(editor.ProfileId) ? null : editor.ProfileId;
        var currentProfile = isNew ? null : GetUserProfileId(user);
        if (wantedProfile != currentProfile)
        {
            var assign = await AccessProfiles.AssignUser(User!.OrganizationID, user.Id, wantedProfile);
            if (assign.IsSuccess)
            {
                changes.Add(wantedProfile is null
                    ? "sem perfil de acesso"
                    : $"perfil {_profiles.FirstOrDefault(x => x.Id == wantedProfile)?.Name}");
            }
            else
            {
                ToastService.ShowToast2(assign.Reason, ToastType.Warning);
            }
        }
        return changes;
    }

    private string _tab = "overview";

    [SupplyParameterFromQuery(Name = "aba")]
    public string? TabFromQuery { get; set; }

    private int? TabCount(string key) => key switch
    {
        "groups" => _deviceGroups.Count,
        "users" => _orgUsers.Count,
        "profiles" => _profiles.Count,
        "invites" => _invites.Count > 0 ? _invites.Count : null,
        _ => null
    };

    private string _serverConsentMode = ConsentModes.AutoAccept;
    private int _serverAutoAcceptSeconds = 30;

    [Inject]
    private IDataService DataService { get; set; } = null!;

    [Inject]
    private Remotely.Server.Services.Audit.IAuditLog AuditLog { get; set; } = null!;

    [Inject]
    private IEmailSenderEx EmailSender { get; set; } = null!;

    [Inject]
    private IJsInterop JsInterop { get; set; } = null!;

    [Inject]
    private IModalService ModalService { get; set; } = null!;

    [Inject]
    private NavigationManager NavManager { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;
    [Inject]
    private UserManager<RemotelyUser> UserManager { get; set; } = null!;


    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();

        var settings = await DataService.GetSettings();
        _serverConsentMode = RemoteControlPolicy.ServerMode(settings);
        _serverAutoAcceptSeconds = settings.RemoteControlConsentSeconds;

        await RefreshData();
        if (OrgTabs.Any(x => x.Key == TabFromQuery))
        {
            _tab = TabFromQuery!;
        }

        _isLoading = false;
    }

    private async Task DeleteInvite(InviteLink invite)
    {
        EnsureUserSet();

        if (!User.IsAdministrator)
        {
            return;
        }

        var result = await JsInterop.Confirm(new ConfirmOptions("Excluir convite", "O link do convite deixa de funcionar.", "Excluir", Danger: true, Icon: "fa-solid fa-trash-can"));
        if (!result)
        {
            return;
        }

        await DataService.DeleteInvite(User.OrganizationID, invite.ID);
        await Audit(AuditAreas.Invites, "Excluiu o convite", invite.InvitedUser);
        _invites.RemoveAll(x => x.ID == invite.ID);
        ToastService.ShowToast("Convite excluído.");
    }

    // ===== Grupos de dispositivos: painel lateral com Salvar (nada grava sozinho) =====

    private Dictionary<string, int> _groupDeviceCounts = new();
    private GroupEditor? _groupEditor;

    private sealed class GroupEditor
    {
        public DeviceGroup? Target { get; init; }
        public bool IsNew => Target is null;
        public string Name { get; set; } = string.Empty;
        public string Consent { get; set; } = string.Empty;
        public int? Seconds { get; set; }
        public string Privacy { get; set; } = PrivacyScreenModes.Allow;
        public bool Record { get; set; }
        public bool Notify { get; set; }
        public HashSet<string> Members { get; init; } = new();
        public string? Error { get; set; }
        public bool Saving { get; set; }
    }

    private int DevicesIn(string? groupId) => _groupDeviceCounts.TryGetValue(groupId ?? "", out var count) ? count : 0;

    /// <summary>O grupo aceita sozinho (o modo dele ou, sem modo próprio, o do servidor).</summary>
    private bool IsAutoAccept(string? consent) =>
        (string.IsNullOrWhiteSpace(consent) ? _serverConsentMode : consent) == ConsentModes.AutoAccept;

    /// <summary>Perfil que define os grupos do usuário (opção "grupos do perfil"), se houver.</summary>
    private AccessProfile? GroupsManagedBy(RemotelyUser user) =>
        user.IsAdministrator ? null : _profiles.FirstOrDefault(x => x.RestrictToGroups && x.UserIds.Contains(user.Id));

    private void NewGroup()
    {
        _groupEditor = new GroupEditor();
    }

    private void OpenGroup(DeviceGroup group)
    {
        _groupEditor = new GroupEditor
        {
            Target = group,
            Name = group.Name,
            Consent = group.RemoteControlConsent ?? string.Empty,
            Seconds = group.RemoteControlConsentSeconds,
            Privacy = RemoteControlPolicy.NormalizePrivacy(group.PrivacyScreen),
            Record = group.RecordSessions,
            Notify = group.NotifyRemoteSessions,
            Members = group.Users?.Where(x => !x.IsAdministrator).Select(x => x.Id).ToHashSet() ?? new()
        };
    }

    private void CloseGroupEditor() => _groupEditor = null;

    private void GroupEditorKeyDown(KeyboardEventArgs args)
    {
        if (args.Key == "Escape")
        {
            CloseGroupEditor();
        }
    }

    private void ToggleGroupMember(string userId, ChangeEventArgs args)
    {
        if (_groupEditor is null)
        {
            return;
        }
        if (args.Value is true)
        {
            _groupEditor.Members.Add(userId);
        }
        else
        {
            _groupEditor.Members.Remove(userId);
        }
    }

    private async Task SaveGroupEditor()
    {
        EnsureUserSet();
        var editor = _groupEditor;
        if (editor is null || !User.IsAdministrator || editor.Saving)
        {
            return;
        }

        editor.Error = null;
        var name = editor.Name.Trim();
        if (name.Length == 0)
        {
            editor.Error = "Informe o nome do grupo.";
            return;
        }

        editor.Saving = true;
        try
        {
            var group = editor.Target;
            var changes = new List<string>();
            if (group is null)
            {
                var created = new DeviceGroup { Name = name };
                var add = await DataService.AddDeviceGroup(User.OrganizationID, created);
                if (!add.IsSuccess)
                {
                    editor.Error = add.Reason;
                    return;
                }
                group = add.Value;
            }
            else if (group.Name != name)
            {
                changes.Add($"nome: {group.Name} → {name}");
            }

            var update = await DataService.UpdateDeviceGroup(User.OrganizationID, new DeviceGroup
            {
                ID = group.ID,
                Name = name,
                RemoteControlConsent = editor.Consent,
                RemoteControlConsentSeconds = IsAutoAccept(editor.Consent) ? editor.Seconds : group.RemoteControlConsentSeconds,
                PrivacyScreen = editor.Privacy,
                RecordSessions = editor.Record,
                NotifyRemoteSessions = editor.Notify
            });
            if (!update.IsSuccess)
            {
                editor.Error = update.Reason;
                return;
            }

            if (!editor.IsNew)
            {
                if ((group.RemoteControlConsent ?? "") != (string.IsNullOrWhiteSpace(editor.Consent) ? "" : editor.Consent) ||
                    group.RemoteControlConsentSeconds != editor.Seconds)
                {
                    changes.Add($"aceite: {RemoteControlPolicy.Describe(string.IsNullOrWhiteSpace(editor.Consent) ? null : editor.Consent).ToLowerInvariant()}");
                }
                if (RemoteControlPolicy.NormalizePrivacy(group.PrivacyScreen) != editor.Privacy)
                {
                    changes.Add($"tela preta: {RemoteControlPolicy.PrivacyOptions.First(x => x.Value == editor.Privacy).Label.ToLowerInvariant()}");
                }
                if (group.RecordSessions != editor.Record)
                {
                    changes.Add(editor.Record ? "passou a gravar as sessões" : "parou de gravar as sessões");
                }
                if (group.NotifyRemoteSessions != editor.Notify)
                {
                    changes.Add(editor.Notify ? "passou a avisar as sessões" : "parou de avisar as sessões");
                }
            }

            // Membros (quem não é administrador e não tem os grupos definidos pelo perfil).
            var current = group.Users?.Where(x => !x.IsAdministrator).Select(x => x.Id).ToHashSet() ?? new HashSet<string>();
            foreach (var userId in editor.Members.Except(current))
            {
                var member = _orgUsers.FirstOrDefault(x => x.Id == userId);
                if (member is not null && GroupsManagedBy(member) is null &&
                    DataService.AddUserToDeviceGroup(User.OrganizationID, group.ID, member.UserName!, out _))
                {
                    changes.Add($"entrou {member.FullName}");
                }
            }
            foreach (var userId in current.Except(editor.Members))
            {
                var member = _orgUsers.FirstOrDefault(x => x.Id == userId);
                if (member is not null && GroupsManagedBy(member) is null &&
                    await DataService.RemoveUserFromDeviceGroup(User.OrganizationID, group.ID, userId))
                {
                    changes.Add($"saiu {member.FullName}");
                }
            }

            if (editor.IsNew)
            {
                await Audit(AuditAreas.Groups, "Criou o grupo", name, changes.Count > 0 ? string.Join("; ", changes) : null);
            }
            else if (changes.Count > 0)
            {
                await Audit(AuditAreas.Groups, "Alterou o grupo", name, string.Join("; ", changes));
            }

            _groupEditor = null;
            await RefreshData();
            ToastService.ShowToast2(editor.IsNew ? "Grupo criado." : changes.Count > 0 ? "Grupo salvo." : "Nada mudou.",
                editor.IsNew || changes.Count > 0 ? ToastType.Success : ToastType.Info);
        }
        finally
        {
            editor.Saving = false;
        }
    }

    // ===== Dados da organização: formulário com Salvar =====

    private string _orgNameDraft = string.Empty;
    private bool _orgDefaultDraft;

    private bool OrgDirty => _organization is not null &&
        (_orgNameDraft.Trim() != _organization.OrganizationName || _orgDefaultDraft != _organization.IsDefaultOrganization);

    private void ResetOrgDraft()
    {
        _orgNameDraft = _organization?.OrganizationName ?? string.Empty;
        _orgDefaultDraft = _organization?.IsDefaultOrganization ?? false;
    }

    private async Task SaveOrganization()
    {
        EnsureUserSet();
        if (_organization is null || !User.IsAdministrator || !OrgDirty)
        {
            return;
        }

        var name = _orgNameDraft.Trim();
        if (name.Length == 0 || name.Length > 25)
        {
            ToastService.ShowToast2("O nome da organização precisa ter de 1 a 25 caracteres.", ToastType.Warning);
            return;
        }

        if (name != _organization.OrganizationName)
        {
            var oldName = _organization.OrganizationName;
            await DataService.UpdateOrganizationName(_organization.ID, name);
            _organization.OrganizationName = name;
            await Audit(AuditAreas.Organization, "Mudou o nome da organização", name, $"antes: {oldName}");
        }

        if (User.IsServerAdmin && _orgDefaultDraft != _organization.IsDefaultOrganization)
        {
            await DataService.SetIsDefaultOrganization(_organization.ID, _orgDefaultDraft);
            _organization.IsDefaultOrganization = _orgDefaultDraft;
            await Audit(AuditAreas.Organization, _orgDefaultDraft ? "Definiu como organização padrão do servidor" : "Deixou de ser a organização padrão", name);
        }

        ResetOrgDraft();
        ToastService.ShowToast2("Dados da organização salvos.", ToastType.Success);
    }

    private async Task DeleteDeviceGroup(string deviceGroupId)
    {
        _selectedDeviceGroupId = deviceGroupId;
        await DeleteSelectedDeviceGroup();
    }

    private async Task DeleteSelectedDeviceGroup()
    {
        EnsureUserSet();

        if (!User.IsAdministrator)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_selectedDeviceGroupId))
        {
            return;
        }

        var result = await JsInterop.Confirm(new ConfirmOptions("Excluir grupo", "Os dispositivos do grupo ficam sem grupo e os perfis de acesso deixam de considerá-lo.", "Excluir", Danger: true, Icon: "fa-solid fa-trash-can"));
        if (!result)
        {
            return;
        }

        var deletedName = _deviceGroups.FirstOrDefault(x => x.ID == _selectedDeviceGroupId)?.Name;
        await DataService.DeleteDeviceGroup(User.OrganizationID, _selectedDeviceGroupId);
        await Audit(AuditAreas.Groups, "Excluiu o grupo", deletedName);
        _deviceGroups.RemoveAll(x => x.ID == _selectedDeviceGroupId);
        _selectedDeviceGroupId = string.Empty;
    }

    private async Task DeleteUser(RemotelyUser user)
    {
        EnsureUserSet();

        if (!User.IsAdministrator)
        {
            return;
        }

        if (User.Id == user.Id)
        {
            ToastService.ShowToast("Você não pode excluir a si mesmo.", classString: "bg-warning");
            return;
        }

        var result = await JsInterop.Confirm(new ConfirmOptions("Excluir usuário", "O usuário perde o acesso ao painel imediatamente. Esta ação não pode ser desfeita.", "Excluir", Danger: true, Icon: "fa-solid fa-user-xmark"));
        if (!result)
        {
            return;
        }

        await DataService.DeleteUser(User.OrganizationID, user.Id);
        await Audit(AuditAreas.Users, "Excluiu o usuário", user.UserName);
        _orgUsers.RemoveAll(x => x.Id == user.Id);
        ToastService.ShowToast("Usuário excluído.");
    }

    private async Task EditDeviceGroups(RemotelyUser user)
    {
        void editDeviceGroupsModal(RenderTreeBuilder builder)
        {
            var deviceGroups = DataService.GetDeviceGroupsForOrganization(user.OrganizationID);

            builder.OpenComponent<EditDeviceGroup>(0);
            builder.AddAttribute(1, EditDeviceGroup.EditUserPropName, user);
            builder.AddAttribute(2, EditDeviceGroup.DeviceGroupsPropName, deviceGroups);
            builder.CloseComponent();
        }
        await ModalService.ShowModal("Grupos de dispositivos", editDeviceGroupsModal);
    }

    private async Task EvaluateInviteInputKeypress(KeyboardEventArgs args)
    {
        if (args.Key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
        {
            await SendInvite();
        }
    }

    private async Task RefreshData()
    {
        EnsureUserSet();

        var orgResult = await DataService.GetOrganizationByUserName(UserName);
        if (!orgResult.IsSuccess)
        {
            ToastService.ShowToast2(orgResult.Reason, Enums.ToastType.Warning);
            return;
        }

        _organization = orgResult.Value;
        _orgUsers.Clear();
        _invites.Clear();
        _deviceGroups.Clear();

        _invites.AddRange(DataService.GetAllInviteLinks(User.OrganizationID).OrderBy(x => x.InvitedUser));
        _deviceGroups.AddRange(DataService.GetDeviceGroupsForOrganization(User.OrganizationID).OrderBy(x => x.Name));
        var orgUsers = await DataService.GetAllUsersInOrganization(User.OrganizationID);
        _orgUsers.AddRange(orgUsers.OrderBy(x => x.FullName, StringComparer.CurrentCultureIgnoreCase));
        _groupDeviceCounts = DataService.CountDevicesByGroup(User.OrganizationID);
        LoadProfiles();
        ResetOrgDraft();
    }

    private void LoadProfiles()
    {
        EnsureUserSet();
        _profiles.Clear();
        _profiles.AddRange(AccessProfiles.GetProfiles(User.OrganizationID));
    }

    private string? GetUserProfileId(RemotelyUser user)
    {
        return _profiles.FirstOrDefault(x => x.UserIds.Contains(user.Id))?.Id;
    }

    private string GetGroupName(string groupId)
    {
        return _deviceGroups.FirstOrDefault(x => x.ID == groupId)?.Name ?? "(grupo removido)";
    }

    private void NewProfile()
    {
        _isNewProfile = true;
        _editingProfile = new AccessProfile
        {
            Name = string.Empty,
            AllowRemoteControl = true,
            AllowScripts = false,
            AllowDeviceManagement = false,
            RestrictToGroups = true
        };
    }

    private void EditProfile(AccessProfile profile)
    {
        _isNewProfile = false;
        _editingProfile = profile.Clone();
    }

    private void CancelProfileEdit()
    {
        _editingProfile = null;
    }

    private void ToggleProfileGroup(string groupId, ChangeEventArgs args)
    {
        if (_editingProfile is null)
        {
            return;
        }
        _editingProfile.DeviceGroupIds.Remove(groupId);
        if (args.Value is true)
        {
            _editingProfile.DeviceGroupIds.Add(groupId);
        }
    }

    private void ToggleProfileUser(string userId, ChangeEventArgs args)
    {
        if (_editingProfile is null)
        {
            return;
        }
        _editingProfile.UserIds.Remove(userId);
        if (args.Value is true)
        {
            _editingProfile.UserIds.Add(userId);
        }
    }

    private async Task SaveProfile()
    {
        EnsureUserSet();
        if (_editingProfile is null || !User.IsAdministrator)
        {
            return;
        }

        if (_editingProfile.RestrictToGroups && _editingProfile.DeviceGroupIds.Count == 0)
        {
            ToastService.ShowToast2("Escolha pelo menos um grupo ou desligue \"Só os grupos escolhidos\".", Enums.ToastType.Warning);
            return;
        }

        var result = await AccessProfiles.SaveProfile(User.OrganizationID, _editingProfile);
        if (!result.IsSuccess)
        {
            ToastService.ShowToast2(result.Reason, Enums.ToastType.Error);
            return;
        }

        ToastService.ShowToast2(_isNewProfile ? "Perfil criado." : "Perfil salvo.", Enums.ToastType.Success);
        await Audit(AuditAreas.Profiles, _isNewProfile ? "Criou o perfil de acesso" : "Alterou o perfil de acesso", _editingProfile?.Name);
        _editingProfile = null;
        await RefreshData();
    }

    private async Task DeleteProfile(AccessProfile profile)
    {
        EnsureUserSet();
        if (!User.IsAdministrator)
        {
            return;
        }

        var confirmed = await JsInterop.Confirm(new ConfirmOptions(
            "Excluir perfil de acesso",
            $"Excluir o perfil \"{profile.Name}\"? Os usuários dele voltam a ter acesso total aos grupos em que já estão.",
            "Excluir", Danger: true, Icon: "fa-solid fa-trash-can"));
        if (!confirmed)
        {
            return;
        }

        var result = await AccessProfiles.DeleteProfile(User.OrganizationID, profile.Id);
        if (!result.IsSuccess)
        {
            ToastService.ShowToast2(result.Reason, Enums.ToastType.Error);
            return;
        }

        if (_editingProfile?.Id == profile.Id)
        {
            _editingProfile = null;
        }
        ToastService.ShowToast2("Perfil excluído.", Enums.ToastType.Success);
        await Audit(AuditAreas.Profiles, "Excluiu o perfil de acesso", profile.Name);
        LoadProfiles();
    }

    private async Task ChangeUserProfile(RemotelyUser orgUser, ChangeEventArgs args)
    {
        EnsureUserSet();
        if (!User.IsAdministrator)
        {
            return;
        }

        var profileId = $"{args.Value}";
        var result = await AccessProfiles.AssignUser(
            User.OrganizationID,
            orgUser.Id,
            string.IsNullOrWhiteSpace(profileId) ? null : profileId);

        if (!result.IsSuccess)
        {
            ToastService.ShowToast2(result.Reason, Enums.ToastType.Error);
            return;
        }

        var profileName = _profiles.FirstOrDefault(x => x.Id == profileId)?.Name;
        ToastService.ShowToast2(
            profileName is null
                ? $"{orgUser.UserName} agora não tem perfil (acesso total aos seus grupos)."
                : $"{orgUser.UserName} agora usa o perfil {profileName}.",
            Enums.ToastType.Success);
        await Audit(AuditAreas.Users, "Mudou o perfil de acesso", orgUser.UserName, profileName ?? "sem perfil (acesso total aos grupos)");

        await RefreshData();
    }
    private async Task ResetPassword(RemotelyUser user)
    {
        EnsureUserSet();

        if (!User.IsAdministrator)
        {
            return;
        }

        var code = await UserManager.GeneratePasswordResetTokenAsync(user);
        code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));
        var resetUrl = $"{NavManager.BaseUri}Account/ResetPassword?code={code}";

        await Audit(AuditAreas.Users, "Gerou um link de redefinição de senha", user.UserName);
        await ModalService.ShowModal("Redefinição de senha", builder =>
        {
            builder.AddMarkupContent(0, $@"<div class=""mb-3"">Link para criar uma senha nova:</div>
                    <input readonly value=""{HtmlEncoder.Default.Encode(resetUrl)}"" class=""form-control"" />
                    <div class=""mt-3"">Envie este link ao usuário. Ele precisa abrir com a sessão do painel encerrada (deslogado).</div>");
        });
    }

    private async Task SendInvite()
    {
        EnsureUserSet();

        if (!User.IsAdministrator)
        {
            return;
        }

        if (!DataService.DoesUserExist(_inviteEmail))
        {
            var result = await DataService.CreateUser(_inviteEmail, _inviteAsAdmin, User.OrganizationID);
            if (result.IsSuccess)
            {
                var userResult = await DataService.GetUserByName(_inviteEmail);
                if (!userResult.IsSuccess)
                {
                    ToastService.ShowToast2(userResult.Reason, Enums.ToastType.Warning);
                    return;
                }

                var user = userResult.Value;

                        _orgUsers.Add(user);

                await Audit(AuditAreas.Users, "Criou a conta", user.UserName, _inviteAsAdmin ? "administrador" : null);
                _inviteAsAdmin = false;
                _inviteEmail = string.Empty;
                ToastService.ShowToast("Conta de usuário criada.");
                return;
            }
            else
            {
                ToastService.ShowToast("Falha ao criar o usuário.", classString: "bg-danger");
                return;
            }
        }
        else
        {

            var invite = new InviteViewModel()
            {
                InvitedUser = _inviteEmail,
                IsAdmin = _inviteAsAdmin
            };
            var newInvite = await DataService.AddInvite(User.OrganizationID, invite);

            if (!newInvite.IsSuccess)
            {
                ToastService.ShowToast($"Falha ao criar o convite. {newInvite.Reason}", classString: "bg-danger");
                return;
            }

            var inviteURL = $"{NavManager.BaseUri}Invite/{newInvite.Value.ID}";
            var orgName = HtmlEncoder.Default.Encode(_organization?.OrganizationName ?? "Remotely");
            var emailResult = await EmailSender.SendEmailAsync(invite.InvitedUser, $"Convite para a organização {_organization?.OrganizationName} no Remotely",
                    $@"<img src='{NavManager.BaseUri}images/Remotely_Logo.png'/>
                            <br><br>
                            Olá!
                            <br><br>
                            Você foi convidado para a organização <strong>{orgName}</strong> no Remotely.
                            <br><br>
                            Para entrar, <a href='{HtmlEncoder.Default.Encode(inviteURL)}'>clique aqui</a>.",
                    User.OrganizationID);
            await Audit(AuditAreas.Invites, emailResult ? "Enviou o convite" : "Criou o convite (o e-mail falhou)", invite.InvitedUser,
                invite.IsAdmin ? "administrador" : null, emailResult);
            if (emailResult)
            {
                ToastService.ShowToast("Convite enviado.");

                _inviteAsAdmin = false;
                _inviteEmail = string.Empty;
                _invites.Add(newInvite.Value);
            }
            else
            {
                ToastService.ShowToast("Erro ao enviar o e-mail de convite.", classString: "bg-danger");
            }
        }
    }

    private async Task SetUserIsAdmin(ChangeEventArgs args, RemotelyUser orgUser)
    {
        EnsureUserSet();

        if (!User.IsAdministrator)
        {
            return;
        }

        if (args.Value is not bool isAdmin)
        {
            return;
        }

        await DataService.ChangeUserIsAdmin(User.OrganizationID, orgUser.Id, isAdmin);
        ToastService.ShowToast("Permissão de administrador atualizada.");
        await Audit(AuditAreas.Users, isAdmin ? "Tornou administrador" : "Tirou de administrador", orgUser.UserName);
    }

    private Task Audit(string area, string action, string? target = null, string? details = null, bool success = true) =>
        User is null ? Task.CompletedTask : AuditLog.Record(User.OrganizationID, User.UserName, area, action, target, details, success);

    private void ShowDefaultOrgHelp()
    {
        ModalService.ShowModal("Organização padrão", new[]
        {
            "Opção disponível só para administradores do servidor. Quando marcada, define esta " +
            "organização como padrão do servidor. Se os apps de suporte rápido não conseguirem " +
            "identificar a organização, usarão a personalização da organização padrão."
        });
    }

    private void ShowDeviceGroupHelp()
    {
        ModalService.ShowModal("Grupos de dispositivos", new[]
       {
            "Grupos separam os computadores (por filial, setor, cliente...) e definem quem enxerga cada um e as regras do acesso remoto.",
            "Administradores veem tudo. Os demais veem os computadores dos grupos dos quais participam — marcados no grupo, no cadastro do usuário ou pelo perfil de acesso.",
            "Computador recém-instalado fica sem grupo. Ele aparece para quem tem a opção \"Ver computadores sem grupo\" no perfil (ligada por padrão), para ser colocado no grupo certo em Dispositivos › Ações › Mover para grupo.",
            "Nada muda até você clicar em Salvar no painel do grupo."
        });
    }

    private void ShowInvitesHelp()
    {
        ModalService.ShowModal("Convites", new[]
       {
            "Os convites pendentes aparecem aqui e podem ser revogados excluindo-os.",

            "Se o usuário não existir, o convite cria a conta e já o adiciona à organização atual. " +
            "Um link de redefinição de senha pode ser gerado na tabela de usuários.",

            "A opção Admin define se o novo usuário terá privilégios de administrador nesta organização."
        });
    }

    private void ShowUsersHelp()
    {
        ModalService.ShowModal("Usuários", new[]
        {
            "Adicionar usuário cria a conta já dentro desta organização e gera um link para a pessoa criar a própria senha (enviado por e-mail, se o SMTP estiver configurado).",
            "Para quem já tem conta em outra organização do servidor, use a aba Convites.",
            "Administradores veem todos os computadores e esta tela. Os demais seguem o perfil de acesso e os grupos de dispositivos marcados no cadastro, e (se o perfil permitir) também veem os computadores sem grupo."
        });
    }
}
