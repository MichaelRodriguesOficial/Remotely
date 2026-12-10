using Microsoft.EntityFrameworkCore;
using Remotely.Server.Data;
using Remotely.Shared.Utilities;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Remotely.Server.Services;

/// <summary>Uma leitura dos recursos do servidor.</summary>
public sealed record ServerResourceSample(
    DateTimeOffset Time,
    double ProcessCpuPercent,
    double ProcessMemoryMb,
    double? SystemMemoryPercent,
    int OnlineDevices,
    int ConnectedUsers);

/// <summary>Dados fixos (ou quase) do servidor, para a visão geral da configuração.</summary>
public sealed record ServerInfo(
    string MachineName,
    string OperatingSystem,
    string Architecture,
    string Runtime,
    string AppVersion,
    int ProcessorCount,
    DateTimeOffset StartedAt,
    string DbProvider,
    long? DbSizeBytes,
    double? SystemMemoryTotalMb,
    string? DataDrive,
    long? DiskTotalBytes,
    long? DiskFreeBytes,
    string TimeZone,
    string Environment,
    long GcHeapBytes,
    int ThreadCount);

public interface IServerResources
{
    /// <summary>Leituras dos últimos 30 minutos (uma a cada 10 s), da mais antiga para a mais nova.</summary>
    IReadOnlyList<ServerResourceSample> History { get; }

    ServerResourceSample? Latest { get; }

    Task<ServerInfo> GetInfo();
}

