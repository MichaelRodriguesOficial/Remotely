using Microsoft.EntityFrameworkCore;
using Monitaris.Server.Data;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Models.Deploy;
using Monitaris.Shared.Enums;
using System.Security.Cryptography;
using System.Text.Json;

namespace Monitaris.Server.Services.Deploy;

/// <summary>Pedido de nova implantação (assistente).</summary>
public class DeployJobRequest
{
    public string Kind { get; set; } = DeployJobKinds.Package;

    public string? PackageId { get; set; }
    public string Operation { get; set; } = DeployOperations.Install;

    /// <summary>Script da biblioteca.</summary>
    public Guid? ScriptId { get; set; }

    /// <summary>Comando digitado na hora (sem <see cref="ScriptId"/>).</summary>
    public string? ScriptName { get; set; }
    public ScriptingShell Shell { get; set; } = ScriptingShell.WinPS;
    public string? ScriptContent { get; set; }
    public int TimeoutMinutes { get; set; } = DeployLimits.DefaultTimeoutMinutes;

    public string? Name { get; set; }
    public DeployTargets Targets { get; set; } = new();
    public DateTimeOffset? StartAt { get; set; }
    public DateTimeOffset? EndAt { get; set; }
    public string? WindowStart { get; set; }
    public string? WindowEnd { get; set; }
    public int MaxAttempts { get; set; } = 3;
    public int RetryMinutes { get; set; } = 30;
    public int ReapplyHours { get; set; }

    /// <summary><see cref="DeployRepeat"/> ou nulo (uma vez).</summary>
    public string? Repeat { get; set; }

    /// <summary>Autor no histórico quando não é o usuário logado (migração).</summary>
    public string? CreatedByOverride { get; set; }

    /// <summary>Política que está criando a implantação.</summary>
    public string? PolicyId { get; set; }
}

/// <summary>Contagem de situações de uma distribuição, para a lista e o detalhe.</summary>
public record DeployJobSummary(DeployJob Job, int Total, int Ok, int Failed, int InProgress, int Waiting, int Other);

public interface IDeployService
{
    Task<List<DeployPackage>> GetPackages(string organizationId);
    Task<DeployPackage?> GetPackage(string organizationId, string packageId);
    Task<Result<DeployPackage>> SavePackage(string organizationId, DeployPackage package, string? userName);
    Task<Result> DeletePackage(string organizationId, string packageId);

    Task<DeployFile> StoreFile(string organizationId, string fileName, Stream content, string? userName, Action<long>? progress, CancellationToken cancellationToken);
    Task<(DeployFile File, string Path)?> GetFileForDownload(string fileId);

    /// <param name="allowedDeviceIds">Computadores que o usuário pode ver (nulo = todos da organização).</param>
    Task<Result<DeployJob>> CreateJob(
        string organizationId,
        DeployJobRequest request,
        MonitarisUser? user,
        IReadOnlyCollection<string>? allowedDeviceIds = null,
        IReadOnlyCollection<string>? allowedGroupIds = null);

    Task<(DeployJob Job, DeployJobTarget Target)?> GetTargetWithJob(string targetId);

    /// <summary>Converte os agendamentos de script antigos em implantações repetidas (uma vez, na subida).</summary>
    Task<int> MigrateLegacySchedules(IDataService dataService);

    /// <summary>Roda de novo em todos os computadores (ou só nos escolhidos).</summary>
    Task<int> RunAgain(string organizationId, string jobId);
    Task<List<DeployJobSummary>> GetJobs(string organizationId, int take = 200);
    Task<DeployJobSummary?> GetJob(string organizationId, string jobId);
    Task<List<DeployJobTarget>> GetTargets(string organizationId, string jobId);
    Task<List<(DeployJobTarget Target, DeployJob Job)>> GetTargetsForDevice(string organizationId, string deviceId, int take = 50);

    /// <summary>
    /// Computadores onde o pacote está instalado pelo Deploy: a última instalação ou desinstalação
    /// concluída de cada um foi uma instalação. Valor = quando instalou.
    /// </summary>
    Task<Dictionary<string, DateTimeOffset>> GetDevicesWithPackage(string organizationId, string packageId);
    Task<Result> SetJobStatus(string organizationId, string jobId, string status);
    Task<int> RetryTargets(string organizationId, string jobId, IReadOnlyCollection<string>? targetIds);
    Task<List<(string DeviceId, string TargetId)>> CancelTargets(string organizationId, string jobId, IReadOnlyCollection<string>? targetIds);

    Task<bool> ApplyProgress(string deviceId, DeployProgress progress);
    Task<bool> ApplyReport(string deviceId, DeployReport report);

    /// <summary>Apaga instaladores que nenhum pacote nem distribuição usa (enviados há mais de um dia).</summary>
    Task<int> CleanupOrphanFiles();

