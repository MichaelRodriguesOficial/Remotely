using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Monitaris.Server.Enums;
using Monitaris.Server.Hubs;
using Monitaris.Server.Models.Messages;
using Monitaris.Server.Services;
using Monitaris.Server.Services.Stores;
using Monitaris.Shared.Attributes;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Utilities;
using System.Collections;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace Monitaris.Server.Components.Devices;

/// <summary>Modo Cartões da tela Dispositivos. Busca, grupo, status e seleção vêm do estado comum aos três modos.</summary>
[Authorize]
public partial class DevicesFrame : AuthComponentBase
{
    private readonly string _refreshDebounceKey = Guid.NewGuid().ToString();
    private readonly List<Device> _allDevices = new();
    private readonly SemaphoreSlim _devicesLock = new(1,1);
    private readonly List<Device> _filteredDevices = new();

    /// <summary>Formato do nome do usuário nos cartões (definido na configuração do servidor).</summary>
    public Monitaris.Server.Models.UserNameDisplayFormat NameFormat { get; private set; }
    private readonly List<Device> _prependedDevices = new();
    private Dictionary<string, string> _groupNames = new();
    private readonly List<PropertyInfo> _sortableProperties = new();
    private int _currentPage = 1;
    private int _devicesPerPage = 25;
    private string _layout = DeviceCardLayouts.Grid;
    private string _lastFilterState = string.Empty;
    private string _selectedSortProperty = "DeviceName";
    private ListSortDirection _sortDirection;

    [Inject]
    private ISelectedCardsStore CardStore { get; init; } = null!;

    [Inject]
    private ICircuitConnection CircuitConnection { get; init; } = null!;

    private string CurrentFilterState
    {
        get
        {
            return
                $"{ListState.Search}|" +
                $"{ListState.GroupId}|" +
                $"{ListState.Status}|" +
                $"{_selectedSortProperty}|" +
                $"{_sortDirection}|" +
                $"{_currentPage}|" +
                $"{_devicesPerPage}|";
        }
    }
    [Inject]
    private IDataService DataService { get; init; } = null!;

    private Device[] DisplayedDevices => GetDisplayedDevices();

    [Inject]
    private ILogger<DevicesFrame> Logger { get; init; } = null!;

    [Inject]
    private IDeviceListState ListState { get; init; } = null!;

    private IReadOnlyList<string> FilteredIds => _filteredDevices.Select(x => x.ID).ToList();

    [Inject]
    private IToastService ToastService { get; init; } = null!;

    private int OnlineCount => _allDevices.Count(x => x.IsOnline);

    private int SelectedCount => CardStore.SelectedDevices.Count();

    private int TotalPages => (int)Math.Max(1, Math.Ceiling((decimal)_filteredDevices.Count / _devicesPerPage));

    private async Task SetLayout(string layout)
    {
        _layout = DeviceCardLayouts.Normalize(layout);
        if (User is null)
        {
            return;
        }
        User.UserOptions ??= new Monitaris.Shared.Models.MonitarisUserOptions();
        User.UserOptions.DeviceCardLayout = _layout == DeviceCardLayouts.Grid ? null : _layout;
        await DataService.UpdateUserOptions($"{User.UserName}", User.UserOptions);
    }

    public async Task Refresh()
    {
        _lastFilterState = string.Empty;
        await LoadDevices();
        await InvokeAsync(StateHasChanged);
    }

    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();

        EnsureUserSet();
        _layout = DeviceCardLayouts.Normalize(User.UserOptions?.DeviceCardLayout);

        await Register<DeviceStateChangedMessage, string>(
            CircuitConnection.ConnectionId,
            HandleDeviceStateChangedMessage);

        NameFormat = (await DataService.GetSettings()).UserNameDisplayFormat;

        CardStore.SelectedDevicesChanged += HandleSelectedDevicesChanged;
        _registrations.Enqueue(new Subscription(() => CardStore.SelectedDevicesChanged -= HandleSelectedDevicesChanged));

        ListState.Changed += HandleFiltersChanged;
        _registrations.Enqueue(new Subscription(() => ListState.Changed -= HandleFiltersChanged));

        ListState.DevicesChanged += HandleDevicesChanged;
        _registrations.Enqueue(new Subscription(() => ListState.DevicesChanged -= HandleDevicesChanged));

        var sortableProperties = typeof(Device)
            .GetProperties()
            .Where(x => x.CustomAttributes.Any(x => x.AttributeType == typeof(SortableAttribute)));

        _sortableProperties.AddRange(sortableProperties);

