using Monitaris.Shared.Entities;
using Monitaris.Shared.Utilities;

namespace Monitaris.Server.Services;

/// <summary>
/// Cadastro de tags da organização do usuário logado, guardado no circuito (cor e descrição de cada
/// tag para os chips). Recarrega sozinho quando alguém muda o cadastro.
/// </summary>
public interface ITagCatalog
{
    IReadOnlyList<OrganizationTag> Tags { get; }

    /// <summary>Carrega o cadastro (só na primeira vez ou depois de uma mudança).</summary>
    Task EnsureLoaded();

    /// <summary>Cor do cadastro; sem cadastro, a cor fixa calculada pelo nome.</summary>
    int ColorOf(string tag);

    string? DescriptionOf(string tag);

    /// <summary>Avisa que o cadastro mudou (todos os circuitos recarregam na próxima leitura).</summary>
    void NotifyChanged();
}

public class TagCatalog(IAuthService authService, IDataService dataService) : ITagCatalog
{
    private static int _globalVersion;
    private int _loadedVersion = -1;
    private Task? _loading;
    private Dictionary<string, OrganizationTag> _byName = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<OrganizationTag> Tags { get; private set; } = [];

    public Task EnsureLoaded()
    {
        var version = Volatile.Read(ref _globalVersion);
        if (_loadedVersion == version)
        {
            return Task.CompletedTask;
        }
        if (_loading is { IsCompleted: false })
        {
            return _loading;
        }
        return _loading = Load(version);
    }

    private async Task Load(int version)
    {
        try
        {
            var user = await authService.GetUser();
            if (!user.IsSuccess || string.IsNullOrEmpty(user.Value.OrganizationID))
            {
                return;
            }
            var tags = await dataService.GetOrganizationTags(user.Value.OrganizationID);
            Tags = tags;
            _byName = tags
                .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            _loadedVersion = version;
        }
        catch
        {
            // Sem cadastro os chips usam a cor calculada pelo nome.
        }
    }

    public int ColorOf(string tag) =>
        _byName.TryGetValue(tag, out var item) ? Math.Clamp(item.Color, 0, 7) : DeviceTags.ColorIndex(tag);

    public string? DescriptionOf(string tag) =>
        _byName.TryGetValue(tag, out var item) ? item.Description : null;

    public void NotifyChanged()
    {
        Interlocked.Increment(ref _globalVersion);
    }
}
