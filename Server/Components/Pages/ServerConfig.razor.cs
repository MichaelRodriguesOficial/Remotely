using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.SignalR;
using Remotely.Server.Hubs;
using Remotely.Server.Models;
using Remotely.Server.Services;
using Remotely.Shared.Entities;
using Remotely.Shared.Interfaces;
using System.Net;

namespace Remotely.Server.Components.Pages;

public partial class ServerConfig : AuthComponentBase
{
    private readonly List<RemotelyUser> _userList = new();
    private string? _alertMessage;
    private string? _bannedDeviceSelected;
    private string? _bannedDeviceToAdd;

    private string? _knownProxySelected;
    private string? _knownProxyToAdd;

    private bool _showAdminsOnly;
    private bool _showMyOrgAdminsOnly = true;
    private string? _trustedCorsOriginSelected;
    private string? _trustedCorsOriginToAdd;

    [Inject]
    public required ICircuitManager CircuitManager { get; init; }

    [Inject]
    public required IDataService DataService { get; init; }

    [Inject]
    public required IEmailSenderEx EmailSender { get; init; }

    [Inject]
    public required IModalService ModalService { get; init; }

    [Inject]
    public required IAgentHubSessionCache ServiceSessionCache { get; init; }

    [Inject]
    public required IToastService ToastService { get; init; }

    [Inject]
    public required IAgentUpdater AgentUpdater { get; init; }

    [Inject]
    public required ILogger<ServerConfig> Logger { get; init; }

    private SettingsModel Input { get; set; } = new();
    private IReadOnlyList<string> OutdatedDevices => AgentUpdater.GetOutdatedOnlineDeviceIds();
    private int TotalDevices => DataService.GetTotalDevices();

    private IEnumerable<RemotelyUser> UserList
    {
        get
        {
            if (User is null)
            {
                return [];
            }

            EnsureUserSet();

            return _userList.Where(x =>
                (!_showAdminsOnly || x.IsServerAdmin) &&
                (!_showMyOrgAdminsOnly || x.OrganizationID == User.OrganizationID));
        }
    }

    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();
        EnsureUserSet();
        if (!User.IsServerAdmin)
        {
            return;
        }

        Input = await DataService.GetSettings();

