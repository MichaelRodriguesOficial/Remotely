using Microsoft.AspNetCore.Components;
using Monitaris.Server.Hubs;
using Monitaris.Server.Models.Messages;
using Monitaris.Server.Services;
using Monitaris.Server.Services.Stores;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Models.Inventory;
using System.Collections.Concurrent;

namespace Monitaris.Server.Components.Devices;

public partial class DeviceWorkspace : AuthComponentBase
{
    private sealed record TabInfo(string Key, string Label, string Icon, Func<DeviceWorkspace, bool> Visible);

    /// <summary>Abas na ordem em que aparecem. As chaves antigas da URL ("device") continuam valendo.</summary>
    private static readonly TabInfo[] Tabs =
    [
        new(DeviceModalState.DefaultTab, "Resumo", "fa-solid fa-circle-info", _ => true),
        new("inventory", "Inventário", "fa-solid fa-boxes-stacked", _ => true),
        new("diagnostics", "Diagnóstico", "fa-solid fa-stethoscope", _ => true),
        new("events", "Eventos", "fa-solid fa-list-ul", x => x.CanManageOrRepair),
        new("processes", "Processos", "fa-solid fa-microchip", x => x.CanManageOrRepair),
        new("services", "Serviços", "fa-solid fa-gears", x => x.CanManageOrRepair),
        new("files", "Arquivos", "fa-solid fa-folder-open", x => x.Permissions.ManageDevices),
        new("registry", "Registro", "fa-solid fa-sitemap", x => x.Permissions.ManageDevices && x.IsWindowsDevice),
        new("accounts", "Contas", "fa-solid fa-users", x => x.Permissions.ManageDevices),
        new("location", "Localização", "fa-solid fa-location-dot", x => x.Permissions.ManageDevices),
        new("compliance", "Conformidade", "fa-solid fa-clipboard-check", x => x.CanManageOrRepair),
        new("script-history", "Deploy", "fa-solid fa-paper-plane", _ => true),
        new("remote-logs", "Logs do agente", "fa-solid fa-file-lines", _ => true)
    ];

    private readonly ConcurrentQueue<string> _logLines = new();
    private readonly ConcurrentQueue<ScriptResult> _scriptResults = new();

    private string? _alertMessage;
    private Device? _device;
    private bool _userHasAccess;
    private bool _isLoading = true;
    private DeviceGroup[] _deviceGroups = [];
    private DeviceInventory? _inventory;
    private bool _isRefreshingInventory;
    private Monitaris.Server.Models.UserNameDisplayFormat _nameFormat;
    private string? _loadedDeviceId;
    private string _tab = DeviceModalState.DefaultTab;

    [Parameter, EditorRequired]
    public string DeviceId { get; set; } = string.Empty;

    [Parameter]
    public string? Tab { get; set; }

    /// <summary>A aba mudou (a página atualiza a URL; a janela guarda a aba para o próximo computador).</summary>
    [Parameter]
    public EventCallback<string> TabChanged { get; set; }

    [Parameter]
    public bool InModal { get; set; }

    /// <summary>Botões à direita do cabeçalho (anterior, próximo, fechar).</summary>
    [Parameter]
    public RenderFragment? HeaderTools { get; set; }

    /// <summary>ID do título, para o aria-labelledby da janela.</summary>
    [Parameter]
    public string TitleId { get; set; } = "device-workspace-title";

    [Inject]
    private ICircuitConnection CircuitConnection { get; set; } = null!;

    [Inject]
    private IDataService DataService { get; set; } = null!;

    [Inject]
    private Monitaris.Server.Services.Monitoring.IMonitoringService Monitoring { get; set; } = null!;

    /// <summary>Modo manutenção ativo para este computador (ou o grupo dele).</summary>
    private MaintenanceWindow? _maintenance;

    [Inject]
    private Monitaris.Server.Services.Location.ILocationService Locations { get; set; } = null!;

    /// <summary>Modo perdido ligado para este computador.</summary>
    private DeviceLostMode? _lostMode;

    [Inject]
    private IJsInterop JsInterop { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private IDeviceListState ListState { get; set; } = null!;

    private bool CanManageOrRepair => Permissions.ManageDevices || Permissions.Repairs;

    private bool IsWindowsDevice => _device?.Platform?.Contains("Windows", StringComparison.OrdinalIgnoreCase) == true;

    private List<(string Tag, int Count)> _knownTags = [];

    private string? GroupName => _deviceGroups.FirstOrDefault(x => x.ID == _device?.DeviceGroupID)?.Name;

    private string LastSeen => _device is null || _device.LastOnline == default
        ? "nunca conectou"
        : _device.LastOnline.ToLocalTime().ToString("dd/MM/yyyy HH:mm");

    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();
        EnsureUserSet();

        _deviceGroups = DataService.GetDeviceGroups(UserName);
        _nameFormat = (await DataService.GetSettings()).UserNameDisplayFormat;
        _knownTags = await DataService.GetDeviceTagUsage(User);

        await Register<ReceiveLogsMessage, string>(CircuitConnection.ConnectionId, HandleReceiveLogsMessage);
        await Register<InventoryUpdatedMessage, string>(CircuitConnection.ConnectionId, HandleInventoryUpdated);
        await Register<DeviceStateChangedMessage, string>(CircuitConnection.ConnectionId, HandleDeviceStateChanged);
    }

