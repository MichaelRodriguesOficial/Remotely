using Microsoft.EntityFrameworkCore;
using Monitaris.Server.Data;
using Monitaris.Server.Services.Deploy;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Models;
using Monitaris.Shared.Models.Deploy;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Monitaris.Server.Services.Dashboard;

public sealed record DashboardSlice(string Label, int Value, string Css, string? Href = null);

public sealed record DashboardDay(DateOnly Day, int[] Values);

/// <summary>Computador que precisa de atenção (disco, agente, sumido...).</summary>
public sealed record DashboardIssue(string DeviceId, string DeviceName, string Icon, string Css, string Text);

public sealed record DashboardUsage(string DeviceId, string DeviceName, double Percent, string Detail);

public sealed record DashboardData
{
    public DateTimeOffset GeneratedAt { get; init; }
    public int Total { get; init; }
    public int Online { get; init; }
    public int OfflineOver7Days { get; init; }
    public int LowDisk { get; init; }
    public int OutdatedAgents { get; init; }
    public int DeployJobsWithErrors { get; init; }
    public int DeploysRunning { get; init; }
    public int SessionsToday { get; init; }

    public List<DashboardSlice> Connection { get; init; } = [];

    /// <summary>Conformidade (BitLocker, antivírus, firewall...): em dia, atenção, fora do padrão e sem relatório.</summary>
    public List<DashboardSlice> Compliance { get; init; } = [];
    public int ComplianceAverage { get; init; }
    public List<DashboardSlice> OperatingSystems { get; init; } = [];
    public List<DashboardSlice> DeviceTypes { get; init; } = [];
    public List<DashboardDay> SessionsByDay { get; init; } = [];
    public List<DashboardDay> DeploysByDay { get; init; } = [];
    public List<DashboardUsage> TopCpu { get; init; } = [];
    public List<DashboardUsage> TopMemory { get; init; } = [];
    public List<DashboardUsage> FullestDisks { get; init; } = [];
    public List<DashboardIssue> Issues { get; init; } = [];
    public List<Alert> RecentAlerts { get; init; } = [];
}

public interface IDashboardService
{
    /// <param name="groupId">Filtro de grupo (nulo = todos; "__none" = sem grupo).</param>
    Task<DashboardData> Build(MonitarisUser user, string? groupId);
}

/// <summary>Números e gráficos da página inicial, só com os computadores que o usuário pode ver.</summary>
public class DashboardService : IDashboardService
{
    public const string NoGroup = "__none";
    public const int Days = 14;
    public const double LowDiskPercent = 10;

    private readonly IDataService _dataService;
    private readonly IAppDbFactory _dbFactory;
    private readonly IDeployService _deployService;
    private readonly IAgentUpdater _agentUpdater;

    public DashboardService(IDataService dataService, IAppDbFactory dbFactory, IDeployService deployService, IAgentUpdater agentUpdater)
    {
        _dataService = dataService;
        _dbFactory = dbFactory;
        _deployService = deployService;
        _agentUpdater = agentUpdater;
    }

