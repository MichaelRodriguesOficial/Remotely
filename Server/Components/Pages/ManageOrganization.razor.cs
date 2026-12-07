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
    private string _newDeviceGroupName = string.Empty;
    private Organization? _organization;
    private string _selectedDeviceGroupId = string.Empty;
    private readonly List<AccessProfile> _profiles = new();
    private AccessProfile? _editingProfile;
    private bool _isNewProfile;
    private static readonly (string Key, string Label, string Icon)[] OrgTabs =
    [
        ("overview", "Visão geral", "fa-solid fa-building"),
        ("groups", "Grupos", "fa-solid fa-layer-group"),
        ("users", "Usuários", "fa-solid fa-users"),
        ("profiles", "Perfis de acesso", "fa-solid fa-id-badge"),
        ("invites", "Convites", "fa-solid fa-envelope-open-text"),
        ("activity", "Atividade", "fa-solid fa-clock-rotate-left")
    ];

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

    private async Task CreateNewDeviceGroup()
    {
        EnsureUserSet();

        if (!User.IsAdministrator)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_newDeviceGroupName))
        {
            return;
        }

        var deviceGroup = new DeviceGroup()
        {
            Name = _newDeviceGroupName
        };

        var result = await DataService.AddDeviceGroup(User.OrganizationID, deviceGroup);
        if (!result.IsSuccess)
        {
            ToastService.ShowToast(result.Reason, classString: "bg-danger");
            return;
        }

        ToastService.ShowToast("Grupo de dispositivos criado.");
        await Audit(AuditAreas.Groups, "Criou o grupo", deviceGroup.Name);
        _deviceGroups.Add(deviceGroup);
        _newDeviceGroupName = string.Empty;
    }

    private void DefaultOrgCheckChanged(ChangeEventArgs args)
    {
        if (_organization is null)
        {
            return;
        }

        EnsureUserSet();

        if (!User.IsServerAdmin)
        {
            return;
        }

        if (args.Value is not bool isDefault)
        {
            return;
        }

        DataService.SetIsDefaultOrganization(_organization.ID, isDefault);
        ToastService.ShowToast("Organização padrão definida.");
        _ = Audit(AuditAreas.Organization, isDefault ? "Definiu como organização padrão do servidor" : "Deixou de ser a organização padrão", _organization.OrganizationName);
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

    private Task UpdateGroupRemote(DeviceGroup group, string? consent, bool notify) =>
        UpdateGroupRemote(group, consent, notify, group.RemoteControlConsentSeconds);

    /// <summary>O grupo aceita sozinho (o dele ou, sem modo próprio, o do servidor).</summary>
    private bool IsAutoAccept(DeviceGroup group) =>
        (string.IsNullOrWhiteSpace(group.RemoteControlConsent) ? _serverConsentMode : group.RemoteControlConsent) == ConsentModes.AutoAccept;

    private Task UpdateGroupSeconds(DeviceGroup group, object? value) =>
        UpdateGroupRemote(group, group.RemoteControlConsent, group.NotifyRemoteSessions,
            int.TryParse(value?.ToString(), out var seconds) ? seconds : null);

    private async Task UpdateGroupRemote(DeviceGroup group, string? consent, bool notify, int? seconds)
    {
        EnsureUserSet();
        var result = await DataService.UpdateDeviceGroupRemoteSettings(User.OrganizationID, group.ID, consent, notify, seconds);
        if (!result.IsSuccess)
        {
            ToastService.ShowToast2(result.Reason, ToastType.Warning);
            return;
        }

        group.RemoteControlConsent = string.IsNullOrWhiteSpace(consent) ? null : consent;
        group.NotifyRemoteSessions = notify;
        group.RemoteControlConsentSeconds = Remotely.Shared.Models.BrandingTexts.NormalizeAutoAcceptSeconds(seconds);
        var wait = group.RemoteControlConsentSeconds is { } groupSeconds ? $" em {groupSeconds} s" : "";
        ToastService.ShowToast2($"Grupo {group.Name}: aceite \"{RemoteControlPolicy.Describe(group.RemoteControlConsent).ToLowerInvariant()}\"{wait}{(notify ? ", com aviso de sessões" : "")}.", ToastType.Success);
        await Audit(AuditAreas.Groups, "Mudou o aceite do controle remoto", group.Name,
            $"{RemoteControlPolicy.Describe(group.RemoteControlConsent)}{wait}; aviso de sessões: {(notify ? "sim" : "não")}");
    }

    private async Task UpdateGroupSession(DeviceGroup group, string? privacy, bool record)
    {
        EnsureUserSet();
        var result = await DataService.UpdateDeviceGroupSessionSettings(User.OrganizationID, group.ID, privacy, record);
        if (!result.IsSuccess)
        {
            ToastService.ShowToast2(result.Reason, ToastType.Warning);
            return;
        }

        var normalized = RemoteControlPolicy.NormalizePrivacy(privacy);
        group.PrivacyScreen = normalized == PrivacyScreenModes.Allow ? null : normalized;
        group.RecordSessions = record;
        var label = RemoteControlPolicy.PrivacyOptions.First(x => x.Value == normalized).Label.ToLowerInvariant();
        ToastService.ShowToast2($"Grupo {group.Name}: tela preta \"{label}\"{(record ? ", sessões gravadas" : "")}.", ToastType.Success);
        await Audit(AuditAreas.Groups, "Mudou a tela preta e a gravação", group.Name, $"tela preta: {label}; gravar sessões: {(record ? "sim" : "não")}");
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

    private async Task EvaluateNewDeviceGroupKeyPress(KeyboardEventArgs args)
    {
        if (args.Key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
        {
            await CreateNewDeviceGroup();
        }
    }
    private void OrganizationNameChanged(ChangeEventArgs args)
    {
        if (_organization is null)
        {
            return;
        }

        EnsureUserSet();

        if (!User.IsAdministrator)
        {
            return;
        }

        if (args.Value is not string newName)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        if (newName.Length > 25)
        {
            ToastService.ShowToast("Use no máximo 25 caracteres.",
                classString: "bg-warning");
            return;
        }

        var oldName = _organization.OrganizationName;
        DataService.UpdateOrganizationName(_organization.ID, newName);
        _organization.OrganizationName = newName;
        _ = Audit(AuditAreas.Organization, "Mudou o nome da organização", newName, $"antes: {oldName}");
        ToastService.ShowToast("Nome da organização alterado.");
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
        _deviceGroups.AddRange(DataService.GetDeviceGroups(UserName).OrderBy(x => x.Name));
        var orgUsers = await DataService.GetAllUsersInOrganization(User.OrganizationID);
        _orgUsers.AddRange(orgUsers.OrderBy(x => x.UserName));
        LoadProfiles();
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

                await UserManager.ConfirmEmailAsync(user, await UserManager.GenerateEmailConfirmationTokenAsync(user));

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
            "Grupos de dispositivos servem para restringir permissões de usuários e filtrar " +
            "computadores na página inicial.",
            "Todos têm acesso aos dispositivos que não estão em um grupo. Só administradores e " +
            "usuários de um grupo têm acesso aos dispositivos daquele grupo."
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
            "Todos os usuários da organização são gerenciados aqui.",
            "Administradores têm acesso a esta tela e a todos os computadores."
        });
    }
}
