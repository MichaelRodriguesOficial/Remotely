using Monitaris.Shared.Primitives;
using Monitaris.Shared.Utilities;

namespace Monitaris.Shared.Services;
public static class FileLoggerDefaults
{
    private static readonly SemaphoreSlim _logLock = new(1, 1);

    private static string? _resolvedLogsFolder;

    /// <summary>
    /// Pasta dos logs. O agente (root/SYSTEM) usa a pasta do sistema; o app de suporte rodando como
    /// usuário comum (Apenas executar) não tem permissão nela e cai na pasta do próprio usuário.
    /// </summary>
    public static string LogsFolderPath => _resolvedLogsFolder ??= ResolveLogsFolder();

    private static string ResolveLogsFolder()
    {
        var systemPath = SystemLogsFolderPath;
        if (CanWrite(systemPath))
        {
            return systemPath;
        }

        string userBase;
        if (OperatingSystem.IsWindows())
        {
            userBase = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Monitaris");
        }
        else
        {
            var state = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
            userBase = string.IsNullOrWhiteSpace(state)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state", "monitaris")
                : Path.Combine(state, "monitaris");
        }

        var userPath = Path.Combine(userBase, EnvironmentHelper.IsDebug ? "Logs_Debug" : "Logs");
        return CanWrite(userPath) ? userPath : Path.Combine(Path.GetTempPath(), "monitaris-logs-" + Environment.UserName);
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".write-test-{Environment.ProcessId}");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string SystemLogsFolderPath
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                var logsPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "Monitaris",
                    "Logs");

                if (EnvironmentHelper.IsDebug)
                {
                    logsPath += "_Debug";
                }
                return logsPath;
            }

            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                if (EnvironmentHelper.IsDebug)
                {
                    return "/var/log/monitaris_debug";
                }
                return "/var/log/monitaris";
            }

            throw new PlatformNotSupportedException();
        }
    }

    public static async Task<IDisposable> AcquireLock(CancellationToken cancellationToken = default)
    {
        await _logLock.WaitAsync(cancellationToken);
        return new CallbackDisposable(() => _logLock.Release());
    }

    public static string GetLogPath(string componentName) => 
        Path.Combine(LogsFolderPath, componentName, $"LogFile_{DateTime.Now:yyyy-MM-dd}.log");

}
