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
    private bool _isLoading = true;
    private Organization? _organization;
    private string _selectedDeviceGroupId = string.Empty;
    private readonly List<AccessProfile> _profiles = new();
    private AccessProfile? _editingProfile;
    private bool _isNewProfile;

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
        /// <summary>Administrador do servidor (SuperAdmin).</summary>
        public bool IsSuperAdmin { get; set; }

        /// <summary>
        /// O campo "Perfil": superadmin, admin ou o ID de um perfil de acesso (Suporte N1/N2/N3, Somente leitura
        /// ou um personalizado).
        /// </summary>
        public string Role
        {
            get => IsSuperAdmin ? BuiltInProfiles.SuperAdminRole
                : IsAdmin ? BuiltInProfiles.AdminRole
                : string.IsNullOrEmpty(ProfileId) ? BuiltInProfiles.TechnicianId : ProfileId;
            set
            {
                IsSuperAdmin = value == BuiltInProfiles.SuperAdminRole;
                IsAdmin = IsSuperAdmin || value == BuiltInProfiles.AdminRole;
                ProfileId = IsAdmin ? string.Empty : value;
            }
        }
        /// <summary>O e-mail já tem conta em outra organização: oferece o convite.</summary>
        public bool OfferInvite { get; set; }
        public bool Saving { get; set; }
    }

    private string _groupSearch = string.Empty;

    private IEnumerable<DeviceGroup> FilteredGroups
    {
        get
        {
            var term = Fold(_groupSearch);
            return term.Length == 0 ? _deviceGroups : _deviceGroups.Where(x => Fold(x.Name).Contains(term));
        }
    }

    private IEnumerable<(string Key, string Label)> UserFilters
    {
        get
        {
            yield return ("all", "Todos");
            yield return ("admins", "Administradores");
            yield return ("support", "Suporte");
            yield return ("readonly", "Somente leitura");
            if (_profiles.Any(x => !x.IsBuiltIn))
            {
                yield return ("custom", "Outros perfis");
            }
            yield return ("nologin", "Nunca entraram");
        }
    }

    private IEnumerable<RemotelyUser> FilteredUsers
    {
        get
        {
            IEnumerable<RemotelyUser> users = _orgUsers;
            users = _userFilter switch
            {
                "admins" => users.Where(x => x.IsAdministrator),
                "support" => users.Where(x => !x.IsAdministrator && BuiltInProfiles.IsSupport(GetUserProfileId(x))),
                "readonly" => users.Where(x => !x.IsAdministrator && GetUserProfileId(x) == BuiltInProfiles.ReadOnlyId),
                "custom" => users.Where(x => !x.IsAdministrator && GetUserProfileId(x) is { } id && !BuiltInProfiles.IsBuiltInId(id)),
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

    /// <summary>Nome do perfil para a lista: SuperAdmin, Administrador ou o perfil de acesso.</summary>
    private string RoleName(RemotelyUser user) =>
        user.IsServerAdmin ? "SuperAdmin"
        : user.IsAdministrator ? "Administrador"
        : ProfileName(user) ?? "Suporte N3";

    private static string RoleIcon(RemotelyUser user, AccessProfile? profile) =>
        user.IsServerAdmin ? "fa-solid fa-shield-halved"
        : user.IsAdministrator ? "fa-solid fa-crown"
        : profile?.BuiltIn == BuiltInProfiles.ReadOnly ? "fa-solid fa-eye"
        : profile?.BuiltIn == BuiltInProfiles.SupportN1 ? "fa-solid fa-headset"
        : profile?.BuiltIn == BuiltInProfiles.SupportN2 ? "fa-solid fa-stethoscope"
        : profile?.BuiltIn == BuiltInProfiles.Technician ? "fa-solid fa-screwdriver-wrench"
        : "fa-solid fa-id-badge";

    private void NewUser()
    {
        _editor = new UserEditor { ProfileId = BuiltInProfiles.SupportN1Id };
    }

    private void OpenUser(RemotelyUser user)
    {
        _editor = new UserEditor
        {
            Target = user,
            Email = user.Email ?? user.UserName ?? string.Empty,
            IsAdmin = user.IsAdministrator,
            IsSuperAdmin = user.IsServerAdmin,
            ProfileId = user.IsAdministrator ? string.Empty : GetUserProfileId(user) ?? BuiltInProfiles.TechnicianId,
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
        _editor.OfferInvite = false;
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
            if (_orgUsers.Any(x => string.Equals(x.UserName, email, StringComparison.OrdinalIgnoreCase)))
            {
                editor.Error = "Esta pessoa já é usuária desta organização.";
                return;
            }
            editor.OfferInvite = true;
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
        if (editor.IsSuperAdmin && User.IsServerAdmin)
        {
            await DataService.SetIsServerAdmin(user.Id, true, User.Id);
        }

        var details = new List<string>();
        details.Add($"perfil {RoleLabel(editor.Role)}");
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
            var adminResult = await DataService.ChangeUserIsAdmin(User.OrganizationID, target.Id, editor.IsAdmin, User.IsServerAdmin);
            if (adminResult.IsSuccess)
            {
                changes.Add(editor.IsAdmin ? "virou administrador" : "deixou de ser administrador");
            }
            else
            {
                ToastService.ShowToast2(adminResult.Reason, ToastType.Warning);
            }
        }

        // SuperAdmin: só quem já é SuperAdmin dá ou tira (e ninguém tira de si mesmo).
        if (target.Id != User.Id && User.IsServerAdmin && editor.IsSuperAdmin != target.IsServerAdmin)
        {
            await DataService.SetIsServerAdmin(target.Id, editor.IsSuperAdmin, User.Id);
            changes.Add(editor.IsSuperAdmin ? "virou SuperAdmin" : "deixou de ser SuperAdmin");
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

        // Quem não é administrador sempre fica em um perfil (sem escolha: Suporte N3).
        var wantedProfile = editor.IsAdmin ? null
            : string.IsNullOrWhiteSpace(editor.ProfileId) ? BuiltInProfiles.TechnicianId : editor.ProfileId;
        var currentProfile = isNew ? null : GetUserProfileId(user);
        if (isNew || wantedProfile != currentProfile)
        {
            var assign = await AccessProfiles.AssignUser(User!.OrganizationID, user.Id, wantedProfile);
            if (assign.IsSuccess && !isNew)
            {
                changes.Add($"perfil {RoleLabel(editor.Role)}");
            }
            else
            {
                ToastService.ShowToast2(assign.Reason, ToastType.Warning);
            }
        }
        return changes;
    }

    private string _tab = "users";

    /// <summary>users, profiles, groups ou activity.</summary>
    [Parameter]
    public string Section { get; set; } = "users";

    private sealed record SectionInfo(string Key, string Route, string Title, string Subtitle, string Icon);

    private static readonly SectionInfo[] Sections =
    [
        new("users", "users", "Usuários", "Quem usa o painel desta organização. Adicione pessoas novas ou convide quem já tem conta em outra organização.", "fa-solid fa-users"),
        new("profiles", "access-profiles", "Perfis de acesso", "O que cada técnico pode fazer no painel e quais computadores enxerga.", "fa-solid fa-id-badge"),
        new("groups", "device-groups", "Grupos de dispositivos", "Organize os computadores, defina quem enxerga cada grupo e as regras do acesso remoto.", "fa-solid fa-layer-group"),
        new("activity", "activity", "Atividade", "Quem mudou o quê na organização. Fica guardado por um ano.", "fa-solid fa-clock-rotate-left")
    ];

    private SectionInfo CurrentSection => Sections.FirstOrDefault(x => x.Key == _tab) ?? Sections[0];

    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        _tab = Sections.Any(x => x.Key == Section) ? Section : "users";
    }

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
    private IConfirmService ConfirmService { get; set; } = null!;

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

        var allowed = await DataService.CheckUserDeletion(User.OrganizationID, User.Id, user.Id);
        if (!allowed.IsSuccess)
        {
            ToastService.ShowToast2(allowed.Reason, ToastType.Warning);
            return;
        }

        // Confirmação forte: digitar o e-mail da pessoa.
        var confirm = await ConfirmService.Ask(new ConfirmOptions("Excluir usuário",
            $"{user.FullName} ({user.Email}) perde o acesso ao painel na hora. O histórico de sessões e a atividade continuam. Não dá para desfazer. Para confirmar, digite o e-mail da pessoa.",
            "Excluir", Danger: true, Icon: "fa-solid fa-user-xmark") { InputLabel = "E-mail", InputValue = string.Empty });
        if (!confirm.Confirmed)
        {
            return;
        }
        if (!string.Equals(confirm.Text?.Trim(), user.Email, StringComparison.OrdinalIgnoreCase))
        {
            ToastService.ShowToast2("O e-mail não confere. Nada foi excluído.", ToastType.Warning);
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
    }

    private void LoadProfiles()
    {
        EnsureUserSet();
        _profiles.Clear();
        _profiles.AddRange(AccessProfiles.GetProfiles(User.OrganizationID));

        // Quem não é administrador e não está em perfil nenhum conta como Suporte N3.
        var technician = _profiles.FirstOrDefault(x => x.Id == BuiltInProfiles.TechnicianId);
        if (technician is not null)
        {
            foreach (var user in _orgUsers.Where(u => !u.IsAdministrator && !_profiles.Any(p => p.UserIds.Contains(u.Id))))
            {
                technician.UserIds.Add(user.Id);
            }
        }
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

    /// <summary>Novo perfil personalizado com as permissões de outro (ex.: um N2 sem registro).</summary>
    private void DuplicateProfile(AccessProfile profile)
    {
        _isNewProfile = true;
        var copy = profile.Clone();
        copy.Id = Guid.NewGuid().ToString();
        copy.BuiltIn = null;
        copy.Name = $"{profile.Name} (cópia)";
        copy.UserIds = new List<string>();
        _editingProfile = copy;
    }

    private sealed record RoleColumn(string Key, string Name, string Icon);

    private static readonly RoleColumn[] RoleColumns =
    [
        new(BuiltInProfiles.SuperAdminRole, "SuperAdmin", "fa-solid fa-shield-halved"),
        new(BuiltInProfiles.AdminRole, "Administrador", "fa-solid fa-crown"),
        new(BuiltInProfiles.SupportN1Id, "Suporte N1", "fa-solid fa-headset"),
        new(BuiltInProfiles.SupportN2Id, "Suporte N2", "fa-solid fa-stethoscope"),
        new(BuiltInProfiles.TechnicianId, "Suporte N3", "fa-solid fa-screwdriver-wrench"),
        new(BuiltInProfiles.ReadOnlyId, "Somente leitura", "fa-solid fa-eye")
    ];

    private sealed record RoleRow(string Icon, string Label, string? Hint, string[] Cells, bool IsSection = false);

    private static RoleRow MatrixSection(string icon, string label) => new(icon, label, null, [], IsSection: true);

    /// <summary>
    /// O que cada perfil pronto pode fazer (SuperAdmin, Administrador, Suporte N1, N2, N3, Somente leitura),
    /// pelas seções do menu. Precisa acompanhar as checagens das telas e do servidor.
    /// </summary>
    private static readonly RoleRow[] RoleMatrix =
    [
        MatrixSection("fa-solid fa-display", "Computadores"),
        new("fa-solid fa-display", "Dispositivos, Inventário, Diagnóstico e Mapa (ver)", "Resumo, inventário, resultados dos testes, histórico de scripts e logs do agente", ["todos", "todos", "seus grupos + sem grupo", "seus grupos + sem grupo", "seus grupos + sem grupo", "seus grupos"]),
        new("fa-solid fa-heart-pulse", "Monitoramento (ver alertas e incidentes)", null, ["todos", "todos", "seus grupos + sem grupo", "seus grupos + sem grupo", "seus grupos + sem grupo", "seus grupos"]),
        new("fa-solid fa-screwdriver-wrench", "Monitoramento: janelas de manutenção e resolver incidentes", null, ["sim", "sim", "não", "sim", "sim", "não"]),
        new("fa-solid fa-sliders", "Monitoramento: regras de alerta", null, ["sim", "sim", "não", "não", "não", "não"]),
        new("fa-solid fa-stethoscope", "Rodar diagnósticos e reparos", null, ["sim", "sim", "não", "sim", "sim", "não"]),
        new("fa-solid fa-microchip", "Processos, serviços, eventos, arquivos, registro, contas e conformidade", "Ver e mexer no computador ao vivo", ["sim", "sim", "não", "sim", "sim", "não"]),
        new("fa-solid fa-pen", "Editar o computador, mover de grupo, reiniciar, desligar, ligar e atualizar o agente", null, ["sim", "sim", "não", "sim", "sim", "não"]),
        new("fa-solid fa-location-dot", "Localizar e bloquear o computador", null, ["sim", "sim", "não", "sim", "sim", "não"]),
        new("fa-solid fa-boxes-stacked", "Pedir nova coleta de inventário", null, ["sim", "sim", "sim", "sim", "sim", "sim"]),
        new("fa-solid fa-tags", "Pôr e tirar tags", null, ["sim", "sim", "não", "não", "não", "não"]),
        new("fa-solid fa-trash-can", "Desinstalar o agente e apagar dados do computador", null, ["sim", "sim", "não", "não", "não", "não"]),
        new("fa-solid fa-key", "Chaves do BitLocker e dados sensíveis do inventário", null, ["sim", "sim", "não", "não", "não", "não"]),
        MatrixSection("fa-solid fa-desktop", "Acesso remoto"),
        new("fa-solid fa-desktop", "Controle remoto, somente visualizar e chat", "Com mouse, teclado, área de transferência e arquivos", ["sim", "sim", "sim", "sim", "sim", "não"]),
        new("fa-solid fa-keyboard", "Ctrl+Alt+Del, bloquear teclado e mouse e trocar a sessão", "Durante o controle remoto", ["sim", "sim", "não", "sim", "sim", "não"]),
        new("fa-solid fa-clock-rotate-left", "Sessões remotas (histórico)", null, ["todas", "todas", "as suas", "as suas", "as suas", "as suas"]),
        new("fa-solid fa-circle-play", "Assistir gravações das sessões", null, ["sim", "sim", "não", "não", "não", "não"]),
        MatrixSection("fa-solid fa-paper-plane", "Automação"),
        new("fa-solid fa-terminal", "Terminal e scripts rápidos", null, ["sim", "sim", "não", "não", "sim", "não"]),
        new("fa-solid fa-paper-plane", "Deploy: implantações e biblioteca de scripts", null, ["sim", "sim", "não", "não", "sim", "não"]),
        new("fa-solid fa-shield-halved", "Políticas por grupo", null, ["sim", "sim", "não", "não", "só ver", "não"]),
        new("fa-solid fa-calendar-check", "Relatórios agendados", null, ["sim", "sim", "não", "não", "não", "não"]),
        MatrixSection("fa-solid fa-download", "Instalação"),
        new("fa-solid fa-download", "Downloads (cliente de suporte)", null, ["sim", "sim", "sim", "sim", "sim", "sim"]),
        new("fa-solid fa-rocket", "Instalar agente", null, ["sim", "sim", "não", "sim", "sim", "não"]),
        MatrixSection("fa-solid fa-user-shield", "Administração"),
        new("fa-solid fa-users", "Usuários e convites", null, ["sim", "sim", "não", "não", "não", "não"]),
        new("fa-solid fa-id-badge", "Perfis de acesso", null, ["sim", "sim", "não", "não", "não", "não"]),
        new("fa-solid fa-layer-group", "Grupos de dispositivos", null, ["sim", "sim", "não", "não", "não", "não"]),
        new("fa-solid fa-tags", "Tags (cadastro)", null, ["sim", "sim", "não", "não", "não", "não"]),
        new("fa-solid fa-clock-rotate-left", "Atividade", null, ["sim", "sim", "não", "não", "não", "não"]),
        new("fa-solid fa-palette", "Personalização", null, ["sim", "sim", "não", "não", "não", "não"]),
        new("fa-solid fa-key", "Chaves de API e documentação da API", null, ["sim", "sim", "não", "não", "não", "não"]),
        MatrixSection("fa-solid fa-server", "Servidor"),
        new("fa-solid fa-sliders", "Configuração do servidor e visão geral das organizações", null, ["sim", "não", "não", "não", "não", "não"]),
        new("fa-solid fa-file-lines", "Logs do servidor", null, ["sim", "não", "não", "não", "não", "não"]),
        new("fa-solid fa-user-shield", "Dar ou tirar SuperAdmin", null, ["sim", "não", "não", "não", "não", "não"])
    ];

    private int RoleCount(string role) => role switch
    {
        BuiltInProfiles.SuperAdminRole => _orgUsers.Count(x => x.IsServerAdmin),
        BuiltInProfiles.AdminRole => _orgUsers.Count(x => x.IsAdministrator && !x.IsServerAdmin),
        _ => _orgUsers.Count(x => !x.IsAdministrator && GetUserProfileId(x) == role)
    };

    private string RoleDescription(string role) => role switch
    {
        BuiltInProfiles.SuperAdminRole => "Tudo de Administrador e mais a configuração e os logs do servidor e todas as organizações.",
        BuiltInProfiles.AdminRole => "Vê todos os computadores, faz tudo neles e administra a organização (usuários, perfis, grupos, tags, políticas, personalização).",
        _ => _profiles.FirstOrDefault(x => x.Id == role)?.Description ?? "Perfil personalizado."
    };

    private string RoleLabel(string role) => role switch
    {
        BuiltInProfiles.SuperAdminRole => "SuperAdmin",
        BuiltInProfiles.AdminRole => "Administrador",
        _ => _profiles.FirstOrDefault(x => x.Id == role)?.Name ?? "Suporte N3"
    };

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

        // Quem sai do Suporte N3 precisa de outro perfil (sem perfil, a pessoa continua no N3).
        if (_editingProfile.Id == BuiltInProfiles.TechnicianId)
        {
            var before = _profiles.FirstOrDefault(x => x.Id == BuiltInProfiles.TechnicianId)?.UserIds ?? [];
            if (before.Except(_editingProfile.UserIds).Any())
            {
                ToastService.ShowToast2("Para tirar alguém do Suporte N3, marque a pessoa em outro perfil (ou mude o perfil dela em Usuários).", Enums.ToastType.Warning);
                return;
            }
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

        if (!User.IsAdministrator || user.OrganizationID != User.OrganizationID && !User.IsServerAdmin)
        {
            return;
        }

        // Com o link dá para entrar como a pessoa: o administrador da organização não gera para um SuperAdmin.
        if (user.IsServerAdmin && !User.IsServerAdmin)
        {
            ToastService.ShowToast2("Só um SuperAdmin gera o link de senha de outro SuperAdmin.", ToastType.Warning);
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

    /// <summary>Convite para quem já tem conta em outra organização deste servidor (vale 7 dias).</summary>
    private async Task<bool> SendInviteTo(string email, bool isAdmin)
    {
        EnsureUserSet();
        if (!User.IsAdministrator || string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        var invite = new InviteViewModel()
        {
            InvitedUser = email.Trim().ToLowerInvariant(),
            IsAdmin = isAdmin
        };
        var newInvite = await DataService.AddInvite(User.OrganizationID, invite);
        if (!newInvite.IsSuccess)
        {
            ToastService.ShowToast2($"Falha ao criar o convite. {newInvite.Reason}", ToastType.Error);
            return false;
        }

        // O convite vale mesmo se o e-mail falhar: o link pode ser copiado na lista de convites.
        _invites.RemoveAll(x => string.Equals(x.InvitedUser, invite.InvitedUser, StringComparison.OrdinalIgnoreCase));
        _invites.Add(newInvite.Value);
        _invites.Sort((a, b) => string.Compare(a.InvitedUser, b.InvitedUser, StringComparison.OrdinalIgnoreCase));

        var inviteURL = InviteUrl(newInvite.Value);
        var orgName = HtmlEncoder.Default.Encode(_organization?.OrganizationName ?? "Remotely");
        var emailResult = await EmailSender.SendEmailAsync(invite.InvitedUser, $"Convite para a organização {_organization?.OrganizationName} no Remotely",
                $@"<img src='{NavManager.BaseUri}images/Remotely_Logo.png'/>
                        <br><br>
                        Olá!
                        <br><br>
                        Você foi convidado para a organização <strong>{orgName}</strong> no Remotely.
                        <br><br>
                        Entre com a sua conta e <a href='{HtmlEncoder.Default.Encode(inviteURL)}'>clique aqui</a> para aceitar.
                        Ao aceitar, você sai da organização atual. O convite vale 7 dias.",
                User.OrganizationID);
        await Audit(AuditAreas.Invites, emailResult ? "Enviou o convite" : "Criou o convite (o e-mail falhou)", invite.InvitedUser,
            invite.IsAdmin ? "administrador" : null, emailResult);

        if (emailResult)
        {
            ToastService.ShowToast2("Convite enviado por e-mail.", ToastType.Success);
        }
        else
        {
            ToastService.ShowToast2("Convite criado, mas o e-mail não foi enviado. Copie o link em Convites pendentes e mande por outro meio.", ToastType.Warning);
        }
        return true;
    }

    private async Task InviteFromEditor(UserEditor editor)
    {
        editor.Saving = true;
        try
        {
            if (await SendInviteTo(editor.Email, editor.IsAdmin))
            {
                CloseEditor();
            }
        }
        finally
        {
            editor.Saving = false;
        }
    }

    private string InviteUrl(InviteLink invite) => $"{NavManager.BaseUri}Invite/{invite.ID}";

    private async Task CopyInviteLink(InviteLink invite)
    {
        await JsInterop.SetClipboardText(InviteUrl(invite));
        ToastService.ShowToast2("Link do convite copiado.", ToastType.Success);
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

        var result = await DataService.ChangeUserIsAdmin(User.OrganizationID, orgUser.Id, isAdmin, User.IsServerAdmin);
        if (!result.IsSuccess)
        {
            ToastService.ShowToast2(result.Reason, ToastType.Warning);
            await RefreshData();
            return;
        }
        ToastService.ShowToast("Permissão de administrador atualizada.");
        await Audit(AuditAreas.Users, isAdmin ? "Tornou administrador" : "Tirou de administrador", orgUser.UserName);
    }

    private Task Audit(string area, string action, string? target = null, string? details = null, bool success = true) =>
        User is null ? Task.CompletedTask : AuditLog.Record(User.OrganizationID, User.UserName, area, action, target, details, success);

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
            "Convite é só para quem já tem conta em OUTRA organização deste servidor. E-mail novo não precisa de convite: Adicionar usuário cria a conta direto aqui.",
            "A pessoa recebe o link por e-mail, entra com a conta dela, abre o link e confirma. Ela sai da organização em que está e passa para esta (como administradora, se marcado).",
            "Cada convite vale 7 dias e só pode ser usado uma vez. Convidar o mesmo e-mail de novo troca o convite anterior. Se o e-mail não sair, copie o link aqui e mande por outro meio.",
            "Para cancelar, exclua o convite."
        });
    }

    private void ShowUsersHelp()
    {
        ModalService.ShowModal("Usuários", new[]
        {
            "Adicionar usuário cria a conta já dentro desta organização e gera um link para a pessoa criar a própria senha (enviado por e-mail, se o SMTP estiver configurado).",
            "Se o e-mail já tiver conta em outra organização deste servidor, o painel oferece mandar um convite (a pessoa troca de organização ao aceitar).",
            "Administradores veem todos os computadores e esta tela. Os demais seguem o perfil de acesso e os grupos de dispositivos marcados no cadastro, e (se o perfil permitir) também veem os computadores sem grupo."
        });
    }
}