        _userList.AddRange(DataService.GetAllUsersForServer().OrderBy(x => x.UserName));
        _devicesWithoutKey = await DataService.CountDevicesWithoutAgentKey();
    }

    private int _devicesWithoutKey;

    private void AddBannedDevice()
    {
        if (string.IsNullOrWhiteSpace(_bannedDeviceToAdd))
        {
            return;
        }

        Input.BannedDevices.Add(_bannedDeviceToAdd);
        _bannedDeviceToAdd = string.Empty;
    }

    private void AddKnownProxy()
    {
        if (IPAddress.TryParse(_knownProxyToAdd, out _))
        {
            Input.KnownProxies.Add(_knownProxyToAdd);
        }
        else
        {
            ToastService.ShowToast2("Endereço IP inválido.", Enums.ToastType.Warning);
        }

        _knownProxyToAdd = string.Empty;
    }

    private void AddTrustedCorsOrigin()
    {
        if (string.IsNullOrWhiteSpace(_trustedCorsOriginToAdd))
        {
            return;
        }

        Input.TrustedCorsOrigins.Add(_trustedCorsOriginToAdd);
        _trustedCorsOriginToAdd = null;
    }

    private void HandleBannedDeviceKeyDown(KeyboardEventArgs args)
    {
        if (args.Key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
        {
            AddBannedDevice();
        }
    }

    private void HandleKnownProxyKeyDown(KeyboardEventArgs args)
    {
        if (args.Key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
        {
            AddKnownProxy();
        }
    }

    private void HandleTrustedCorsKeyDown(KeyboardEventArgs args)
    {
        if (args.Key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
        {
            AddTrustedCorsOrigin();
        }
    }
    private async Task HandleValidSubmit(EditContext context)
    {
        await Save();
    }

    private void RemoveBannedDeviceItem(string item)
    {
        _bannedDeviceSelected = item;
        RemoveBannedDevice();
    }

    private void RemoveKnownProxyItem(string item)
    {
        _knownProxySelected = item;
        RemoveKnownProxy();
    }

    private void RemoveTrustedCorsOriginItem(string item)
    {
        _trustedCorsOriginSelected = item;
        RemoveTrustedCorsOrigin();
    }

    private void RemoveBannedDevice()
    {
        if (string.IsNullOrWhiteSpace(_bannedDeviceSelected))
        {
            return;
        }

        Input.BannedDevices.Remove(_bannedDeviceSelected);
        _bannedDeviceSelected = null;
    }

    private void RemoveKnownProxy()
    {
        if (string.IsNullOrWhiteSpace(_knownProxySelected))
        {
            return;
        }
        Input.KnownProxies.Remove(_knownProxySelected);
        _knownProxySelected = null;
    }

    private void RemoveTrustedCorsOrigin()
    {
        if (string.IsNullOrWhiteSpace(_trustedCorsOriginSelected))
        {
            return;
        }

        Input.TrustedCorsOrigins.Remove(_trustedCorsOriginSelected);
        _trustedCorsOriginSelected = null;
    }

    private async Task Save()
    {
        if (await TrySave())
        {
            ToastService.ShowToast("Configuração salva.");
        }
    }

    /// <summary>Salva e mostra os valores como ficaram (limites aplicados). Falha aparece na tela.</summary>
    private async Task<bool> TrySave()
    {
        try
        {
            await DataService.SaveSettings(Input);
            Input = await DataService.GetSettings();
            return true;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Erro ao salvar a configuração do servidor.");
            ToastService.ShowToast2("Não foi possível salvar a configuração. Veja os logs do servidor.", Enums.ToastType.Error);
            return false;
        }
    }

    private async Task SaveAndTestSmtpSettings()
    {
        EnsureUserSet();

        if (!await TrySave())
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(User.Email))
        {
            ToastService.ShowToast2("O usuário não tem e-mail definido.", Enums.ToastType.Warning);
            return;
        }

        var success = await EmailSender.SendEmailAsync(User.Email, "Remotely: e-mail de teste", "Tudo certo: o servidor consegue enviar e-mails.", User.OrganizationID);
        if (success)
        {
            ToastService.ShowToast($"E-mail de teste enviado para {User.Email}. Verifique a caixa de entrada (ou o spam).");
            _alertMessage = $"E-mail de teste enviado para {User.Email}. Verifique a caixa de entrada (ou o spam).";
        }
        else
        {
            ToastService.ShowToast("Erro ao enviar o e-mail. Veja os logs do servidor para detalhes.", classString: "bg-danger");
            _alertMessage = "Erro ao enviar o e-mail. Veja os logs do servidor para detalhes.";
        }
    }

    private void SetIsServerAdmin(ChangeEventArgs ev, RemotelyUser user)
    {
        if (ev.Value is not bool isAdmin)
        {
            return;
        }

        EnsureUserSet();

        DataService.SetIsServerAdmin(user.Id, isAdmin, User.Id);
        ToastService.ShowToast("Administradores do servidor atualizados.");
    }

    private void ShowOutdatedDevices()
    {
        if (OutdatedDevices.Any())
        {
            var outdatedDeviceNames = DataService
                .GetDevices(OutdatedDevices)
                .Select(x => $"{x.DeviceName}");

            var body = outdatedDeviceNames.ToArray();

            ModalService.ShowModal("Dispositivos desatualizados", body);
        }
        else
        {
            ModalService.ShowModal("Dispositivos desatualizados", new[] { "Não há dispositivos desatualizados online no momento." });
        }
    }

    private async Task UpdateAllDevices()
    {
        EnsureUserSet();

        if (!User.IsServerAdmin)
        {
            return;
        }

        if (!OutdatedDevices.Any())
        {
            ToastService.ShowToast("Nenhum agente precisa de atualização.");
            return;
        }

        var sent = await AgentUpdater.UpdateNow(OutdatedDevices);
        ToastService.ShowToast($"Atualizando {sent} agente(s). Eles ficam offline por cerca de um minuto e voltam na versão nova.");
    }
}
