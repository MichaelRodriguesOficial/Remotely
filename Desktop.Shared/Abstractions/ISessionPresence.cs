using Monitaris.Desktop.Shared.Services;

namespace Monitaris.Desktop.Shared.Abstractions;

/// <summary>Técnico conectado por outra cópia do app neste computador (ex.: acesso pelo painel).</summary>
public sealed record PresenceEntry(string Name, bool HasControl);

/// <summary>
/// O acesso pelo painel roda numa cópia do app separada da janela que o usuário abriu. Esta ponte
/// deixa a janela do usuário mostrar quem está conectado pelas outras cópias.
/// </summary>
public interface ISessionPresence
{
    /// <summary>Publica os técnicos desta cópia (chamado pela cópia do acesso pelo painel).</summary>
    void StartPublishing(IAppState appState);

    /// <summary>Técnicos conectados pelas outras cópias nesta mesma sessão do Windows.</summary>
    IReadOnlyList<PresenceEntry> ReadOthers();
}

public sealed class UnsupportedSessionPresence : ISessionPresence
{
    public void StartPublishing(IAppState appState) { }

    public IReadOnlyList<PresenceEntry> ReadOthers() => [];
}