/// <summary>
/// Lê CPU e memória do processo (e a memória total da máquina quando dá) a cada 10 segundos e guarda
/// meia hora de histórico em memória, para os gráficos da Configuração do servidor.
/// </summary>
public sealed class ServerResources : BackgroundService, IServerResources
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    private const int MaxSamples = 180;

    private readonly object _lock = new();
    private readonly LinkedList<ServerResourceSample> _samples = new();
    private readonly IServiceProvider _services;
    private readonly IConfiguration _configuration;
    private readonly IWebHostEnvironment _hostEnv;
    private readonly ILogger<ServerResources> _logger;
    private TimeSpan _lastCpu;
    private DateTimeOffset _lastTime;

    public ServerResources(IServiceProvider services, IConfiguration configuration, IWebHostEnvironment hostEnv, ILogger<ServerResources> logger)
    {
        _services = services;
        _configuration = configuration;
        _hostEnv = hostEnv;
        _logger = logger;
    }

    public IReadOnlyList<ServerResourceSample> History
    {
        get
        {
            lock (_lock)
            {
                return _samples.ToList();
            }
        }
    }

    public ServerResourceSample? Latest
    {
        get
        {
            lock (_lock)
            {
                return _samples.Last?.Value;
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var process = Process.GetCurrentProcess();
        _lastCpu = process.TotalProcessorTime;
        _lastTime = DateTimeOffset.Now;

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                Take(process);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Falha ao ler os recursos do servidor.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private void Take(Process process)
    {
        process.Refresh();
        var now = DateTimeOffset.Now;
        var cpu = process.TotalProcessorTime;
        var elapsed = (now - _lastTime).TotalMilliseconds;
        var cpuPercent = elapsed <= 0
            ? 0
            : (cpu - _lastCpu).TotalMilliseconds / (elapsed * Environment.ProcessorCount) * 100;
        _lastCpu = cpu;
        _lastTime = now;

        var memory = SystemMemory();
        var online = 0;
        var users = 0;
        try
        {
            online = _services.GetRequiredService<IAgentHubSessionCache>().GetAllDevices().Count;
            users = _services.GetRequiredService<ICircuitManager>().Connections.Count;
        }
        catch
        {
            // Sem os serviços (ex.: testes), os gráficos de conexões ficam em zero.
        }

        var sample = new ServerResourceSample(
            now,
            Math.Clamp(Math.Round(cpuPercent, 1), 0, 100),
            Math.Round(process.WorkingSet64 / 1024d / 1024d, 1),
            memory is { } m && m.TotalMb > 0 ? Math.Round((m.TotalMb - m.AvailableMb) / m.TotalMb * 100, 1) : null,
            online,
            users);

        lock (_lock)
        {
            _samples.AddLast(sample);
            while (_samples.Count > MaxSamples)
            {
                _samples.RemoveFirst();
            }
        }
    }

    public async Task<ServerInfo> GetInfo()
    {
        using var process = Process.GetCurrentProcess();
        var provider = _configuration["ApplicationOptions:DbProvider"] ?? "SQLite";

        string? drive = null;
        long? diskTotal = null;
        long? diskFree = null;
        try
        {
            var root = Path.GetPathRoot(_hostEnv.ContentRootPath);
            var info = DriveInfo.GetDrives()
                .Where(x => x.IsReady && _hostEnv.ContentRootPath.StartsWith(x.RootDirectory.FullName, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.RootDirectory.FullName.Length)
                .FirstOrDefault() ?? (root is null ? null : new DriveInfo(root));
            if (info is not null)
            {
                drive = info.RootDirectory.FullName;
                diskTotal = info.TotalSize;
                diskFree = info.AvailableFreeSpace;
            }
        }
        catch
        {
            // Sem permissão para ler o disco: fica sem a informação.
        }

        return new ServerInfo(
            Environment.MachineName,
            RuntimeInformation.OSDescription,
            RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(),
            RuntimeInformation.FrameworkDescription,
            AppVersionHelper.GetAppVersion(),
            Environment.ProcessorCount,
            new DateTimeOffset(process.StartTime),
            provider,
            await DatabaseSize(provider),
            SystemMemory()?.TotalMb,
            drive,
            diskTotal,
            diskFree,
            TimeZoneInfo.Local.DisplayName,
            _hostEnv.EnvironmentName,
            GC.GetTotalMemory(false),
            process.Threads.Count);
    }

    private async Task<long?> DatabaseSize(string provider)
    {
        try
        {
            using var scope = _services.CreateScope();
            using var db = scope.ServiceProvider.GetRequiredService<IAppDbFactory>().GetContext();
            var connection = db.Database.GetDbConnection();
            switch (provider.ToLowerInvariant())
            {
                case "sqlite":
                    var path = connection.DataSource;
                    if (!Path.IsPathRooted(path))
                    {
                        path = Path.Combine(_hostEnv.ContentRootPath, path);
                    }
                    return File.Exists(path) ? new FileInfo(path).Length : null;
                case "postgresql":
                    return await Scalar(db, "SELECT pg_database_size(current_database())");
                case "sqlserver":
                    return await Scalar(db, "SELECT CAST(SUM(CAST(size AS bigint)) * 8192 AS bigint) FROM sys.database_files");
                default:
                    return null;
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Não foi possível medir o banco de dados.");
            return null;
        }
    }

    private static async Task<long?> Scalar(DbContext db, string sql)
    {
        var connection = db.Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? null : Convert.ToInt64(value);
    }

    private readonly record struct MemoryInfo(double TotalMb, double AvailableMb);

    /// <summary>Memória total e livre da máquina (Linux e Windows). Null se não der para ler.</summary>
    private static MemoryInfo? SystemMemory()
    {
        try
        {
            if (OperatingSystem.IsLinux() && File.Exists("/proc/meminfo"))
            {
                double total = 0, available = 0;
                foreach (var line in File.ReadLines("/proc/meminfo"))
                {
                    if (line.StartsWith("MemTotal:"))
                    {
                        total = ParseKb(line);
                    }
                    else if (line.StartsWith("MemAvailable:"))
                    {
                        available = ParseKb(line);
                    }
                }
                return total > 0 ? new MemoryInfo(total / 1024, available / 1024) : null;
            }

            if (OperatingSystem.IsWindows())
            {
                var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
                if (GlobalMemoryStatusEx(ref status))
                {
                    return new MemoryInfo(status.TotalPhys / 1024d / 1024d, status.AvailPhys / 1024d / 1024d);
                }
            }
        }
        catch
        {
            // Sem acesso: os gráficos mostram só o processo.
        }

        return null;
    }

    private static double ParseKb(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
