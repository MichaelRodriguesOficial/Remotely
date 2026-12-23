using Monitaris.Shared.Models;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Monitaris.Agent.Services.SystemTools;

/// <summary>Aba Processos: lista os processos com CPU medida na hora e encerra o escolhido.</summary>
public static class ProcessManager
{
    /// <summary>Processos que derrubam o Windows (tela azul) ou a sessão se forem encerrados.</summary>
    private static readonly HashSet<string> _criticalWindows = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Memory Compression", "Secure System",
        "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "fontdrvhost", "dwm"
    };

    private static readonly ConcurrentDictionary<string, string> _accountNames = new();

    public static async Task<DeviceProcessList> List(int cpuSampleMilliseconds, CancellationToken cancellationToken)
    {
        var sample = Math.Clamp(cpuSampleMilliseconds, 200, 3000);

        var first = Snapshot();
        var stopwatch = Stopwatch.StartNew();
        await Task.Delay(sample, cancellationToken);
        var second = Snapshot();
        var elapsed = stopwatch.Elapsed;

        var processorCount = Environment.ProcessorCount;
        var linuxUsers = OperatingSystem.IsLinux() ? ReadPasswd() : null;
        var result = new DeviceProcessList
        {
            ProcessorCount = processorCount,
            TotalMemoryBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes
        };

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var id = process.Id;
                    var cpu = 0d;
                    if (first.TryGetValue(id, out var before) &&
                        second.TryGetValue(id, out var after) &&
                        after >= before)
                    {
                        cpu = (after - before).TotalMilliseconds / (elapsed.TotalMilliseconds * processorCount) * 100;
                    }

                    var info = new DeviceProcessInfo
                    {
                        Id = id,
                        Name = process.ProcessName,
                        CpuPercent = Math.Round(Math.Clamp(cpu, 0, 100), 1),
                        MemoryBytes = SafeGet(() => process.WorkingSet64),
                        StartTime = SafeGet<DateTimeOffset?>(() => process.StartTime),
                        SessionId = OperatingSystem.IsWindows() ? SafeGet(() => process.SessionId) : 0
                    };

                    if (OperatingSystem.IsWindows())
                    {
                        (info.UserName, info.Path) = WindowsOwnerAndPath(id);
                    }
                    else if (OperatingSystem.IsLinux())
                    {
                        info.UserName = LinuxOwner(id, linuxUsers!);
                        info.Path = SafeGet<string?>(() => new FileInfo($"/proc/{id}/exe").LinkTarget);
                    }
                    else
                    {
                        info.Path = SafeGet<string?>(() => process.MainModule?.FileName);
                    }

                    info.Protected = IsProtected(id, info.Name);
                    result.Processes.Add(info);
                }
                catch (InvalidOperationException)
                {
                    // O processo terminou durante a leitura.
                }
            }
        }

        return result;
    }

    public static DeviceCommandResult Kill(int processId, string expectedName, bool entireTree)
    {
        Process process;
        try
        {
            process = Process.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
            return DeviceCommandResult.Ok("O processo já tinha terminado.");
        }

        using (process)
        {
            string name;
            try
            {
                name = process.ProcessName;
            }
            catch (InvalidOperationException)
            {
                return DeviceCommandResult.Ok("O processo já tinha terminado.");
            }

            if (!string.Equals(name, expectedName, StringComparison.OrdinalIgnoreCase))
            {
                return DeviceCommandResult.Fail($"O processo {processId} agora é \"{name}\". Atualize a lista e tente de novo.");
            }

            if (IsProtected(processId, name))
            {
                return DeviceCommandResult.Fail($"\"{name}\" é essencial para o sistema ou para o agente e não pode ser encerrado por aqui.");
            }

            try
            {
                process.Kill(entireTree);
                process.WaitForExit(10_000);
                return process.HasExited
                    ? DeviceCommandResult.Ok($"\"{name}\" ({processId}) encerrado.")
                    : DeviceCommandResult.Fail($"Pedido enviado, mas \"{name}\" ainda não terminou.");
            }
            catch (Exception ex)
            {
                return DeviceCommandResult.Fail($"Não foi possível encerrar \"{name}\": {ex.Message}");
            }
        }
    }

    private static bool IsProtected(int processId, string name)
    {
        if (processId <= 4 || processId == Environment.ProcessId)
        {
            return true;
        }

        if (OperatingSystem.IsWindows())
        {
            return _criticalWindows.Contains(name);
        }

        // Linux/macOS: init (1) e as threads do kernel (pai 2 no Linux).
        return processId == 1 || (OperatingSystem.IsLinux() && LinuxParentId(processId) == 2);
    }

    private static Dictionary<int, TimeSpan> Snapshot()
    {
        var times = new Dictionary<int, TimeSpan>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    times[process.Id] = process.TotalProcessorTime;
                }
                catch
                {
                    // Sem acesso ou já terminou: fica sem CPU.
                }
            }
        }
        return times;
    }

    private static T SafeGet<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch
        {
            return default!;
        }
    }

    // ----- Linux -----

    private static Dictionary<string, string> ReadPasswd()
    {
        var users = new Dictionary<string, string>();
        try
        {
            foreach (var line in File.ReadLines("/etc/passwd"))
            {
                var parts = line.Split(':');
                if (parts.Length > 2)
                {
                    users.TryAdd(parts[2], parts[0]);
                }
            }
        }
        catch
        {
            // Sem /etc/passwd: mostra o número do usuário.
        }
        return users;
    }

    private static string? LinuxOwner(int processId, Dictionary<string, string> users)
    {
        var uid = ReadStatusField(processId, "Uid:")?.Split('\t', ' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return uid is null ? null : users.GetValueOrDefault(uid, uid);
    }

    private static int LinuxParentId(int processId) =>
        int.TryParse(ReadStatusField(processId, "PPid:")?.Trim(), out var parent) ? parent : -1;

    private static string? ReadStatusField(int processId, string field)
    {
        try
        {
            return File.ReadLines($"/proc/{processId}/status")
                .FirstOrDefault(x => x.StartsWith(field, StringComparison.Ordinal))?[field.Length..];
        }
        catch
        {
            return null;
        }
    }

    // ----- Windows -----

    [SupportedOSPlatform("windows")]
    private static (string? Owner, string? Path) WindowsOwnerAndPath(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == nint.Zero)
        {
            return (null, null);
        }

        try
        {
            string? path = null;
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            if (QueryFullProcessImageName(handle, 0, buffer, ref size))
            {
                path = buffer.ToString(0, size);
            }

            return (WindowsOwner(handle), path);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [SupportedOSPlatform("windows")]
    private static string? WindowsOwner(nint processHandle)
    {
        if (!OpenProcessToken(processHandle, TokenQuery, out var token))
        {
            return null;
        }

        try
        {
            GetTokenInformation(token, TokenUserClass, nint.Zero, 0, out var length);
            if (length == 0)
            {
                return null;
            }

            var buffer = Marshal.AllocHGlobal(length);
            try
            {
                if (!GetTokenInformation(token, TokenUserClass, buffer, length, out _))
                {
                    return null;
                }

                // TOKEN_USER começa com SID_AND_ATTRIBUTES, cujo primeiro campo é o ponteiro do SID.
                var sid = new SecurityIdentifier(Marshal.ReadIntPtr(buffer));
                return _accountNames.GetOrAdd(sid.Value, _ =>
                {
                    try
                    {
                        return sid.Translate(typeof(NTAccount)).Value;
                    }
                    catch
                    {
                        return sid.Value;
                    }
                });
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            CloseHandle(token);
        }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenUserClass = 1;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder exeName, ref int size);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(nint processHandle, uint desiredAccess, out nint tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(nint tokenHandle, int tokenInformationClass, nint tokenInformation, int tokenInformationLength, out int returnLength);
}