        await LoadDevices();
    }

    private void FilterAndSortDevices()
    {
        _filteredDevices.Clear();
        _prependedDevices.Clear();

        foreach (var device in _allDevices)
        {
            if (CardStore.SelectedDevices.Contains(device.ID))
            {
                _prependedDevices.Add(device);
            }

            if (ListState.MatchesStatus(device.IsOnline) &&
                ListState.MatchesGroup(device.DeviceGroupID) &&
                DeviceSearch.Matches(device, ListState.Search))
            {
                _filteredDevices.Add(device);
            }
        }

        if (!string.IsNullOrWhiteSpace(_selectedSortProperty))
        {
            var direction = _sortDirection == ListSortDirection.Ascending ? 1 : -1;
            _filteredDevices.Sort((a, b) =>
            {
                if (a.IsOnline != b.IsOnline)
                {
                    return b.IsOnline.CompareTo(a.IsOnline);
                }

                var propInfo = _sortableProperties.Find(x => x.Name == _selectedSortProperty);

                var valueA = propInfo?.GetValue(a);
                var valueB = propInfo?.GetValue(b);

                return Comparer.Default.Compare(valueA, valueB) * direction;
            });
        }
    }

    private Device[] GetDisplayedDevices()
    {
        _devicesLock.Wait();
        try
        {
            if (CurrentFilterState != _lastFilterState)
            {
                _lastFilterState = CurrentFilterState;
                FilterAndSortDevices();
            }

            var skipCount = (_currentPage - 1) * _devicesPerPage;
            var devicesForPage = _filteredDevices
                .Except(_prependedDevices)
                .Skip(skipCount)
                .Take(_devicesPerPage);

            return _prependedDevices.Concat(devicesForPage).ToArray();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error while filtering devices.");
            ToastService.ShowToast2("Falha ao filtrar os dispositivos", ToastType.Error);
            return Array.Empty<Device>();
        }
        finally
        {
            _devicesLock.Release();
        }
    }
    private string GetDisplayName(PropertyInfo propInfo)
    {
        return propInfo.GetCustomAttribute<DisplayAttribute>()?.Name ?? propInfo.Name;
    }

    private string GetSortIcon()
    {
        return _sortDirection == ListSortDirection.Ascending
            ? "fa-arrow-down-a-z"
            : "fa-arrow-down-z-a";
    }

    private async Task HandleDeviceStateChangedMessage(object subscriber, DeviceStateChangedMessage message)
    {
        await _devicesLock.WaitAsync();

        try
        {
            var device = message.Device;

            var collections = new[] { _allDevices, _filteredDevices };

            foreach (var collection in collections)
            {
                var index = collection.FindIndex(x => x.ID == device.ID);
                if (index > -1)
                {
                    collection[index] = device;
                }
                else
                {
                    collection.Add(device);
                }
            }

            // Chave por instância: cada aba do painel tem a sua própria espera.
            Debouncer.Debounce(
                   TimeSpan.FromSeconds(2),
                   async () =>
                   {
                       await InvokeAsync(StateHasChanged);
                   },
                   _refreshDebounceKey);
        }
        finally
        {
            _devicesLock.Release();
        }
    }

    private void HandleFiltersChanged(object? sender, EventArgs e)
    {
        _currentPage = 1;
        _ = InvokeAsync(StateHasChanged);
    }

    private void HandleDevicesChanged(object? sender, EventArgs e) => _ = InvokeAsync(async () =>
    {
        await Refresh();
        ToastService.ShowToast2("Dispositivos atualizados.", ToastType.Info);
    });

    private async Task LoadDevices()
    {
        EnsureUserSet();

        await _devicesLock.WaitAsync();
        try
        {
            _allDevices.Clear();

            var devices = DataService.GetDevicesForUser(UserName)
                .OrderByDescending(x => x.IsOnline)
                .ToList();
            _groupNames = DataService.GetDeviceGroups(UserName)
                .GroupBy(x => x.ID)
                .ToDictionary(x => x.Key, x => x.First().Name);

            _allDevices.AddRange(devices);
        }
        finally
        {
            _devicesLock.Release();
        }
    }
    private string? GetGroupName(string? groupId) =>
        !string.IsNullOrWhiteSpace(groupId) && _groupNames.TryGetValue(groupId, out var name) ? name : null;

    private void PageDown()
    {
        if (_currentPage > 1)
        {
            _currentPage--;
        }
    }

    private void PageUp()
    {
        if (_currentPage < TotalPages)
        {
            _currentPage++;
        }
    }

    private void HandleSelectedDevicesChanged(object? sender, EventArgs e)
    {
        _ = InvokeAsync(StateHasChanged);
    }

    private sealed class Subscription(Action unsubscribe) : IDisposable
    {
        public void Dispose() => unsubscribe();
    }

    private void ToggleSortDirection()
    {
        if (_sortDirection == ListSortDirection.Ascending)
        {
            _sortDirection = ListSortDirection.Descending;
        }
        else
        {
            _sortDirection = ListSortDirection.Ascending;
        }
    }
}
