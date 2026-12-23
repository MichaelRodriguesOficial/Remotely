namespace Monitaris.Server.Services.Stores;

public interface ISelectedCardsStore
{
    event EventHandler? SelectedDevicesChanged;
    IEnumerable<string> SelectedDevices { get; }
    bool Add(string deviceId);
    bool Contains(string deviceId);

    bool Remove(string deviceId);
    void Clear();
    void InvokeSelectionsChanged();
}

public class SelectedCardsStore : ISelectedCardsStore
{
    private readonly object _lock = new();
    private readonly HashSet<string> _selectedDevices = new();

    public IEnumerable<string> SelectedDevices
    {
        get
        {
            lock (_lock)
            {
                return _selectedDevices.ToArray();
            }
        }
    }

    public event EventHandler? SelectedDevicesChanged;

    public bool Add(string deviceId)
    {
        lock (_lock)
        {
            return _selectedDevices.Add(deviceId);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _selectedDevices.Clear();
        }
    }

    public bool Contains(string deviceId)
    {
        lock ( _lock)
        {
              return _selectedDevices.Contains(deviceId);
        }
    }

    public void InvokeSelectionsChanged()
    {
        SelectedDevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool Remove(string deviceId)
    {
        lock (_lock)
        {
            return _selectedDevices.Remove(deviceId);
        }
    }
}
/// <summary>
/// Seleção de computadores vista como um conjunto (Contains, Add, Remove, Count), gravada no
/// <see cref="ISelectedCardsStore"/> do circuito: a mesma nos modos Cartões, Inventário e Diagnóstico.
/// </summary>
public sealed class DeviceSelection(ISelectedCardsStore store) : IEnumerable<string>
{
    public int Count => store.SelectedDevices.Count();

    public bool Contains(string deviceId) => store.Contains(deviceId);

    public void Add(string deviceId)
    {
        if (store.Add(deviceId))
        {
            store.InvokeSelectionsChanged();
        }
    }

    public void Remove(string deviceId)
    {
        if (store.Remove(deviceId))
        {
            store.InvokeSelectionsChanged();
        }
    }

    public void AddRange(IEnumerable<string> deviceIds)
    {
        var changed = false;
        foreach (var deviceId in deviceIds)
        {
            changed |= store.Add(deviceId);
        }
        if (changed)
        {
            store.InvokeSelectionsChanged();
        }
    }

    public void Clear()
    {
        store.Clear();
        store.InvokeSelectionsChanged();
    }

    public IEnumerator<string> GetEnumerator() => store.SelectedDevices.AsEnumerable().GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