    protected override async Task OnParametersSetAsync()
    {
        await base.OnParametersSetAsync();

        var requestedTab = NormalizeTab(Tab);
        var deviceChanged = !string.Equals(_loadedDeviceId, DeviceId, StringComparison.OrdinalIgnoreCase);

        if (deviceChanged)
        {
            await LoadDevice();
        }

        if (deviceChanged || requestedTab != _tab)
        {
            _tab = requestedTab;
            OnTabActivated();
        }
    }

    private static string NormalizeTab(string? tab) => tab switch
    {
        null or "" or "device" => DeviceModalState.DefaultTab,
        _ when Tabs.Any(x => x.Key == tab) => tab,
        _ => DeviceModalState.DefaultTab
    };

    private async Task LoadDevice()
    {
        _loadedDeviceId = DeviceId;
        _device = null;
        _inventory = null;
        _userHasAccess = false;
        _isRefreshingInventory = false;
        _logLines.Clear();
        _scriptResults.Clear();
        _alertMessage = null;
        _maintenance = null;
        _lostMode = null;

        if (string.IsNullOrWhiteSpace(DeviceId))
        {
            _isLoading = false;
            return;
        }

        _isLoading = true;
        EnsureUserSet();

        var deviceResult = await DataService.GetDevice(DeviceId.Trim());
        if (deviceResult.IsSuccess)
        {
            _device = deviceResult.Value;
            _userHasAccess = DataService.DoesUserHaveAccessToDevice(_device.ID, User);
            if (_userHasAccess)
            {
                _maintenance = Monitaris.Shared.Models.Monitoring.MonitorLogic.ActiveMaintenance(
                    await Monitoring.GetMaintenance(_device.OrganizationID), _device.ID, _device.DeviceGroupID, DateTimeOffset.Now);
                _lostMode = (await Locations.GetLostModes(_device.OrganizationID)).GetValueOrDefault(_device.ID);
                await LoadInventory();
                if (_device.IsOnline)
                {
                    // Métricas frescas ao abrir (CPU, memória, usuário).
                    await CircuitConnection.TriggerHeartbeat(_device.ID);
                }
            }
        }

        _isLoading = false;
    }

    private async Task SelectTab(string tab)
    {
        tab = NormalizeTab(tab);
        if (tab == _tab)
        {
            return;
        }

        _tab = tab;
        OnTabActivated();
        await TabChanged.InvokeAsync(tab);
    }

    private void OnTabActivated()
    {
        if (_device is null || !_userHasAccess)
        {
            return;
        }

        switch (_tab)
        {
            case "remote-logs":
                GetRemoteLogs();
                break;
            case "script-history":
                LoadScriptHistory();
                break;
        }
    }

    private async Task LoadInventory()
    {
        if (_device is null)
        {
            return;
        }

        var record = await DataService.GetDeviceInventory(_device.ID);
        _inventory = InventorySerializer.FromJson(record?.Data);
    }

    private async Task HandleInventoryUpdated(object subscriber, InventoryUpdatedMessage message)
    {
        if (_device is null || message.DeviceId != _device.ID)
        {
            return;
        }

        await LoadInventory();

        if (_isRefreshingInventory)
        {
            _isRefreshingInventory = false;
            ToastService.ShowToast2("Inventário atualizado.", Enums.ToastType.Success);
        }

        await InvokeAsync(StateHasChanged);
    }

    private async Task HandleDeviceStateChanged(object subscriber, DeviceStateChangedMessage message)
    {
        if (_device is null || message.Device.ID != _device.ID)
        {
            return;
        }

        // Só o que vem do agente; o formulário fica como o usuário deixou.
        _device.ApplyAgentState(message.Device);
        await InvokeAsync(StateHasChanged);
    }

    private async Task HandleReceiveLogsMessage(object subscriber, ReceiveLogsMessage message)
    {
        _logLines.Enqueue(message.LogChunk);
        await InvokeAsync(StateHasChanged);
    }

