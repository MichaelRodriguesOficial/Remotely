using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Monitaris.Desktop.Shared.Abstractions;
using Monitaris.Desktop.Shared.Services;

namespace Monitaris.Desktop.Win.Services;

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
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Monitaris", "Presence");

    private sealed record PresenceFile(long Updated, PresenceEntry[] Viewers);

    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(15);

    public void StartPublishing(IAppState appState)
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            PrepareFolder();
            _myFile = Path.Combine(Folder, $"{current.SessionId}_{current.Id}.json");

            appState.ViewerAdded += (_, _) => Publish(appState);
            appState.ViewerRemoved += (_, _) => Publish(appState);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Remove();
            Publish(appState);

            // Renova a cada 3 segundos: se esta cópia for encerrada à força, o arquivo vence sozinho.
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    await Task.Delay(TimeSpan.FromSeconds(3));
                    Publish(appState);
                }
            });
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
                File.WriteAllText(temp, JsonSerializer.Serialize(new PresenceFile(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), entries)));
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
            if (!Directory.Exists(Folder) || !IsTrustedOwner(new DirectoryInfo(Folder).GetAccessControl()))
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

                var file = JsonSerializer.Deserialize<PresenceFile>(File.ReadAllText(path));
                if (file?.Viewers is null ||
                    DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(file.Updated) > MaxAge)
                {
                    continue;
                }
                result.AddRange(file.Viewers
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
            // Sem HasExited: um usuário comum não consegue abrir um processo do SYSTEM, e o
            // GetProcessById já falha se o processo terminou. Nome e sessão vêm da lista do sistema.
            using var process = Process.GetProcessById(pid);
            return process.SessionId == sessionId &&
                process.ProcessName.StartsWith("Monitaris", StringComparison.OrdinalIgnoreCase);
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
            return IsTrustedOwner(new FileInfo(path).GetAccessControl());
        }
        catch
        {
            return false;
        }
    }

    private static bool IsTrustedOwner(FileSystemSecurity security)
    {
        var owner = security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        return owner is not null && (owner.Equals(SystemSid) || owner.Equals(AdminsSid));
    }

    /// <summary>
    /// Pasta só do SYSTEM e dos Administradores (usuários só leem). Se alguém criou a pasta antes,
    /// ela é apagada e recriada com essas permissões.
    /// </summary>
    private static void PrepareFolder()
    {
        var folder = new DirectoryInfo(Folder);
        if (folder.Exists && !IsTrustedOwner(folder.GetAccessControl()))
        {
            folder.Delete(true);
            folder.Refresh();
        }

        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        security.SetOwner(SystemSid);
        var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(SystemSid, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(AdminsSid, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
            FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));

        if (!folder.Exists)
        {
            folder.Parent?.Create();
            folder.Create(security);
        }
        else
        {
            folder.SetAccessControl(security);
        }
    }
}