    public async Task<DashboardData> Build(MonitarisUser user, string? groupId)
    {
        var now = DateTimeOffset.Now;
        var devices = _dataService.GetDevicesForUser(user.UserName!)
            .Where(x => groupId is null ||
                (groupId == NoGroup ? string.IsNullOrEmpty(x.DeviceGroupID) : x.DeviceGroupID == groupId))
            .ToList();
        var ids = devices.Select(x => x.ID).ToHashSet();
        var since = new DateTimeOffset(now.ToLocalTime().Date.AddDays(-(Days - 1)), now.ToLocalTime().Offset);

        using var db = _dbFactory.GetContext();
        var sessions = (await db.RemoteControlSessionLogs.AsNoTracking()
                .Where(x => x.OrganizationID == user.OrganizationID && x.DeviceID != null)
                .Select(x => new { x.DeviceID, x.StartedAt })
                .ToListAsync())
            .Where(x => x.StartedAt >= since && ids.Contains(x.DeviceID!))
            .Select(x => x.StartedAt)
            .ToList();

        var deploys = (await db.DeployJobTargets.AsNoTracking()
                .Where(x => x.OrganizationID == user.OrganizationID && x.FinishedAt != null)
                .Select(x => new { x.DeviceID, x.FinishedAt, x.Status })
                .ToListAsync())
            .Where(x => x.FinishedAt >= since && ids.Contains(x.DeviceID))
            .Select(x => (x.FinishedAt!.Value, x.Status))
            .ToList();

        var jobs = await _deployService.GetJobs(user.OrganizationID);
        var compliance = (await db.DeviceCompliance.AsNoTracking()
                .Where(x => x.OrganizationID == user.OrganizationID)
                .Select(x => new { x.DeviceID, x.Overall, x.Score })
                .ToListAsync())
            .Where(x => ids.Contains(x.DeviceID))
            .ToDictionary(x => x.DeviceID, x => (x.Overall, x.Score));

        var alerts = _dataService.GetAlerts(user.Id)
            .Where(x => ids.Contains(x.DeviceID))
            .OrderByDescending(x => x.CreatedOn)
            .Take(6)
            .ToList();

        return Compose(devices, sessions, deploys, now, _agentUpdater.IsOutdated, compliance) with
        {
            DeployJobsWithErrors = jobs.Count(x => x.Failed > 0 && x.Job.Status != DeployJobStatuses.Canceled),
            DeploysRunning = jobs.Count(x => x.Job.Status == DeployJobStatuses.Active && x.InProgress > 0),
            RecentAlerts = alerts
        };
    }

