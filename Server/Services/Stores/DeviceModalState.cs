namespace Monitaris.Server.Services.Stores;

/// <summary>
/// Janela do computador aberta por cima da lista (modo Cartões, Inventário ou Diagnóstico).
/// Guarda a ordem da lista de onde veio para as setas "anterior" e "próximo".
/// </summary>
public interface IDeviceModalState
{
    event EventHandler? Changed;

    string? DeviceId { get; }
    string Tab { get; }
    bool HasPrevious { get; }
    bool HasNext { get; }

    /// <summary>Posição na lista ("3 de 40"), ou vazio se abriu sozinho.</summary>
    string Position { get; }

    void Open(string deviceId, string? tab = null, IReadOnlyList<string>? sequence = null);
    void SetTab(string tab);
    void Previous();
    void Next();
    void Close();
}

public class DeviceModalState : IDeviceModalState
{
    public const string DefaultTab = "summary";

    private IReadOnlyList<string> _sequence = [];

    public event EventHandler? Changed;

    public string? DeviceId { get; private set; }
    public string Tab { get; private set; } = DefaultTab;

    private int Index => DeviceId is null ? -1 : IndexOf(DeviceId);

    public bool HasPrevious => Index > 0;
    public bool HasNext => Index >= 0 && Index < _sequence.Count - 1;
    public string Position => Index >= 0 && _sequence.Count > 1 ? $"{Index + 1} de {_sequence.Count}" : string.Empty;

    public void Open(string deviceId, string? tab = null, IReadOnlyList<string>? sequence = null)
    {
        DeviceId = deviceId;
        Tab = string.IsNullOrWhiteSpace(tab) ? DefaultTab : tab;
        _sequence = sequence ?? [];
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetTab(string tab)
    {
        Tab = string.IsNullOrWhiteSpace(tab) ? DefaultTab : tab;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Previous() => Move(-1);

    public void Next() => Move(1);

    public void Close()
    {
        DeviceId = null;
        _sequence = [];
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Move(int delta)
    {
        var index = Index + delta;
        if (index < 0 || index >= _sequence.Count)
        {
            return;
        }

        // Mantém a aba: quem está olhando Processos passa ao Processos do próximo.
        DeviceId = _sequence[index];
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private int IndexOf(string deviceId)
    {
        for (var i = 0; i < _sequence.Count; i++)
        {
            if (_sequence[i] == deviceId)
            {
                return i;
            }
        }
        return -1;
    }
}