    /// <summary>Caminho da pasta onde ficam os instaladores enviados.</summary>
    string FilesDirectory { get; }
}

public class DeployService : IDeployService
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IAppDbFactory _dbFactory;
    private readonly ILogger<DeployService> _logger;

    public DeployService(IAppDbFactory dbFactory, IWebHostEnvironment environment, ILogger<DeployService> logger)
    {
        _dbFactory = dbFactory;
        _logger = logger;
        FilesDirectory = Path.Combine(environment.ContentRootPath, "AppData", "DeployFiles");
    }

    public string FilesDirectory { get; }

    public static DeployDefinition ReadDefinition(string? json)
    {
        try
        {
            return JsonSerializer.Deserialize<DeployDefinition>(json ?? "{}", Json) ?? new DeployDefinition();
        }
        catch (JsonException)
        {
            return new DeployDefinition();
        }
    }

    public static DeployTargets ReadTargets(string? json)
    {
        try
        {
            return JsonSerializer.Deserialize<DeployTargets>(json ?? "{}", Json) ?? new DeployTargets();
        }
        catch (JsonException)
        {
            return new DeployTargets();
        }
    }

    public static List<DeployLogEntry> ReadLog(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }
        try
        {
            return JsonSerializer.Deserialize<List<DeployLogEntry>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // ------------------------------------------------------------------ pacotes

    public async Task<List<DeployPackage>> GetPackages(string organizationId)
    {
        using var db = _dbFactory.GetContext();
        var packages = await db.DeployPackages
            .AsNoTracking()
            .Where(x => x.OrganizationID == organizationId)
            .ToListAsync();
        return packages.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<DeployPackage?> GetPackage(string organizationId, string packageId)
    {
        using var db = _dbFactory.GetContext();
        return await db.DeployPackages
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.OrganizationID == organizationId && x.ID == packageId);
    }

    public async Task<Result<DeployPackage>> SavePackage(string organizationId, DeployPackage package, string? userName)
    {
        var definition = ReadDefinition(package.Definition);
        var errors = DeployRules.Validate(package.Name, package.Platform, definition);
        if (errors.Count > 0)
        {
            return Result.Fail<DeployPackage>(string.Join(" ", errors.Take(5)));
        }

        using var db = _dbFactory.GetContext();

        // Arquivos enviados precisam ser desta organização.
        var fileIds = definition.Files.Where(x => x.Source == DeployFileSources.Upload).Select(x => x.FileId).ToList();
        if (fileIds.Count > 0)
        {
            var known = await db.DeployFiles
                .Where(x => x.OrganizationID == organizationId && fileIds.Contains(x.ID))
                .Select(x => new { x.ID, x.Sha256, x.Size })
                .ToListAsync();
            foreach (var file in definition.Files.Where(x => x.Source == DeployFileSources.Upload))
            {
                var match = known.FirstOrDefault(x => x.ID == file.FileId);
                if (match is null)
                {
                    return Result.Fail<DeployPackage>($"O arquivo \"{file.Name}\" não foi encontrado no servidor. Envie de novo.");
                }
                file.Sha256 = match.Sha256;
                file.Size = match.Size;
            }
        }

        var now = DateTimeOffset.Now;
        var existing = string.IsNullOrWhiteSpace(package.ID)
            ? null
            : await db.DeployPackages.FirstOrDefaultAsync(x => x.OrganizationID == organizationId && x.ID == package.ID);

        if (existing is null)
        {
            existing = new DeployPackage
            {
                ID = string.IsNullOrWhiteSpace(package.ID) ? Guid.NewGuid().ToString() : package.ID,
                OrganizationID = organizationId,
                CreatedAt = now,
                CreatedBy = userName
            };
            db.DeployPackages.Add(existing);
        }

        existing.Name = package.Name.Trim();
        existing.Version = string.IsNullOrWhiteSpace(package.Version) ? null : package.Version.Trim();
        existing.Description = string.IsNullOrWhiteSpace(package.Description) ? null : package.Description.Trim();
        existing.Platform = package.Platform;
        existing.Definition = JsonSerializer.Serialize(definition, Json);
        existing.UpdatedAt = now;
        existing.UpdatedBy = userName;

        await db.SaveChangesAsync();
        return Result.Ok(existing);
    }

    public async Task<Result> DeletePackage(string organizationId, string packageId)
    {
        using var db = _dbFactory.GetContext();
        var package = await db.DeployPackages.FirstOrDefaultAsync(x => x.OrganizationID == organizationId && x.ID == packageId);
        if (package is null)
        {
            return Result.Fail("Pacote não encontrado.");
        }

        var active = await db.DeployJobs.AnyAsync(x =>
            x.OrganizationID == organizationId &&
            x.PackageID == packageId &&
            (x.Status == DeployJobStatuses.Active || x.Status == DeployJobStatuses.Paused));
        if (active)
        {
            return Result.Fail("Há distribuições ativas desse pacote. Cancele ou encerre antes de excluir.");
        }

        db.DeployPackages.Remove(package);
        await db.SaveChangesAsync();
        return Result.Ok();
    }

    // ------------------------------------------------------------------ arquivos

    public async Task<DeployFile> StoreFile(string organizationId, string fileName, Stream content, string? userName, Action<long>? progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(FilesDirectory);
        var id = Guid.NewGuid().ToString();
        var temp = Path.Combine(FilesDirectory, $"{id}.part");

        long size = 0;
        string sha256;
        try
        {
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var target = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buffer = new byte[1 << 16];
                int read;
                var lastReport = 0L;
                while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    hasher.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    size += read;
                    if (size - lastReport >= 1 << 20)
                    {
                        lastReport = size;
                        progress?.Invoke(size);
                    }
                }
            }
            sha256 = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
            File.Move(temp, Path.Combine(FilesDirectory, id));
        }
        catch
        {
            try
            {
                File.Delete(temp);
            }
            catch
            {
                // Fica para a limpeza.
            }
            throw;
        }

        var file = new DeployFile
        {
            ID = id,
            OrganizationID = organizationId,
            FileName = Path.GetFileName(fileName),
            Size = size,
            Sha256 = sha256,
            CreatedAt = DateTimeOffset.Now,
            CreatedBy = userName
        };

        using var db = _dbFactory.GetContext();
        db.DeployFiles.Add(file);
        await db.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Deploy file {name} ({size} bytes) stored by {user}.", file.FileName, size, userName);
        return file;
    }

    public async Task<(DeployFile File, string Path)?> GetFileForDownload(string fileId)
    {
        if (!Guid.TryParse(fileId, out _))
        {
            return null;
        }

        using var db = _dbFactory.GetContext();
        var file = await db.DeployFiles.AsNoTracking().FirstOrDefaultAsync(x => x.ID == fileId);
        if (file is null)
        {
            return null;
        }

        var path = Path.Combine(FilesDirectory, file.ID);
        return File.Exists(path) ? (file, path) : null;
    }

    public async Task<int> CleanupOrphanFiles()
    {
        using var db = _dbFactory.GetContext();
        var cutoff = DateTimeOffset.Now.AddDays(-1);
        var files = (await db.DeployFiles.ToListAsync()).Where(x => x.CreatedAt < cutoff).ToList();
        if (files.Count == 0 && !Directory.Exists(FilesDirectory))
        {
            return 0;
        }

        var used = new HashSet<string>();
        foreach (var json in await db.DeployPackages.Select(x => x.Definition).ToListAsync())
        {
            used.UnionWith(ReadDefinition(json).Files.Where(f => f.FileId is not null).Select(f => f.FileId!));
        }
        foreach (var json in await db.DeployJobs
            .Where(x => x.Status == DeployJobStatuses.Active || x.Status == DeployJobStatuses.Paused)
            .Select(x => x.Definition)
            .ToListAsync())
        {
            used.UnionWith(ReadDefinition(json).Files.Where(f => f.FileId is not null).Select(f => f.FileId!));
        }

        var removed = 0;
        foreach (var file in files.Where(x => !used.Contains(x.ID)))
        {
            try
            {
                File.Delete(Path.Combine(FilesDirectory, file.ID));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not delete deploy file {file}.", file.ID);
                continue;
            }
            db.DeployFiles.Remove(file);
            removed++;
        }
        await db.SaveChangesAsync();

        // Envios interrompidos.
        if (Directory.Exists(FilesDirectory))
        {
            foreach (var part in new DirectoryInfo(FilesDirectory).GetFiles("*.part").Where(x => x.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)))
            {
                try
                {
                    part.Delete();
                }
                catch
                {
                    // Próxima limpeza.
                }
            }
        }

        if (removed > 0)
        {
            _logger.LogInformation("Removed {count} unused deploy file(s).", removed);
        }
        return removed;
    }

    // ------------------------------------------------------------------ distribuições

    public async Task<Result<DeployJob>> CreateJob(
        string organizationId,
        DeployJobRequest request,
        MonitarisUser? user,
        IReadOnlyCollection<string>? allowedDeviceIds = null,
        IReadOnlyCollection<string>? allowedGroupIds = null)
    {
        using var db = _dbFactory.GetContext();

        // 1. O quê: pacote, script da biblioteca ou comando digitado na hora.
        string name, platform, definitionJson, operation = DeployOperations.Install;
        string packageId = string.Empty;
        string? version = null, sourceId = null;
        var kind = request.Kind == DeployJobKinds.Script ? DeployJobKinds.Script : DeployJobKinds.Package;

        if (kind == DeployJobKinds.Package)
        {
            var package = await db.DeployPackages.AsNoTracking()
                .FirstOrDefaultAsync(x => x.OrganizationID == organizationId && x.ID == request.PackageId);
            if (package is null)
            {
                return Result.Fail<DeployJob>("Escolha o pacote.");
            }

            var definition = ReadDefinition(package.Definition);
            var errors = DeployRules.Validate(package.Name, package.Platform, definition);
            if (errors.Count > 0)
            {
                return Result.Fail<DeployJob>($"O pacote tem problemas: {errors[0]}");
            }

            operation = request.Operation == DeployOperations.Uninstall ? DeployOperations.Uninstall : DeployOperations.Install;
            if (definition.GetPhase(operation).Actions.Count == 0)
            {
                return Result.Fail<DeployJob>(operation == DeployOperations.Uninstall
                    ? "O pacote não tem passos de desinstalação."
                    : "O pacote não tem passos de instalação.");
            }

            name = package.Name;
            version = package.Version;
            platform = package.Platform;
            definitionJson = package.Definition;
            packageId = package.ID;
        }
        else
        {
            if (user is null)
            {
                return Result.Fail<DeployJob>("Usuário não identificado.");
            }

            ScriptingShell shell;
            string content;
            if (request.ScriptId is Guid scriptId)
            {
                var script = await db.SavedScripts.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == scriptId && x.OrganizationID == organizationId &&
                        (x.IsPublic || x.CreatorId == user.Id));
                if (script is null)
                {
                    return Result.Fail<DeployJob>("Script não encontrado.");
                }
                name = script.Name;
                shell = script.Shell;
                content = script.Content ?? string.Empty;
                sourceId = script.Id.ToString();
            }
            else
            {
                name = string.IsNullOrWhiteSpace(request.ScriptName) ? "Comando" : request.ScriptName.Trim();
                shell = request.Shell;
                content = request.ScriptContent ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(content))
            {
                return Result.Fail<DeployJob>("O script está vazio.");
            }

            platform = DeployRules.PlatformForShell(shell);
            definitionJson = JsonSerializer.Serialize(DeployRules.DefinitionForScript(shell, content, request.TimeoutMinutes), Json);
        }

        // 2. Onde.
        var targets = request.Targets;
        targets.DeviceIds = targets.DeviceIds.Distinct().ToList();
        targets.GroupIds = targets.GroupIds.Distinct().ToList();
        if (targets.IsEmpty)
        {
            return Result.Fail<DeployJob>("Escolha pelo menos um computador ou grupo.");
        }
        if (targets.DeviceIds.Count > DeployLimits.MaxTargets)
        {
            return Result.Fail<DeployJob>($"No máximo {DeployLimits.MaxTargets} computadores por implantação.");
        }
        if ((allowedDeviceIds is not null && targets.DeviceIds.Any(x => !allowedDeviceIds.Contains(x))) ||
            (allowedGroupIds is not null && targets.GroupIds.Any(x => !allowedGroupIds.Contains(x))))
        {
            return Result.Fail<DeployJob>("Você não tem acesso a algum computador ou grupo escolhido.");
        }

        var devicesOk = await db.Devices.CountAsync(x => x.OrganizationID == organizationId && targets.DeviceIds.Contains(x.ID));
        var groupsOk = await db.DeviceGroups.CountAsync(x => x.OrganizationID == organizationId && targets.GroupIds.Contains(x.ID));
        if (devicesOk != targets.DeviceIds.Count || groupsOk != targets.GroupIds.Count)
        {
            return Result.Fail<DeployJob>("Algum computador ou grupo escolhido não existe mais.");
        }

        // 3. Quando.
        if (!string.IsNullOrWhiteSpace(request.WindowStart) || !string.IsNullOrWhiteSpace(request.WindowEnd))
        {
            if (!DeployRules.TryParseTime(request.WindowStart, out _) || !DeployRules.TryParseTime(request.WindowEnd, out _))
            {
                return Result.Fail<DeployJob>("Janela de horário inválida (use HH:mm).");
            }
        }
        if (!DeployRepeat.IsValid(request.Repeat))
        {
            return Result.Fail<DeployJob>("Repetição inválida.");
        }

        var now = DateTimeOffset.Now;
        var startAt = request.StartAt ?? now;
        if (request.EndAt is not null && request.EndAt <= startAt)
        {
            return Result.Fail<DeployJob>("A data final precisa ser depois do início.");
        }

        var entity = new DeployJob
        {
            ID = Guid.NewGuid().ToString(),
            OrganizationID = organizationId,
            Kind = kind,
            SourceId = sourceId,
            Name = string.IsNullOrWhiteSpace(request.Name)
                ? kind == DeployJobKinds.Script ? name : $"{DeployOperations.Label(operation)} {name}"
                : request.Name.Trim(),
            PackageID = packageId,
            PackageName = name,
            PackageVersion = version,
            Platform = platform,
            Definition = definitionJson,
            Operation = operation,
            Targets = JsonSerializer.Serialize(targets, Json),
            Status = DeployJobStatuses.Active,
            StartAt = startAt,
            EndAt = request.EndAt,
            WindowStart = string.IsNullOrWhiteSpace(request.WindowStart) ? null : request.WindowStart.Trim(),
            WindowEnd = string.IsNullOrWhiteSpace(request.WindowEnd) ? null : request.WindowEnd.Trim(),
            MaxAttempts = Math.Clamp(request.MaxAttempts, 1, DeployLimits.MaxAttempts),
            RetryMinutes = Math.Clamp(request.RetryMinutes, 1, 24 * 60),
            ReapplyHours = request.Repeat is null ? Math.Clamp(request.ReapplyHours, 0, 24 * 90) : 0,
            RepeatInterval = request.Repeat,
            NextRunAt = DeployRepeat.Next(startAt, request.Repeat, startAt),
            CreatedAt = now,
            CreatedBy = request.CreatedByOverride ?? user?.UserName,
            PolicyID = request.PolicyId
        };

        db.DeployJobs.Add(entity);
        await db.SaveChangesAsync();
        await ExpandTargets(db, entity);
        _logger.LogInformation("Deploy job {job} ({kind} {operation} {name}) created by {user}.", entity.Name, kind, entity.Operation, name, entity.CreatedBy);
        return Result.Ok(entity);
    }

    public async Task<int> MigrateLegacySchedules(IDataService dataService)
    {
        using var db = _dbFactory.GetContext();
        var schedules = await db.ScriptSchedules
            .AsNoTracking()
            .Include(x => x.Devices)
            .Include(x => x.DeviceGroups)
            .Include(x => x.Creator)
            .ToListAsync();

        var migrated = 0;
        foreach (var schedule in schedules)
        {
            var script = await db.SavedScripts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == schedule.SavedScriptId);
            if (script is not null && !string.IsNullOrWhiteSpace(script.Content) &&
                (schedule.Devices.Count > 0 || schedule.DeviceGroups.Count > 0))
            {
                var now = DateTimeOffset.Now;
                var repeat = DeployRepeat.FromLegacy(schedule.Interval);
                var start = schedule.NextRun < now && repeat is not null
                    ? DeployRepeat.Next(schedule.NextRun, repeat, now)!.Value
                    : schedule.NextRun;

                var result = await CreateJob(schedule.OrganizationID, new DeployJobRequest
                {
                    Kind = DeployJobKinds.Script,
                    ScriptId = script.Id,
                    Name = schedule.Name,
                    Targets = new DeployTargets
                    {
                        DeviceIds = schedule.Devices.Select(x => x.ID).ToList(),
                        GroupIds = schedule.DeviceGroups.Select(x => x.ID).ToList()
                    },
                    StartAt = start,
                    Repeat = repeat,
                    MaxAttempts = 1,
                    CreatedByOverride = schedule.Creator?.UserName ?? "Agendamento migrado"
                }, new MonitarisUser { Id = script.CreatorId, UserName = schedule.Creator?.UserName });

                if (!result.IsSuccess)
                {
                    _logger.LogWarning("Could not migrate script schedule {name}: {reason}", schedule.Name, result.Reason);
                    continue;
                }
            }

            await dataService.DeleteScriptSchedule(schedule.Id);
            migrated++;
        }

        if (migrated > 0)
        {
            _logger.LogInformation("Migrated {count} script schedule(s) to deployments.", migrated);
        }
        return migrated;
    }

    /// <summary>Cria a linha de cada computador (diretos + membros dos grupos) que ainda não tem.</summary>
    public static async Task<int> ExpandTargets(AppDb db, DeployJob job)
    {
        var targets = ReadTargets(job.Targets);
        var devices = await db.Devices
            .AsNoTracking()
            .Where(x => x.OrganizationID == job.OrganizationID &&
                (targets.DeviceIds.Contains(x.ID) || (x.DeviceGroupID != null && targets.GroupIds.Contains(x.DeviceGroupID))))
            .Select(x => new { x.ID, x.DeviceName, x.Alias, x.Platform })
            .ToListAsync();

        var existing = await db.DeployJobTargets
            .Where(x => x.JobID == job.ID)
            .Select(x => x.DeviceID)
            .ToListAsync();
        var known = existing.ToHashSet();

        var now = DateTimeOffset.Now;
        var added = 0;
        foreach (var device in devices.Where(x => !known.Contains(x.ID)).Take(DeployLimits.MaxTargets - known.Count))
        {
            var compatible = DeployPlatforms.Matches(job.Platform, device.Platform);
            db.DeployJobTargets.Add(new DeployJobTarget
            {
                ID = Guid.NewGuid().ToString(),
                JobID = job.ID,
                OrganizationID = job.OrganizationID,
                DeviceID = device.ID,
                DeviceName = string.IsNullOrWhiteSpace(device.Alias) ? device.DeviceName : $"{device.Alias} ({device.DeviceName})",
                Status = compatible ? DeployTargetStatuses.Pending : DeployTargetStatuses.Incompatible,
                Message = compatible ? "Aguardando o computador ficar online." : $"O pacote é para {DeployPlatforms.Label(job.Platform)}.",
                CreatedAt = now,
                FinishedAt = compatible ? null : now
            });
            added++;
        }

        if (added > 0)
        {
            await db.SaveChangesAsync();
        }
        return added;
    }

    public async Task<List<DeployJobSummary>> GetJobs(string organizationId, int take = 200)
    {
        using var db = _dbFactory.GetContext();
        var jobs = await db.DeployJobs
            .AsNoTracking()
            .Where(x => x.OrganizationID == organizationId)
            .OrderByDescending(x => x.CreatedAt)
            .Take(take)
            .ToListAsync();
        var ids = jobs.Select(x => x.ID).ToList();
        var counts = await db.DeployJobTargets
            .AsNoTracking()
            .Where(x => ids.Contains(x.JobID))
            .GroupBy(x => new { x.JobID, x.Status })
            .Select(x => new { x.Key.JobID, x.Key.Status, Count = x.Count() })
            .ToListAsync();

        return jobs
            .Select(job => Summarize(job, counts.Where(x => x.JobID == job.ID).Select(x => (x.Status, x.Count))))
            .ToList();
    }

    public async Task<DeployJobSummary?> GetJob(string organizationId, string jobId)
    {
        using var db = _dbFactory.GetContext();
        var job = await db.DeployJobs.AsNoTracking().FirstOrDefaultAsync(x => x.OrganizationID == organizationId && x.ID == jobId);
        if (job is null)
        {
            return null;
        }
        var counts = await db.DeployJobTargets
            .AsNoTracking()
            .Where(x => x.JobID == jobId)
            .GroupBy(x => x.Status)
            .Select(x => new { Status = x.Key, Count = x.Count() })
            .ToListAsync();
        return Summarize(job, counts.Select(x => (x.Status, x.Count)));
    }

    private static DeployJobSummary Summarize(DeployJob job, IEnumerable<(string Status, int Count)> counts)
    {
        int ok = 0, failed = 0, progress = 0, waiting = 0, other = 0;
        foreach (var (status, count) in counts)
        {
            switch (status)
            {
                case DeployTargetStatuses.Succeeded:
                case DeployTargetStatuses.Skipped:
                    ok += count;
                    break;
                case DeployTargetStatuses.Failed:
                    failed += count;
                    break;
                case DeployTargetStatuses.Pending:
                case DeployTargetStatuses.Retrying:
                    waiting += count;
                    break;
                default:
                    if (DeployTargetStatuses.IsInProgress(status))
                    {
                        progress += count;
                    }
                    else
                    {
                        other += count;
                    }
                    break;
            }
        }
        return new DeployJobSummary(job, ok + failed + progress + waiting + other, ok, failed, progress, waiting, other);
    }

    public async Task<List<DeployJobTarget>> GetTargets(string organizationId, string jobId)
    {
        using var db = _dbFactory.GetContext();
        var targets = await db.DeployJobTargets
            .AsNoTracking()
            .Where(x => x.OrganizationID == organizationId && x.JobID == jobId)
            .ToListAsync();
        return targets.OrderBy(x => x.DeviceName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<List<(DeployJobTarget Target, DeployJob Job)>> GetTargetsForDevice(string organizationId, string deviceId, int take = 50)
    {
        using var db = _dbFactory.GetContext();
        var targets = await db.DeployJobTargets
            .AsNoTracking()
            .Where(x => x.OrganizationID == organizationId && x.DeviceID == deviceId)
            .OrderByDescending(x => x.CreatedAt)
            .Take(take)
            .ToListAsync();
        var jobIds = targets.Select(x => x.JobID).Distinct().ToList();
        var jobs = await db.DeployJobs.AsNoTracking().Where(x => jobIds.Contains(x.ID)).ToListAsync();
        return targets
            .Select(t => (t, jobs.FirstOrDefault(j => j.ID == t.JobID)))
            .Where(x => x.Item2 is not null)
            .Select(x => (x.t, x.Item2!))
            .OrderByDescending(x => x.t.LastAttemptAt ?? x.t.CreatedAt)
            .ToList();
    }

    public async Task<Dictionary<string, DateTimeOffset>> GetDevicesWithPackage(string organizationId, string packageId)
    {
        using var db = _dbFactory.GetContext();
        var jobs = await db.DeployJobs
            .AsNoTracking()
            .Where(x => x.OrganizationID == organizationId && x.PackageID == packageId)
            .Select(x => new { x.ID, x.Operation })
            .ToListAsync();
        if (jobs.Count == 0)
        {
            return new();
        }

        var operations = jobs.ToDictionary(x => x.ID, x => x.Operation);
        var jobIds = operations.Keys.ToList();
        var done = await db.DeployJobTargets
            .AsNoTracking()
            .Where(x => x.OrganizationID == organizationId && jobIds.Contains(x.JobID) && x.Status == DeployTargetStatuses.Succeeded)
            .Select(x => new { x.DeviceID, x.JobID, x.FinishedAt, x.LastAttemptAt, x.CreatedAt })
            .ToListAsync();

        return done
            .GroupBy(x => x.DeviceID)
            .Select(g => g.OrderByDescending(x => x.FinishedAt ?? x.LastAttemptAt ?? x.CreatedAt).First())
            .Where(x => operations[x.JobID] == DeployOperations.Install)
            .ToDictionary(x => x.DeviceID, x => x.FinishedAt ?? x.LastAttemptAt ?? x.CreatedAt);
    }

    public async Task<Result> SetJobStatus(string organizationId, string jobId, string status)
    {
        using var db = _dbFactory.GetContext();
        var job = await db.DeployJobs.FirstOrDefaultAsync(x => x.OrganizationID == organizationId && x.ID == jobId);
        if (job is null)
        {
            return Result.Fail("Distribuição não encontrada.");
        }
        if (job.Status is DeployJobStatuses.Canceled or DeployJobStatuses.Finished && status != job.Status)
        {
            return Result.Fail("Essa distribuição já terminou.");
        }

        job.Status = status;
        if (status == DeployJobStatuses.Canceled)
        {
            var now = DateTimeOffset.Now;
            var waiting = await db.DeployJobTargets
                .Where(x => x.JobID == jobId && (x.Status == DeployTargetStatuses.Pending || x.Status == DeployTargetStatuses.Retrying))
                .ToListAsync();
            foreach (var target in waiting)
            {
                target.Status = DeployTargetStatuses.Canceled;
                target.Message = "Distribuição cancelada.";
                target.FinishedAt = now;
                target.NextAttemptAt = null;
            }
        }
        await db.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<int> RetryTargets(string organizationId, string jobId, IReadOnlyCollection<string>? targetIds)
    {
        using var db = _dbFactory.GetContext();
        var job = await db.DeployJobs.FirstOrDefaultAsync(x => x.OrganizationID == organizationId && x.ID == jobId);
        if (job is null || job.Status == DeployJobStatuses.Canceled)
        {
            return 0;
        }

        var query = db.DeployJobTargets.Where(x => x.JobID == jobId && x.Status != DeployTargetStatuses.Incompatible);
        query = targetIds is { Count: > 0 }
            ? query.Where(x => targetIds.Contains(x.ID))
            : query.Where(x => x.Status == DeployTargetStatuses.Failed || x.Status == DeployTargetStatuses.Expired || x.Status == DeployTargetStatuses.Canceled);

        var targets = await query.ToListAsync();
        foreach (var target in targets.Where(x => !DeployTargetStatuses.IsInProgress(x.Status)))
        {
            target.Status = DeployTargetStatuses.Pending;
            target.Attempts = 0;
            target.NextAttemptAt = null;
            target.FinishedAt = null;
            target.Message = "Nova tentativa pedida pelo painel.";
        }

        // Reabre a distribuição se ela já tinha sido encerrada.
        if (job.Status == DeployJobStatuses.Finished)
        {
            job.Status = DeployJobStatuses.Active;
            if (job.EndAt is not null && job.EndAt < DateTimeOffset.Now)
            {
                job.EndAt = null;
            }
        }
        await db.SaveChangesAsync();
        return targets.Count;
    }

    public async Task<(DeployJob Job, DeployJobTarget Target)?> GetTargetWithJob(string targetId)
    {
        using var db = _dbFactory.GetContext();
        var target = await db.DeployJobTargets.AsNoTracking().FirstOrDefaultAsync(x => x.ID == targetId);
        if (target is null)
        {
            return null;
        }
        var job = await db.DeployJobs.AsNoTracking().FirstOrDefaultAsync(x => x.ID == target.JobID);
        return job is null ? null : (job, target);
    }

    public async Task<int> RunAgain(string organizationId, string jobId)
    {
        using var db = _dbFactory.GetContext();
        var job = await db.DeployJobs.FirstOrDefaultAsync(x => x.OrganizationID == organizationId && x.ID == jobId);
        if (job is null || job.Status == DeployJobStatuses.Canceled)
        {
            return 0;
        }

        var targets = await db.DeployJobTargets
            .Where(x => x.JobID == jobId && x.Status != DeployTargetStatuses.Incompatible)
            .ToListAsync();
        var count = 0;
        foreach (var target in targets.Where(x => !DeployTargetStatuses.IsInProgress(x.Status)))
        {
            target.Status = DeployTargetStatuses.Pending;
            target.Attempts = 0;
            target.NextAttemptAt = null;
            target.FinishedAt = null;
            target.Message = "Execução pedida pelo painel.";
            count++;
        }
        if (job.Status == DeployJobStatuses.Finished)
        {
            job.Status = DeployJobStatuses.Active;
        }
        if (job.EndAt is not null && job.EndAt < DateTimeOffset.Now)
        {
            job.EndAt = null;
        }
        await db.SaveChangesAsync();
        return count;
    }

    public async Task<List<(string DeviceId, string TargetId)>> CancelTargets(string organizationId, string jobId, IReadOnlyCollection<string>? targetIds)
    {
        using var db = _dbFactory.GetContext();
        var query = db.DeployJobTargets.Where(x => x.OrganizationID == organizationId && x.JobID == jobId);
        if (targetIds is { Count: > 0 })
        {
            query = query.Where(x => targetIds.Contains(x.ID));
        }
        var targets = await query.ToListAsync();
        var running = new List<(string, string)>();
        var now = DateTimeOffset.Now;
        foreach (var target in targets)
        {
            if (DeployTargetStatuses.IsInProgress(target.Status))
            {
                // O agente para e responde "Cancelado".
                running.Add((target.DeviceID, target.ID));
                target.Message = "Cancelamento pedido.";
            }
            else if (target.Status is DeployTargetStatuses.Pending or DeployTargetStatuses.Retrying)
            {
                target.Status = DeployTargetStatuses.Canceled;
                target.Message = "Cancelado pelo painel.";
                target.FinishedAt = now;
                target.NextAttemptAt = null;
            }
        }
        await db.SaveChangesAsync();
        return running;
    }

    // ------------------------------------------------------------------ respostas do agente

    public async Task<bool> ApplyProgress(string deviceId, DeployProgress progress)
    {
        using var db = _dbFactory.GetContext();
        var target = await db.DeployJobTargets.FirstOrDefaultAsync(x => x.ID == progress.TargetId && x.DeviceID == deviceId);
        if (target is null || !DeployTargetStatuses.IsInProgress(target.Status) || !DeployTargetStatuses.IsInProgress(progress.Status))
        {
            return false;
        }
        target.Status = progress.Status;
        target.Message = Truncate(progress.Message, 500);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> ApplyReport(string deviceId, DeployReport report)
    {
        using var db = _dbFactory.GetContext();
        var target = await db.DeployJobTargets.FirstOrDefaultAsync(x => x.ID == report.TargetId && x.DeviceID == deviceId);
        if (target is null)
        {
            // Alvo apagado: o agente pode esquecer o resultado.
            return true;
        }

        var job = await db.DeployJobs.AsNoTracking().FirstOrDefaultAsync(x => x.ID == target.JobID);
        var now = DateTimeOffset.Now;
        var log = report.Log.Take(DeployLimits.MaxLogEntries).ToList();

        target.Log = JsonSerializer.Serialize(log, Json);
        target.Message = Truncate(report.Message, 500);
        target.RebootRequired = report.RebootRequired;
        target.FinishedAt = report.FinishedAt == default ? now : report.FinishedAt;
        target.NextAttemptAt = null;

        var status = report.Status switch
        {
            DeployTargetStatuses.Succeeded or DeployTargetStatuses.Skipped or DeployTargetStatuses.Canceled => report.Status,
            _ => DeployTargetStatuses.Failed
        };

        if (status == DeployTargetStatuses.Failed && job is { Status: DeployJobStatuses.Active } && target.Attempts < job.MaxAttempts)
        {
            target.Status = DeployTargetStatuses.Retrying;
            target.NextAttemptAt = now.AddMinutes(job.RetryMinutes);
            target.FinishedAt = null;
            target.Message = Truncate($"{report.Message} (nova tentativa às {target.NextAttemptAt:HH:mm})", 500);
        }
        else
        {
            target.Status = status;
        }

        await db.SaveChangesAsync();
        _logger.LogInformation("Deploy target {targetId} on {deviceId}: {status}. {message}", target.ID, deviceId, target.Status, report.Message);
        return true;
    }

    private static string? Truncate(string? value, int max) =>
        value is null ? null : value.Length <= max ? value : value[..(max - 1)] + "…";
}