    /// <summary>Monta os números a partir dos dados (sem banco; usado nos testes).</summary>
    public static DashboardData Compose(
        IReadOnlyList<Device> devices,
        IReadOnlyList<DateTimeOffset> sessions,
        IReadOnlyList<(DateTimeOffset FinishedAt, string Status)> deploys,
        DateTimeOffset now,
        Func<string?, bool> isOutdated,
        IReadOnlyDictionary<string, (string Overall, int Score)>? compliance = null)
    {
        compliance ??= new Dictionary<string, (string Overall, int Score)>();
        var online = devices.Where(x => x.IsOnline).ToList();
        var offline = devices.Where(x => !x.IsOnline).ToList();

        int OfflineFor(double minDays, double maxDays) => offline.Count(x =>
            (now - x.LastOnline).TotalDays >= minDays && (now - x.LastOnline).TotalDays < maxDays);

        var disks = devices
            .Select(x => (Device: x, Free: FreePercent(x)))
            .Where(x => x.Free is not null)
            .OrderBy(x => x.Free)
            .ToList();
        var lowDisk = disks.Where(x => x.Free < LowDiskPercent).ToList();
        var outdated = devices.Where(x => !string.IsNullOrWhiteSpace(x.AgentVersion) && isOutdated(x.AgentVersion)).ToList();

        var today = DateOnly.FromDateTime(now.ToLocalTime().Date);
        var days = Enumerable.Range(0, Days).Select(i => today.AddDays(i - (Days - 1))).ToList();

        var issues = new List<DashboardIssue>();
        issues.AddRange(lowDisk.Take(10).Select(x => new DashboardIssue(x.Device.ID, Name(x.Device), "fa-solid fa-hard-drive", "fail",
            $"Disco com {x.Free:0}% livre")));
        issues.AddRange(offline.Where(x => (now - x.LastOnline).TotalDays >= 30)
            .OrderBy(x => x.LastOnline).Take(10)
            .Select(x => new DashboardIssue(x.ID, Name(x), "fa-solid fa-plug-circle-xmark", "wait",
                $"Offline há {(int)(now - x.LastOnline).TotalDays} dias")));
        issues.AddRange(outdated.Take(10).Select(x => new DashboardIssue(x.ID, Name(x), "fa-solid fa-rotate", "",
            $"Agente desatualizado ({x.AgentVersion})")));

        var withReport = devices.Where(x => compliance.ContainsKey(x.ID)).ToList();
        int ComplianceCount(string status) => withReport.Count(x => compliance[x.ID].Overall == status);
        issues.AddRange(withReport.Where(x => compliance[x.ID].Overall == ComplianceStatuses.Fail)
            .OrderBy(x => compliance[x.ID].Score).Take(10)
            .Select(x => new DashboardIssue(x.ID, Name(x), "fa-solid fa-clipboard-check", "fail",
                $"Fora do padrão de segurança (nota {compliance[x.ID].Score})")));

        return new DashboardData
        {
            GeneratedAt = now,
            Total = devices.Count,
            Online = online.Count,
            OfflineOver7Days = offline.Count(x => (now - x.LastOnline).TotalDays >= 7),
            LowDisk = lowDisk.Count,
            OutdatedAgents = outdated.Count,
            SessionsToday = sessions.Count(x => DateOnly.FromDateTime(x.ToLocalTime().Date) == today),
            Connection =
            [
                new("Online", online.Count, "ok"),
                new("Offline há menos de 1 dia", OfflineFor(0, 1), "run"),
                new("Offline de 1 a 7 dias", OfflineFor(1, 7), "wait"),
                new("Offline há mais de 7 dias", OfflineFor(7, double.MaxValue), "fail"),
            ],
            Compliance =
            [
                new(ComplianceStatuses.Label(ComplianceStatuses.Ok), ComplianceCount(ComplianceStatuses.Ok), "ok"),
                new(ComplianceStatuses.Label(ComplianceStatuses.Warning), ComplianceCount(ComplianceStatuses.Warning), "wait"),
                new(ComplianceStatuses.Label(ComplianceStatuses.Fail), ComplianceCount(ComplianceStatuses.Fail), "fail"),
                new("Sem relatório", devices.Count - withReport.Count(x => compliance[x.ID].Overall != ComplianceStatuses.Unknown), "c0"),
            ],
            ComplianceAverage = withReport.Count(x => compliance[x.ID].Overall != ComplianceStatuses.Unknown) == 0 ? 0 :
                (int)Math.Round(withReport.Where(x => compliance[x.ID].Overall != ComplianceStatuses.Unknown).Average(x => compliance[x.ID].Score)),
            OperatingSystems = TopSlices(devices.Select(x => OsFamily(x.OSDescription, x.Platform)), 6),
            DeviceTypes = TopSlices(devices.Select(x => string.IsNullOrWhiteSpace(x.DeviceType) ? "Não informado" : x.DeviceType!), 6),
            SessionsByDay = days
                .Select(day => new DashboardDay(day, [sessions.Count(x => DateOnly.FromDateTime(x.ToLocalTime().Date) == day)]))
                .ToList(),
            DeploysByDay = days
                .Select(day =>
                {
                    var onDay = deploys.Where(x => DateOnly.FromDateTime(x.FinishedAt.ToLocalTime().Date) == day).ToList();
                    return new DashboardDay(day,
                    [
                        onDay.Count(x => DeployTargetStatuses.Ok.Contains(x.Status)),
                        onDay.Count(x => x.Status == DeployTargetStatuses.Failed)
                    ]);
                })
                .ToList(),
            TopCpu = online.OrderByDescending(x => x.CpuUtilization).Take(5)
                .Select(x => new DashboardUsage(x.ID, Name(x), Math.Clamp(x.CpuUtilization * 100, 0, 100), $"{x.ProcessorCount} núcleo(s)"))
                .ToList(),
            TopMemory = online.Where(x => x.TotalMemory > 0)
                .OrderByDescending(x => x.UsedMemory / x.TotalMemory).Take(5)
                .Select(x => new DashboardUsage(x.ID, Name(x), Math.Clamp(100 * x.UsedMemory / x.TotalMemory, 0, 100),
                    $"{x.UsedMemory:0.#} de {x.TotalMemory:0.#} GB"))
                .ToList(),
            FullestDisks = disks.Take(6)
                .Select(x => new DashboardUsage(x.Device.ID, Name(x.Device), 100 - x.Free!.Value, $"{x.Free:0}% livre"))
                .ToList(),
            Issues = issues
        };
    }

