using Microsoft.Extensions.Logging;
using Monitaris.Agent.Interfaces;
using Monitaris.Shared;
using Monitaris.Shared.Enums;
using Monitaris.Shared.Models.Deploy;
using Monitaris.Shared.Protocol;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Monitaris.Agent.Services.Deploy;

public interface IDeployRunner
{
    /// <summary>Coloca o pacote na fila (um por vez). Pedido repetido do mesmo alvo é ignorado.</summary>
    void Enqueue(DeployInstruction instruction, Func<DeployProgress, Task> progress, Func<DeployReport, Task<bool>> report);

    void Cancel(string targetId);

    /// <summary>Reenvia resultados que não chegaram ao servidor (agente estava sem conexão).</summary>
    Task ResendPendingReports(Func<DeployReport, Task<bool>> report);
}

/// <summary>
/// Executa pacotes de software: baixa os arquivos (com retomada e conferência do SHA-256),
/// roda as verificações e as ações em ordem e relata cada passo ao servidor.
/// </summary>
public class DeployRunner : IDeployRunner
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private readonly IConfigService _configService;
    private readonly IHttpClientFactory _httpFactory;
    private readonly IInventoryCollector _inventoryCollector;
    private readonly ILogger<DeployRunner> _logger;
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _active = new();

    public DeployRunner(
        IConfigService configService,
        IHttpClientFactory httpFactory,
        IInventoryCollector inventoryCollector,
        ILogger<DeployRunner> logger)
    {
        _configService = configService;
        _httpFactory = httpFactory;
        _inventoryCollector = inventoryCollector;
        _logger = logger;
    }

    private static string RootDir => Path.Combine(AppContext.BaseDirectory, "Deploy");
    private static string CacheDir => Path.Combine(RootDir, "cache");
    private static string WorkRoot => Path.Combine(RootDir, "work");
    private static string ReportsDir => Path.Combine(RootDir, "reports");

    public void Enqueue(DeployInstruction instruction, Func<DeployProgress, Task> progress, Func<DeployReport, Task<bool>> report)
    {
        if (string.IsNullOrWhiteSpace(instruction.TargetId))
        {
            return;
        }

        var cts = new CancellationTokenSource();
        if (!_active.TryAdd(instruction.TargetId, cts))
        {
            _logger.LogInformation("Deployment {targetId} is already queued or running.", instruction.TargetId);
            cts.Dispose();
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await _oneAtATime.WaitAsync(cts.Token);
                try
                {
                    var result = await Execute(instruction, progress, cts.Token);
                    await Deliver(result, report);

                    if (result.RebootRequired && result.Status == DeployTargetStatuses.Succeeded &&
                        instruction.Phase.Actions.LastOrDefault()?.Type == DeployActionTypes.Reboot)
                    {
                        var delay = instruction.Phase.Actions.Last().RebootDelaySeconds;
                        var (ok, output) = PowerActions.Execute(PowerActionNames.Restart, delay);
                        _logger.LogInformation("Reboot after deployment {targetId}: {ok} {output}", instruction.TargetId, ok, output);
                    }
                }
                finally
                {
                    _oneAtATime.Release();
                }
            }
            catch (OperationCanceledException)
            {
                // Cancelado ainda na fila.
                await Deliver(new DeployReport
                {
                    TargetId = instruction.TargetId,
                    Status = DeployTargetStatuses.Canceled,
                    Message = "Cancelado antes de começar.",
                    FinishedAt = DateTimeOffset.Now
                }, report);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in deployment {targetId}.", instruction.TargetId);
            }
            finally
            {
                _active.TryRemove(instruction.TargetId, out _);
                cts.Dispose();
            }
        });
    }

    public void Cancel(string targetId)
    {
        if (_active.TryGetValue(targetId, out var cts))
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Já terminou.
            }
        }
    }

    public async Task ResendPendingReports(Func<DeployReport, Task<bool>> report)
    {
        try
        {
            if (!Directory.Exists(ReportsDir))
            {
                return;
            }

            foreach (var file in Directory.GetFiles(ReportsDir, "*.json"))
            {
                try
                {
                    var pending = JsonSerializer.Deserialize<DeployReport>(await File.ReadAllTextAsync(file), _json);
                    if (pending is null || await report(pending))
                    {
                        File.Delete(file);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not resend deployment report {file}.", file);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while resending deployment reports.");
        }
    }

    /// <summary>Guarda o resultado em disco antes de enviar: se a conexão cair, vai na próxima.</summary>
    private async Task Deliver(DeployReport result, Func<DeployReport, Task<bool>> report)
    {
        var file = Path.Combine(ReportsDir, $"{SafeName(result.TargetId)}.json");
        try
        {
            Directory.CreateDirectory(ReportsDir);
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(result, _json));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not save deployment report {targetId}.", result.TargetId);
        }

        try
        {
            if (await report(result))
            {
                File.Delete(file);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Deployment report {targetId} will be sent on the next connection.", result.TargetId);
        }
    }

    private async Task<DeployReport> Execute(DeployInstruction instruction, Func<DeployProgress, Task> progress, CancellationToken cancellationToken)
    {
        var log = new RunLog();
        var report = new DeployReport { TargetId = instruction.TargetId };
        var workDir = Path.Combine(WorkRoot, SafeName(instruction.TargetId));
        var phase = instruction.Phase;

        async Task Progress(string status, string message)
        {
            try
            {
                await progress(new DeployProgress { TargetId = instruction.TargetId, Status = status, Message = message });
            }
            catch
            {
                // Sem conexão: o resultado final vai do mesmo jeito.
            }
        }

        DeployReport Finish(string status, string message)
        {
            report.Status = status;
            report.Message = Truncate(message, 480);
            report.Log = log.Entries;
            report.FinishedAt = DateTimeOffset.Now;
            log.Add(status == DeployTargetStatuses.Failed ? DeployLogLevels.Error : DeployLogLevels.Info, message);
            report.Log = log.Entries;
            return report;
        }

        try
        {
            var connection = _configService.GetConnectionInfo();
            ProcessRunner.Environment["DeviceId"] = connection.DeviceID;
            ProcessRunner.Environment["ServerUrl"] = connection.Host ?? string.Empty;
        }
        catch
        {
            // Sem as variáveis extras.
        }

        var operation = DeployOperations.Label(instruction.Operation).ToLowerInvariant();
        log.Info(instruction.Kind == DeployJobKinds.Script
            ? $"Início: script \"{instruction.PackageName}\"."
            : $"Início: {operation} \"{instruction.PackageName}\"{(string.IsNullOrWhiteSpace(instruction.PackageVersion) ? "" : $" {instruction.PackageVersion}")} ({instruction.JobName}).");

        try
        {
            CleanupCache();
            if (Directory.Exists(workDir))
            {
                Directory.Delete(workDir, recursive: true);
            }
            Directory.CreateDirectory(workDir);

            // 1. Verificações: decidem se é preciso fazer algo antes de baixar qualquer coisa.
            if (phase.Checks.Count > 0)
            {
                await Progress(DeployTargetStatuses.Checking, "Verificando o computador");
            }

            for (var i = 0; i < phase.Checks.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var check = phase.Checks[i];
                var name = string.IsNullOrWhiteSpace(check.Label) ? DescribeCheck(check) : check.Label!;
                bool passed;
                try
                {
                    passed = await EvaluateCheck(check, workDir, log, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    log.Warn($"Condição \"{name}\" deu erro: {ex.Message}");
                    passed = false;
                }

                if (passed)
                {
                    log.Info($"Condição {i + 1}: {name} — atendida.");
                    continue;
                }

                switch (check.OnFail)
                {
                    case DeployCheckFailBehaviors.Skip:
                        return Finish(DeployTargetStatuses.Skipped, $"Nada a fazer (condição \"{name}\" não atendida).");
                    case DeployCheckFailBehaviors.Warn:
                        log.Warn($"Condição {i + 1}: {name} — não atendida (seguindo).");
                        break;
                    default:
                        return Finish(DeployTargetStatuses.Failed, $"Parado: a condição \"{name}\" não foi atendida.");
                }
            }

            // 2. Arquivos do pacote.
            var files = instruction.Files;
            for (var i = 0; i < files.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var file = files[i];
                await Progress(DeployTargetStatuses.Downloading, $"Baixando {file.Name} ({i + 1}/{files.Count})");
                var cached = await Download(file, instruction.DownloadToken, log, cancellationToken);
                // Só o nome do arquivo: um nome com pastas ("..\\") não escreve fora da pasta de trabalho.
                var target = Path.Combine(workDir, Path.GetFileName(file.Name));
                File.Copy(cached, target, overwrite: true);
                if (!OperatingSystem.IsWindows())
                {
                    TryMakeExecutable(target);
                }
            }

            // 3. Ações em ordem.
            var rebootRequired = false;
            for (var i = 0; i < phase.Actions.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var action = phase.Actions[i];
                var info = DeployActionTypes.Get(action.Type);
                var name = string.IsNullOrWhiteSpace(action.Label) ? info?.Label ?? action.Type : action.Label!;
                await Progress(DeployTargetStatuses.Running, $"{name} ({i + 1}/{phase.Actions.Count})");

                if (action.Type == DeployActionTypes.Reboot)
                {
                    rebootRequired = true;
                    log.Info($"Passo {i + 1}: o computador vai reiniciar em {action.RebootDelaySeconds} segundos.");
                    continue;
                }

                var (ok, detail, needsReboot) = await RunAction(action, workDir, log, cancellationToken);
                rebootRequired |= needsReboot;
                if (ok)
                {
                    log.Info($"Passo {i + 1}: {name} — ok{(string.IsNullOrWhiteSpace(detail) ? "" : $" ({detail})")}.");
                    continue;
                }

                if (action.OnError == DeployActionErrorBehaviors.Continue)
                {
                    log.Warn($"Passo {i + 1}: {name} — falhou ({detail}); seguindo.");
                    continue;
                }

                report.RebootRequired = rebootRequired;
                return Finish(DeployTargetStatuses.Failed, $"{name} falhou: {detail}");
            }

            report.RebootRequired = rebootRequired;
            return Finish(DeployTargetStatuses.Succeeded,
                rebootRequired ? "Concluído. O computador precisa reiniciar." : "Concluído.");
        }
        catch (OperationCanceledException)
        {
            return Finish(DeployTargetStatuses.Canceled, "Cancelado pelo painel.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Deployment {targetId} failed.", instruction.TargetId);
            return Finish(DeployTargetStatuses.Failed, ex.Message);
        }
        finally
        {
            try
            {
                if (Directory.Exists(workDir))
                {
                    Directory.Delete(workDir, recursive: true);
                }
            }
            catch
            {
                // Algum arquivo em uso (instalador ainda aberto): fica para a próxima limpeza.
            }
        }
    }

    // ------------------------------------------------------------------ verificações

    private async Task<bool> EvaluateCheck(DeployCheck check, string workDir, RunLog log, CancellationToken cancellationToken)
    {
        var path = DeployRules.ExpandPath(check.Path, workDir);
        switch (check.Type)
        {
            case DeployCheckTypes.FileExists:
                return File.Exists(path);
            case DeployCheckTypes.FileMissing:
                return !File.Exists(path);
            case DeployCheckTypes.DirectoryExists:
                return Directory.Exists(path);
            case DeployCheckTypes.DirectoryMissing:
                return !Directory.Exists(path);
            case DeployCheckTypes.FileSizeGreater:
                return File.Exists(path) && new FileInfo(path).Length > ParseMb(check.Value);
            case DeployCheckTypes.FileSizeLower:
                return File.Exists(path) && new FileInfo(path).Length < ParseMb(check.Value);
            case DeployCheckTypes.FileHashEquals:
                return File.Exists(path) && string.Equals(await Sha256Of(path, cancellationToken), check.Value?.Trim(), StringComparison.OrdinalIgnoreCase);
            case DeployCheckTypes.FileHashDiffers:
                return !File.Exists(path) || !string.Equals(await Sha256Of(path, cancellationToken), check.Value?.Trim(), StringComparison.OrdinalIgnoreCase);
            case DeployCheckTypes.FreeSpaceGreater:
                {
                    var root = Path.GetPathRoot(Path.GetFullPath(path)) ?? path;
                    var drive = DriveInfo.GetDrives()
                        .Where(x => x.IsReady && Path.GetFullPath(path).StartsWith(x.RootDirectory.FullName, StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(x => x.RootDirectory.FullName.Length)
                        .FirstOrDefault() ?? new DriveInfo(root);
                    var free = drive.AvailableFreeSpace;
                    log.Info($"Espaço livre em {drive.Name}: {free / 1024 / 1024} MB.");
                    return free > ParseMb(check.Value);
                }
            case DeployCheckTypes.SoftwareInstalled:
            case DeployCheckTypes.SoftwareMissing:
                {
                    var software = await Task.Run(() => _inventoryCollector.ListSoftware(), cancellationToken);
                    var has = DeployRules.HasSoftware(software.Select(x => (x.Name, x.Version)), check.Name, check.Value);
                    var match = software.FirstOrDefault(x => x.Name.Contains(check.Name?.Trim() ?? "\0", StringComparison.OrdinalIgnoreCase));
                    if (match is not null)
                    {
                        log.Info($"Encontrado: {match.Name} {match.Version}".TrimEnd());
                    }
                    return check.Type == DeployCheckTypes.SoftwareInstalled ? has : !has;
                }
            case DeployCheckTypes.RegistryKeyExists:
            case DeployCheckTypes.RegistryKeyMissing:
            case DeployCheckTypes.RegistryValueExists:
            case DeployCheckTypes.RegistryValueMissing:
            case DeployCheckTypes.RegistryValueEquals:
            case DeployCheckTypes.RegistryValueDiffers:
                if (!OperatingSystem.IsWindows())
                {
                    throw new PlatformNotSupportedException("registro só existe no Windows");
                }
                return RegistryCheck.Evaluate(check);
            case DeployCheckTypes.WingetInstalled:
            case DeployCheckTypes.WingetMissing:
                {
                    if (!OperatingSystem.IsWindows())
                    {
                        throw new PlatformNotSupportedException("winget só existe no Windows");
                    }
                    if (!DeployRules.IsWingetId(check.Name))
                    {
                        throw new InvalidOperationException("ID do winget inválido");
                    }
                    var winget = WingetLocator.Find() ?? throw new InvalidOperationException("winget não encontrado neste computador (instale o App Installer da Microsoft Store)");
                    var result = await ProcessRunner.Run(winget,
                        $"list --id {check.Name!.Trim()} --exact --accept-source-agreements --disable-interactivity",
                        workDir, TimeSpan.FromMinutes(5), cancellationToken, Encoding.UTF8);
                    if (result.StartError is not null)
                    {
                        throw new InvalidOperationException(result.StartError);
                    }
                    var installed = result.ExitCode == 0;
                    if (!installed && result.ExitCode != DeployRules.WingetNoApplicationsFound)
                    {
                        throw new InvalidOperationException($"o winget terminou com código 0x{result.ExitCode:X8}");
                    }
                    log.Info(installed ? $"{check.Name}: instalado." : $"{check.Name}: não instalado.");
                    return check.Type == DeployCheckTypes.WingetInstalled ? installed : !installed;
                }
            case DeployCheckTypes.Command:
                {
                    var result = await ProcessRunner.RunScript(check.Shell, check.Script ?? string.Empty, workDir, TimeSpan.FromMinutes(5), cancellationToken);
                    if (!string.IsNullOrWhiteSpace(result.Output))
                    {
                        log.Info($"Saída: {Truncate(result.Output.Trim(), 1000)}");
                    }
                    return !result.TimedOut && result.ExitCode == 0;
                }
            default:
                throw new InvalidOperationException($"tipo de verificação desconhecido ({check.Type})");
        }
    }

    // ------------------------------------------------------------------ ações

    private async Task<(bool Ok, string Detail, bool RebootRequired)> RunAction(DeployAction action, string workDir, RunLog log, CancellationToken cancellationToken)
    {
        var timeout = TimeSpan.FromMinutes(Math.Clamp(action.TimeoutMinutes, 1, DeployLimits.MaxTimeoutMinutes));
        switch (action.Type)
        {
            case DeployActionTypes.Command:
                {
                    var result = await ProcessRunner.RunScript(action.Shell, action.Script ?? string.Empty, workDir, timeout, cancellationToken);
                    return Evaluate(result, action, DeployRules.ParseSuccessCodes(action.SuccessCodes) ?? [0], log);
                }
            case DeployActionTypes.Msi:
                {
                    if (!OperatingSystem.IsWindows())
                    {
                        return (false, "MSI só no Windows", false);
                    }
                    var file = Path.Combine(workDir, action.File ?? string.Empty);
                    var args = DeployRules.ExpandPath(string.IsNullOrWhiteSpace(action.Arguments) ? "/qn /norestart" : action.Arguments, workDir);
                    var msiLog = Path.Combine(workDir, $"msi-{Guid.NewGuid():N}.log");
                    var hasLogArg = args.Contains("/l", StringComparison.OrdinalIgnoreCase);
                    var arguments = $"/i \"{file}\" {args}{(hasLogArg ? "" : $" /l*v \"{msiLog}\"")}";
                    var result = await ProcessRunner.Run(
                        Path.Combine(Environment.SystemDirectory, "msiexec.exe"), arguments, workDir, timeout, cancellationToken);
                    var evaluation = Evaluate(result, action, DeployRules.ParseSuccessCodes(action.SuccessCodes, DeployRules.MsiSuccessCodes) ?? [0], log);
                    if (!evaluation.Ok && File.Exists(msiLog))
                    {
                        log.Warn($"Log do MSI (fim): {Truncate(TailOfMsiLog(msiLog), 3000)}");
                    }
                    return evaluation;
                }
            case DeployActionTypes.Installer:
                {
                    var file = Path.Combine(workDir, action.File ?? string.Empty);
                    var args = DeployRules.ExpandPath(action.Arguments, workDir);
                    var result = file.EndsWith(".sh", StringComparison.OrdinalIgnoreCase) && !OperatingSystem.IsWindows()
                        ? await ProcessRunner.Run("/bin/bash", $"\"{file}\" {args}", workDir, timeout, cancellationToken)
                        : await ProcessRunner.Run(file, args, workDir, timeout, cancellationToken);
                    return Evaluate(result, action, DeployRules.ParseSuccessCodes(action.SuccessCodes, [0, 3010, 1641]) ?? [0], log);
                }
            case DeployActionTypes.Extract:
                {
                    var file = Path.Combine(workDir, action.File ?? string.Empty);
                    var destination = DeployRules.ExpandPath(action.Destination, workDir);
                    Directory.CreateDirectory(destination);
                    await Task.Run(() => ZipFile.ExtractToDirectory(file, destination, overwriteFiles: true), cancellationToken);
                    return (true, $"extraído em {destination}", false);
                }
            case DeployActionTypes.Copy:
            case DeployActionTypes.Move:
                {
                    var source = DeployRules.ExpandPath(action.Source, workDir);
                    var destination = DeployRules.ExpandPath(action.Destination, workDir);
                    var move = action.Type == DeployActionTypes.Move;
                    if (File.Exists(source))
                    {
                        // Destino que é pasta existente: o arquivo vai para dentro dela.
                        var target = Directory.Exists(destination) ? Path.Combine(destination, Path.GetFileName(source)) : destination;
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
                        if (move)
                        {
                            File.Move(source, target, overwrite: true);
                        }
                        else
                        {
                            File.Copy(source, target, overwrite: true);
                        }
                        return (true, target, false);
                    }
                    if (Directory.Exists(source))
                    {
                        await Task.Run(() => CopyDirectory(source, destination), cancellationToken);
                        if (move)
                        {
                            Directory.Delete(source, recursive: true);
                        }
                        return (true, destination, false);
                    }
                    return (false, $"origem não encontrada: {source}", false);
                }
            case DeployActionTypes.Delete:
                {
                    var path = DeployRules.ExpandPath(action.Path, workDir);
                    var root = Path.GetPathRoot(Path.GetFullPath(path));
                    if (string.Equals(Path.GetFullPath(path).TrimEnd('\\', '/'), root?.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                    {
                        return (false, "não exclui a raiz de uma unidade", false);
                    }
                    if (Directory.Exists(path))
                    {
                        Directory.Delete(path, recursive: true);
                        return (true, $"pasta excluída: {path}", false);
                    }
                    if (File.Exists(path))
                    {
                        File.SetAttributes(path, FileAttributes.Normal);
                        File.Delete(path);
                        return (true, $"arquivo excluído: {path}", false);
                    }
                    return (true, $"já não existia: {path}", false);
                }
            case DeployActionTypes.CreateDirectory:
                {
                    var path = DeployRules.ExpandPath(action.Path, workDir);
                    Directory.CreateDirectory(path);
                    return (true, path, false);
                }
            case DeployActionTypes.Winget:
                {
                    if (!OperatingSystem.IsWindows())
                    {
                        return (false, "winget só no Windows", false);
                    }
                    var winget = WingetLocator.Find();
                    if (winget is null)
                    {
                        return (false, "winget não encontrado neste computador (instale o App Installer da Microsoft Store)", false);
                    }
                    if (!DeployRules.IsWingetId(action.PackageId) ||
                        (!string.IsNullOrWhiteSpace(action.Version) && !DeployRules.IsWingetVersion(action.Version)))
                    {
                        return (false, "ID ou versão do winget inválidos", false);
                    }
                    var arguments = DeployRules.WingetArguments(action);
                    log.Info($"winget {arguments}");
                    var result = await ProcessRunner.Run(winget, arguments, workDir, timeout, cancellationToken, Encoding.UTF8);
                    if (!string.IsNullOrWhiteSpace(result.Output))
                    {
                        log.Info($"Saída: {Truncate(CleanWingetOutput(result.Output), DeployLimits.MaxOutputChars)}");
                    }
                    if (result.TimedOut)
                    {
                        return (false, $"passou do tempo limite de {action.TimeoutMinutes} min", false);
                    }
                    if (result.StartError is not null)
                    {
                        return (false, result.StartError, false);
                    }
                    var (ok, reboot, detail) = DeployRules.WingetResult(action.WingetMode, result.ExitCode);
                    return (ok, $"{action.PackageId}: {detail}", reboot);
                }
            case DeployActionTypes.WindowsUpdate:
                {
                    if (!OperatingSystem.IsWindows())
                    {
                        return (false, "Windows Update só no Windows", false);
                    }
                    var script = DeployRules.WindowsUpdateScript(action.UpdateCategories, action.IncludeDrivers);
                    var result = await ProcessRunner.RunScript(ScriptingShell.WinPS, script, workDir, timeout, cancellationToken);
                    return Evaluate(result, action, [0, 3010], log);
                }
            case DeployActionTypes.Registry:
                {
                    if (!OperatingSystem.IsWindows())
                    {
                        return (false, "registro só no Windows", false);
                    }
                    var (ok, detail) = RegistryAction.Apply(action);
                    return (ok, detail, false);
                }
            default:
                return (false, $"tipo de ação desconhecido ({action.Type})", false);
        }
    }

    /// <summary>Tira as barras de progresso que o winget escreve (linhas com só caracteres de desenho).</summary>
    private static string CleanWingetOutput(string output) =>
        string.Join("\n", output
            .Replace("\r", "\n")
            .Split('\n')
            .Select(x => x.Trim())
            .Where(x => x.Length > 0 && x.Any(char.IsLetterOrDigit) && !x.All(c => c is '-' or '\\' or '|' or '/' or ' ')));

    private static (bool Ok, string Detail, bool RebootRequired) Evaluate(ProcessRunner.Result result, DeployAction action, HashSet<int> codes, RunLog log)
    {
        if (!string.IsNullOrWhiteSpace(result.Output))
        {
            log.Info($"Saída: {Truncate(result.Output.Trim(), DeployLimits.MaxOutputChars)}");
        }
        if (result.TimedOut)
        {
            return (false, $"passou do tempo limite de {action.TimeoutMinutes} min", false);
        }
        if (result.StartError is not null)
        {
            return (false, result.StartError, false);
        }

        var (ok, reason) = DeployRules.EvaluateCommand(result.ExitCode, result.Output, codes, action.OutputContains, action.OutputNotContains);
        var reboot = ok && DeployRules.IsRebootCode(result.ExitCode);
        return (ok, ok ? $"código {result.ExitCode}{(reboot ? ", pede reinício" : "")}" : reason!, reboot);
    }

    // ------------------------------------------------------------------ downloads

    private async Task<string> Download(DeployPackageFile file, string token, RunLog log, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(CacheDir);
        var expected = file.Sha256?.Trim().ToLowerInvariant();
        var key = DeployRules.IsSha256(expected)
            ? expected!
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file.Url ?? file.FileId ?? file.Name))).ToLowerInvariant() + "-url";
        var cached = Path.Combine(CacheDir, key);

        if (File.Exists(cached))
        {
            File.SetLastWriteTimeUtc(cached, DateTime.UtcNow);
            log.Info($"{file.Name}: já estava no computador (cache).");
            return cached;
        }

        string url;
        var useToken = false;
        if (file.Source == DeployFileSources.Upload)
        {
            var host = _configService.GetConnectionInfo().Host?.TrimEnd('/');
            url = $"{host}/api/deploy/files/{Uri.EscapeDataString(file.FileId ?? string.Empty)}";
            useToken = true;
        }
        else
        {
            url = file.Url ?? string.Empty;
        }

        var partial = cached + ".part";
        using var client = _httpFactory.CreateClient();
        client.Timeout = Timeout.InfiniteTimeSpan;

        // Até 5 tentativas, retomando de onde parou (Range).
        Exception? lastError = null;
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var existing = File.Exists(partial) ? new FileInfo(partial).Length : 0;
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (useToken)
                {
                    request.Headers.Add(AppConstants.ExpiringTokenHeaderName, token);
                }
                if (existing > 0)
                {
                    request.Headers.Range = new RangeHeaderValue(existing, null);
                }

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromMinutes(2));
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    File.Delete(partial);
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                {
                    throw new HttpRequestException($"o servidor respondeu {(int)response.StatusCode} ao baixar {file.Name}");
                }

                var append = existing > 0 && response.StatusCode == HttpStatusCode.PartialContent;
                if (existing > 0 && !append)
                {
                    log.Info($"{file.Name}: o servidor não aceita retomar; baixando do início.");
                }

                await using (var target = new FileStream(partial, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                await using (var source = await response.Content.ReadAsStreamAsync(timeoutCts.Token))
                {
                    var buffer = new byte[1 << 16];
                    while (true)
                    {
                        // Sem dados por 2 minutos: conexão travada, tenta de novo.
                        timeoutCts.CancelAfter(TimeSpan.FromMinutes(2));
                        var read = await source.ReadAsync(buffer, timeoutCts.Token);
                        if (read == 0)
                        {
                            break;
                        }
                        await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    }
                }

                var hash = await Sha256Of(partial, cancellationToken);
                if (DeployRules.IsSha256(expected) && !string.Equals(hash, expected, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(partial);
                    throw new InvalidDataException($"{file.Name}: o SHA-256 não confere (arquivo corrompido ou trocado)");
                }

                File.Move(partial, cached, overwrite: true);
                log.Info($"{file.Name}: baixado ({Monitaris.Agent.Services.SystemTools.FileManager.FormatSize(new FileInfo(cached).Length)}, SHA-256 {hash[..12]}…).");
                return cached;
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                log.Warn($"{file.Name}: falha ao baixar (tentativa {attempt}/5): {ex.Message}");
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(60, 5 * attempt)), cancellationToken);
            }
        }

        throw new IOException($"não foi possível baixar {file.Name}: {lastError?.Message}");
    }

    private void CleanupCache()
    {
        try
        {
            if (!Directory.Exists(CacheDir))
            {
                return;
            }
            foreach (var file in new DirectoryInfo(CacheDir).GetFiles())
            {
                if (file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-14))
                {
                    file.Delete();
                }
            }
            foreach (var dir in Directory.Exists(WorkRoot) ? new DirectoryInfo(WorkRoot).GetDirectories() : Array.Empty<DirectoryInfo>())
            {
                if (dir.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-2) && !_active.ContainsKey(dir.Name))
                {
                    dir.Delete(recursive: true);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Deploy cache cleanup failed.");
        }
    }

    // ------------------------------------------------------------------ utilitários

    private static string DescribeCheck(DeployCheck check)
    {
        var label = DeployCheckTypes.Get(check.Type)?.Label ?? check.Type;
        var subject = string.Join(" ", new[] { check.Path, check.Name, check.Value }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return string.IsNullOrWhiteSpace(subject) ? label : $"{label}: {subject}";
    }

    private static long ParseMb(string? value)
    {
        var number = double.Parse((value ?? "0").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture);
        return (long)(number * 1024 * 1024);
    }

    private static async Task<string> Sha256Of(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var dir in Directory.GetDirectories(source))
        {
            CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
        }
    }

    private static void TryMakeExecutable(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute);
        }
        catch
        {
            // Sem chmod: o instalador pode ser chamado pelo bash.
        }
    }

    private static string TailOfMsiLog(string path)
    {
        try
        {
            var lines = File.ReadAllLines(path, Encoding.Unicode);
            if (lines.Length == 0 || lines.All(string.IsNullOrWhiteSpace))
            {
                lines = File.ReadAllLines(path);
            }
            var error = Array.FindLastIndex(lines, x => x.Contains("Return value 3", StringComparison.OrdinalIgnoreCase));
            var start = error >= 0 ? Math.Max(0, error - 20) : Math.Max(0, lines.Length - 30);
            return string.Join("\n", lines.Skip(start).Take(30));
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string SafeName(string value) =>
        new string(value.Where(x => char.IsLetterOrDigit(x) || x == '-').ToArray()) is { Length: > 0 } safe ? safe : "x";

    internal static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";

    private sealed class RunLog
    {
        public List<DeployLogEntry> Entries { get; } = [];

        public void Info(string text) => Add(DeployLogLevels.Info, text);
        public void Warn(string text) => Add(DeployLogLevels.Warning, text);

        public void Add(string level, string text)
        {
            if (Entries.Count >= DeployLimits.MaxLogEntries)
            {
                return;
            }
            Entries.Add(new DeployLogEntry
            {
                At = DateTimeOffset.Now,
                Level = level,
                Text = Truncate(text, DeployLimits.MaxLogTextLength)
            });
        }
    }
}
