namespace Monitaris.Server.Services.Stores;

/// <summary>
/// Filtros comuns da tela Dispositivos, iguais nos modos Cartões, Inventário e Diagnóstico.
/// Um por aba do navegador (circuito): trocar de modo mantém a busca, o grupo e o status.
/// </summary>
public interface IDeviceListState
{
    /// <summary>Valor de <see cref="GroupId"/> para os computadores sem grupo.</summary>
    const string NoGroup = "__none";

    event EventHandler? Changed;

    /// <summary>Algum computador entrou, saiu ou foi removido: as listas devem recarregar.</summary>
    event EventHandler? DevicesChanged;

    string Search { get; set; }

    /// <summary>Vazio = todos os grupos; <see cref="NoGroup"/> = sem grupo; senão o ID do grupo.</summary>
    string GroupId { get; set; }

    /// <summary>Vazio = todos; "online" ou "offline".</summary>
    string Status { get; set; }

    bool MatchesGroup(string? deviceGroupId);
    bool MatchesStatus(bool isOnline);
    void NotifyDevicesChanged();
}

public class DeviceListState : IDeviceListState
{
    private string _search = string.Empty;
    private string _groupId = string.Empty;
    private string _status = string.Empty;

    public event EventHandler? Changed;
    public event EventHandler? DevicesChanged;

    public string Search
    {
        get => _search;
        set => Set(ref _search, value ?? string.Empty);
    }

    public string GroupId
    {
        get => _groupId;
        set => Set(ref _groupId, value ?? string.Empty);
    }

    public string Status
    {
        get => _status;
        set => Set(ref _status, value ?? string.Empty);
    }

    public bool MatchesGroup(string? deviceGroupId) => _groupId switch
    {
        "" => true,
        IDeviceListState.NoGroup => string.IsNullOrWhiteSpace(deviceGroupId),
        _ => _groupId == deviceGroupId
    };

    public bool MatchesStatus(bool isOnline) => _status switch
    {
        "online" => isOnline,
        "offline" => !isOnline,
        _ => true
    };

    public void NotifyDevicesChanged() => DevicesChanged?.Invoke(this, EventArgs.Empty);

    private void Set(ref string field, string value)
    {
        if (field == value)
        {
            return;
        }
        field = value;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
