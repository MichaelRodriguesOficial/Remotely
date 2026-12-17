using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Remotely.Desktop.Shared.Abstractions;
using Remotely.Desktop.Shared.Services;

namespace Remotely.Desktop.Win.Services;

/// <summary>
/// A cópia do acesso pelo painel (roda como SYSTEM) grava em ProgramData quem está conectado.
/// A janela do usuário lê esses arquivos para mostrar o técnico. Só vale arquivo cujo dono é o
/// SYSTEM ou Administradores: um usuário comum não consegue forjar nem esconder um técnico.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SessionPresenceWin : ISessionPresence
{
    private const int MaxFileBytes = 64 * 1024;
    private static readonly SecurityIdentifier SystemSid = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier AdminsSid = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    private readonly ILogger<SessionPresenceWin> _logger;
    private readonly object _writeLock = new();
    private string? _myFile;

    public SessionPresenceWin(ILogger<SessionPresenceWin> logger)
    {
        _logger = logger;
    }

    private static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Remotely", "Presence");

    public void StartPublishing(IAppState appState)
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            Directory.CreateDirectory(Folder);
            _myFile = Path.Combine(Folder, $"{current.SessionId}_{current.Id}.json");

            appState.ViewerAdded += (_, _) => Publish(appState);
            appState.ViewerRemoved += (_, _) => Publish(appState);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Remove();
            Publish(appState);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not start publishing session presence.");
        }
    }

    private void Publish(IAppState appState)
    {
        if (_myFile is null)
        {
            return;
        }

        lock (_writeLock)
        {
            try
            {
                var entries = appState.Viewers.Values
                    .Where(x => !x.DisconnectRequested)
                    .Select(x => new PresenceEntry(x.Name, x.HasControl))
                    .ToArray();
                if (entries.Length == 0)
                {
                    Remove();
                    return;
                }

                var temp = _myFile + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(entries));
                File.Move(temp, _myFile, true);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not publish session presence.");
            }
        }
    }

    private void Remove()
    {
        try
        {
            if (_myFile is not null && File.Exists(_myFile))
            {
                File.Delete(_myFile);
            }
        }
        catch
        {
            // Fica para a próxima limpeza (o leitor ignora processos que já terminaram).
        }
    }

    public IReadOnlyList<PresenceEntry> ReadOthers()
    {
        try
        {
            if (!Directory.Exists(Folder))
            {
                return [];
            }

            using var current = Process.GetCurrentProcess();
            var result = new List<PresenceEntry>();
            foreach (var path in Directory.EnumerateFiles(Folder, $"{current.SessionId}_*.json"))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                var parts = name.Split('_');
                if (parts.Length != 2 || !int.TryParse(parts[1], out var pid) || pid == current.Id)
                {
                    continue;
                }
                if (!IsAlive(pid, current.SessionId) || !IsTrusted(path))
                {
                    continue;
                }

                var info = new FileInfo(path);
                if (info.Length > MaxFileBytes)
                {
                    continue;
                }

                var entries = JsonSerializer.Deserialize<PresenceEntry[]>(File.ReadAllText(path)) ?? [];
                result.AddRange(entries
                    .Where(x => !string.IsNullOrWhiteSpace(x.Name))
                    .Take(20)
                    .Select(x => x with { Name = x.Name.Length > 80 ? x.Name[..80] : x.Name }));
            }
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read session presence.");
            return [];
        }
    }

    private static bool IsAlive(int pid, int sessionId)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited &&
                process.SessionId == sessionId &&
                process.ProcessName.StartsWith("Remotely", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsTrusted(string path)
    {
        try
        {
            var owner = new FileInfo(path).GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            return owner is not null && (owner.Equals(SystemSid) || owner.Equals(AdminsSid));
        }
        catch
        {
            return false;
        }
    }
}