    private static string Name(Device device) =>
        string.IsNullOrWhiteSpace(device.Alias) ? device.DeviceName ?? device.ID : $"{device.Alias} ({device.DeviceName})";

    /// <summary>Menor espaço livre (%) entre as unidades fixas; sem unidades, usa o total do computador.</summary>
    private const double MinDriveSizeGb = 1;

    private static readonly HashSet<string> _readOnlyFormats =
        new(["squashfs", "iso9660", "udf", "erofs", "cramfs"], StringComparer.OrdinalIgnoreCase);

    public static double? FreePercent(Device device)
    {
        // Ignora volumes só de leitura (snap/squashfs, ISO) e pequenos (< 1 GB), que no Linux
        // aparecem sempre "cheios" e não dizem nada sobre o espaço do computador.
        var drives = device.Drives?
            .Where(x => x.DriveType == System.IO.DriveType.Fixed &&
                x.TotalSize >= MinDriveSizeGb &&
                !_readOnlyFormats.Contains(x.DriveFormat ?? string.Empty))
            .ToList();
        if (drives is { Count: > 0 })
        {
            return drives.Min(x => 100 * x.FreeSpace / x.TotalSize);
        }
        if (device.TotalStorage > 0)
        {
            return Math.Clamp(100 * (device.TotalStorage - device.UsedStorage) / device.TotalStorage, 0, 100);
        }
        return null;
    }

    private static readonly Regex _windows = new(@"Windows\s+(Server\s+\d{4}(\s+R2)?|\d+(\.\d+)?|XP|Vista)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex _version = new(@"^([A-Za-z][A-Za-z ]*?)\s+(\d+(\.\d+)?)", RegexOptions.Compiled);

    /// <summary>"Microsoft Windows 11 Enterprise" → "Windows 11"; "Ubuntu 24.04.5 LTS" → "Ubuntu 24.04".</summary>
    public static string OsFamily(string? description, string? platform)
    {
        var text = description?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return string.IsNullOrWhiteSpace(platform) ? "Desconhecido" : platform!;
        }

        var windows = _windows.Match(text);
        if (windows.Success)
        {
            var value = windows.Groups[1].Value;
            return "Windows " + (value.Equals("xp", StringComparison.OrdinalIgnoreCase)
                ? "XP"
                : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.ToLowerInvariant()));
        }

        var version = _version.Match(text.Replace("GNU/Linux", "").Trim());
        if (version.Success)
        {
            return $"{version.Groups[1].Value.Trim()} {version.Groups[2].Value}";
        }
        return text.Length > 30 ? text[..30] : text;
    }

    public static List<DashboardSlice> TopSlices(IEnumerable<string> values, int max)
    {
        var groups = values
            .GroupBy(x => x)
            .Select(x => (Label: x.Key, Count: x.Count()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Label)
            .ToList();
        var top = groups.Take(max - 1).Select((x, i) => new DashboardSlice(x.Label, x.Count, $"c{i + 1}")).ToList();
        var rest = groups.Skip(max - 1).ToList();
        if (rest.Count == 1)
        {
            top.Add(new DashboardSlice(rest[0].Label, rest[0].Count, $"c{max}"));
        }
        else if (rest.Count > 1)
        {
            top.Add(new DashboardSlice("Outros", rest.Sum(x => x.Count), "c0"));
        }
        return top;
    }
}
