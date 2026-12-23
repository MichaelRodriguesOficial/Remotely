using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Monitaris.Server.Enums;
using Monitaris.Server.Hubs;
using Monitaris.Server.Models.Messages;
using Monitaris.Server.Services;
using Monitaris.Server.Services.Stores;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Enums;

namespace Monitaris.Server.Components.Devices;

public partial class DeviceCard : AuthComponentBase
{
    private Theme _theme;

    [Parameter, EditorRequired]
    public Device Device { get; set; } = null!;

    [Parameter]
    public Monitaris.Server.Models.UserNameDisplayFormat NameFormat { get; set; } = Monitaris.Server.Models.UserNameDisplayFormat.FirstLast;

    /// <summary>Ordem dos cartões visíveis, para as setas da janela do computador.</summary>
    [Parameter]
    public IReadOnlyList<string>? Sequence { get; set; }

    /// <summary>"grid" (cartão completo), "compact" (cartão pequeno) ou "list" (uma linha).</summary>
    [Parameter]
    public string Layout { get; set; } = DeviceCardLayouts.Grid;

    /// <summary>Nome do grupo do computador (vazio quando não está em grupo).</summary>
    [Parameter]
    public string? GroupName { get; set; }

    [Inject]
    public required ISelectedCardsStore SelectedCards { get; init; }

    [Inject]
    public required IThemeProvider ThemeProvider { get; init; }

    [Inject]
    public required ICircuitConnection CircuitConnection { get; init; }

    [Inject]
    private IDeviceModalState DeviceModal { get; init; } = null!;

    [Inject]
    private IToastService ToastService { get; init; } = null!;

    [Inject]
    private IAgentUpdater AgentUpdater { get; init; } = null!;

    [Inject]
    private IDeviceListState ListState { get; init; } = null!;

    /// <summary>Clicou numa tag do cartão: a lista mostra só os computadores com essa tag.</summary>
    private void FilterByTag(string tag) => ListState.Search = tag;

    private bool IsOutdated => AgentUpdater.IsOutdated(Device.AgentVersion);

    private bool IsSelected => SelectedCards.Contains(Device.ID);

    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();
        _theme = await ThemeProvider.GetEffectiveTheme();

        await Register<DeviceStateChangedMessage, string>(
            CircuitConnection.ConnectionId,
            HandleDeviceStateChanged);
    }

    private async Task HandleDeviceStateChanged(object subscriber, DeviceStateChangedMessage message)
    {
        if (message.Device.ID != Device.ID)
        {
            return;
        }

        Device = message.Device;
        await InvokeAsync(StateHasChanged);
    }

    private void Open()
    {
        DeviceModal.Open(Device.ID, DeviceModalState.DefaultTab, Sequence);
    }

    private void OnKeyDown(KeyboardEventArgs args)
    {
        if (args.Key is "Enter" or " ")
        {
            Open();
        }
    }

    private static string FormatPercent(double fraction)
    {
        if (double.IsNaN(fraction) || double.IsInfinity(fraction))
        {
            return "—";
        }
        return $"{Math.Round(Math.Clamp(fraction, 0, 1) * 100)}%";
    }

    private static string GetMeterClass(double fraction)
    {
        return fraction switch
        {
            >= 0.9 => "crit",
            >= 0.75 => "warn",
            _ => string.Empty
        };
    }

    private static string GetMeterWidth(double fraction)
    {
        if (double.IsNaN(fraction) || double.IsInfinity(fraction))
        {
            return "0%";
        }
        var percent = Math.Round(Math.Clamp(fraction, 0, 1) * 100, 1);
        return $"{percent.ToString(System.Globalization.CultureInfo.InvariantCulture)}%";
    }

    private string GetLastSeen()
    {
        if (Device.LastOnline == default)
        {
            return "nunca conectou";
        }

        var elapsed = DateTimeOffset.Now - Device.LastOnline;
        return elapsed.TotalMinutes switch
        {
            < 1 => "visto agora",
            < 60 => $"visto há {(int)elapsed.TotalMinutes} min",
            < 60 * 24 => $"visto há {(int)elapsed.TotalHours} h",
            < 60 * 24 * 30 => $"visto há {(int)elapsed.TotalDays} d",
            _ => $"visto em {Device.LastOnline.ToLocalTime():dd/MM/yyyy}"
        };
    }

    private string GetOsClass()
    {
        var platform = $"{Device.Platform} {Device.OSDescription}".ToLowerInvariant();
        if (platform.Contains("win"))
        {
            return "windows";
        }
        if (platform.Contains("osx") || platform.Contains("mac") || platform.Contains("darwin"))
        {
            return "apple";
        }
        if (platform.Contains("linux") || platform.Contains("ubuntu") || platform.Contains("debian"))
        {
            return "linux";
        }
        return string.Empty;
    }

    private string GetOsIcon()
    {
        return GetOsClass() switch
        {
            "windows" => "fa-brands fa-windows",
            "apple" => "fa-brands fa-apple",
            "linux" => "fa-brands fa-linux",
            _ => "fa-solid fa-computer"
        };
    }

    private string GetSubtitle()
    {
        if (!string.IsNullOrWhiteSpace(Device.Alias))
        {
            return Device.Alias;
        }
        return DeviceDisplay.GetOperatingSystem(Device).Name;
    }

    private void ToggleIsSelected(ChangeEventArgs args)
    {
        if (args.Value is not bool isSelected)
        {
            return;
        }

        if (isSelected)
        {
            SelectedCards.Add(Device.ID);
        }
        else
        {
            SelectedCards.Remove(Device.ID);
        }

        SelectedCards.InvokeSelectionsChanged();
    }

    private async Task UpdateAgent()
    {
        var sent = await CircuitConnection.UpdateAgents([Device.ID]);
        ToastService.ShowToast2(
            sent > 0
                ? $"Atualizando o agente de {Device.DeviceName}. O computador fica offline por cerca de um minuto e volta na versão nova."
                : $"{Device.DeviceName} está offline: o agente atualiza sozinho quando conectar.",
            sent > 0 ? ToastType.Success : ToastType.Warning);
    }
}