    private async Task RefreshInventory()
    {
        if (_device is null)
        {
            return;
        }

        if (!_device.IsOnline)
        {
            ToastService.ShowToast2("O dispositivo está offline.", Enums.ToastType.Warning);
            return;
        }

        if (!await CircuitConnection.RequestInventory(_device.ID))
        {
            ToastService.ShowToast2("Não foi possível pedir o inventário ao agente.", Enums.ToastType.Warning);
            return;
        }

        _isRefreshingInventory = true;
        ToastService.ShowToast2("Coleta solicitada. O inventário aparece aqui em alguns segundos.", Enums.ToastType.Info);

        // Agente antigo (sem inventário): não fica girando para sempre.
        var deviceId = _device.ID;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromMinutes(2));
            if (_isRefreshingInventory && _device?.ID == deviceId)
            {
                _isRefreshingInventory = false;
                await InvokeAsync(StateHasChanged);
            }
        });
    }

    private string GetUserDisplay()
    {
        if (_device is null)
        {
            return string.Empty;
        }

        var (user, fullName) = DeviceDisplay.GetUser(_device, _nameFormat);
        return fullName is null ? user : $"{fullName} · {user}";
    }

    private async Task ResetAgentKey()
    {
        EnsureUserSet();
        if (_device is null || !User.IsAdministrator)
        {
            return;
        }

        var confirmed = await JsInterop.Confirm(new ConfirmOptions(
            "Redefinir chave do agente",
            "Use quando o computador foi reinstalado, restaurado de backup ou clonado e não conecta mais. " +
            "O próximo agente que conectar com este ID registra a chave dele.",
            "Redefinir",
            Danger: true,
            Icon: "fa-solid fa-key"));
        if (!confirmed)
        {
            return;
        }

        var result = await DataService.ResetAgentKey(User.OrganizationID, _device.ID);
        if (!result.IsSuccess)
        {
            ToastService.ShowToast2(result.Reason, Enums.ToastType.Warning);
            return;
        }

        _device.AgentKeyHash = null;
        ToastService.ShowToast2("Chave redefinida. O agente registra uma nova ao conectar.", Enums.ToastType.Success);
    }

    private async Task DeleteLogs()
    {
        if (_device is null)
        {
            return;
        }

        if (await JsInterop.Confirm(new ConfirmOptions("Excluir logs do agente", "Os logs guardados no computador serão apagados.", "Excluir", Danger: true, Icon: "fa-solid fa-trash-can")))
        {
            await CircuitConnection.DeleteRemoteLogs(_device.ID);
            ToastService.ShowToast2("Comando de exclusão enviado.", Enums.ToastType.Info);
        }
    }

    private void GetRemoteLogs()
    {
        if (_device is null)
        {
            return;
        }

        _logLines.Clear();
        if (_device.IsOnline)
        {
            CircuitConnection.GetRemoteLogs(_device.ID);
        }
    }

    private void LoadScriptHistory()
    {
        if (_device is null)
        {
            return;
        }

        EnsureUserSet();
        _scriptResults.Clear();

        var results = User.IsAdministrator
            ? DataService.GetAllScriptResults(User.OrganizationID, _device.ID)
            : DataService.GetAllCommandResultsForUser(User.OrganizationID, UserName, _device.ID);

        foreach (var result in results.OrderByDescending(x => x.TimeStamp))
        {
            _scriptResults.Enqueue(result);
        }
    }

    private async Task HandleValidSubmit()
    {
        if (_device is null)
        {
            return;
        }

        EnsureUserSet();
        if (!_userHasAccess || !DataService.DoesUserHaveAccessToDevice(_device.ID, User))
        {
            _alertMessage = "Você não tem acesso a este dispositivo.";
            return;
        }

        if (!Permissions.ManageDevices)
        {
            _alertMessage = "Seu perfil não permite editar dispositivos.";
            return;
        }

        // Quem não é administrador só coloca o computador em grupos dos quais participa.
        if (!User.IsAdministrator &&
            !string.IsNullOrWhiteSpace(_device.DeviceGroupID) &&
            !_deviceGroups.Any(x => x.ID == _device.DeviceGroupID))
        {
            _alertMessage = "Você só pode colocar o computador em grupos dos quais participa.";
            return;
        }

        // Tags: só administradores mudam (os demais salvam com as que o computador já tem).
        var tags = _device.Tags;
        if (!User.IsAdministrator)
        {
            var stored = await DataService.GetDevice(User.OrganizationID, _device.ID);
            tags = stored.IsSuccess ? stored.Value.Tags : null;
            _device.Tags = tags;
        }

        await DataService.UpdateDevice(_device.ID, tags, _device.Alias, _device.DeviceGroupID, _device.Notes);
        await DataService.UpdateDeviceAsset(_device.ID, _device.AssetTag, _device.Location);

        _alertMessage = string.Empty;
        ToastService.ShowToast2("Detalhes do dispositivo salvos.", Enums.ToastType.Success);

        // Apelido, grupo, local e tags aparecem nas listas.
        ListState.NotifyDevicesChanged();
    }

    private string GetOsIcon()
    {
        var platform = $"{_device?.Platform} {_device?.OSDescription}".ToLowerInvariant();
        if (platform.Contains("win"))
        {
            return "fa-brands fa-windows";
        }
        if (platform.Contains("osx") || platform.Contains("mac"))
        {
            return "fa-brands fa-apple";
        }
        if (platform.Contains("linux"))
        {
            return "fa-brands fa-linux";
        }
        return "fa-solid fa-computer";
    }
}
