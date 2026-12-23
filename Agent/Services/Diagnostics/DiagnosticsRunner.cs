using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using Monitaris.Shared.Models.Diagnostics;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using static Monitaris.Agent.Services.Diagnostics.DiagnosticHelpers;

namespace Monitaris.Agent.Services.Diagnostics;

public interface IDiagnosticsRunner
{
    /// <summary>
    /// Executa os testes pedidos, chamando <paramref name="report"/> a cada mudança
    /// (para o painel mostrar o andamento).
    /// </summary>
    Task Run(string runId, IReadOnlyList<string> tests, string? serverHost, Func<DiagnosticReport, Task> report, CancellationToken cancellationToken);

    /// <summary>
    /// Se o computador reiniciou para o teste de memória, espera o resultado do Windows,
    /// refaz o teste Sistema e conclui a mesma execução.
    /// </summary>
    Task<bool> ResumeMemoryTest(string? serverHost, Func<DiagnosticReport, Task> report, SemaphoreSlim runLock, CancellationToken cancellationToken);

    /// <summary>Executa um reparo da lista fechada <see cref="DiagnosticRepairs"/>.</summary>
    Task RunRepair(string runId, string repairId, string? target, Func<DiagnosticReport, Task> report, CancellationToken cancellationToken);
}

public class DiagnosticsRunner : IDiagnosticsRunner
{
    private readonly ILogger<DiagnosticsRunner> _logger;

    public DiagnosticsRunner(ILogger<DiagnosticsRunner> logger)
    {
        _logger = logger;
    }

    public async Task Run(
        string runId,
        IReadOnlyList<string> tests,
        string? serverHost,
        Func<DiagnosticReport, Task> report,
        CancellationToken cancellationToken)
    {
        var diagnostic = new DiagnosticReport { RunId = runId, StartedAt = DateTimeOffset.Now };

        // Leves primeiro; o teste de memória (que reinicia) sempre por último.
        var ordered = DiagnosticTests.All
            .Where(x => tests.Contains(x.Id))
            .OrderBy(x => x.RequiresRestart)
            .ThenBy(x => x.Heavy)
            .ToList();

        foreach (var info in ordered)
        {
            diagnostic.Tests.Add(new DiagnosticTestResult { Id = info.Id, Name = info.Name, Status = DiagnosticStatus.Pending });
        }
        await report(diagnostic);

        foreach (var test in diagnostic.Tests)
        {
            cancellationToken.ThrowIfCancellationRequested();

            test.Status = DiagnosticStatus.Running;
            test.StartedAt = DateTimeOffset.Now;
            await report(diagnostic);

            // Teste de memória (sempre o último): o computador reinicia e o agente completa
            // esta mesma execução com o resultado quando voltar (ResumeMemoryTest).
            if (test.Id == DiagnosticTests.MemoryTest && OperatingSystem.IsWindows())
            {
                var scheduledAt = DateTimeOffset.Now;
                MemoryTestMarker.Save(diagnostic, scheduledAt);
                if (WindowsDiagnostics.ScheduleMemoryTest(test))
                {
                    await report(diagnostic);
                    return;
                }

                MemoryTestMarker.Delete();
                test.FinishedAt = DateTimeOffset.Now;
                await report(diagnostic);
                continue;
            }

            try
            {
                await RunTest(test, serverHost, cancellationToken);
                if (test.Status == DiagnosticStatus.Running)
                {
                    test.Status = test.Items.Count == 0 ? DiagnosticStatus.Skipped : Worst(test.Items);
                }
                test.Summary ??= DefaultSummary(test);
            }
            catch (OperationCanceledException)
            {
                test.Status = DiagnosticStatus.Skipped;
                test.Summary = "Cancelado.";
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Diagnostic test {test} failed.", test.Id);
                test.Status = DiagnosticStatus.Error;
                test.Summary = $"Falha ao executar o teste: {ex.Message}";
            }
            finally
            {
                test.FinishedAt = DateTimeOffset.Now;
            }

            await report(diagnostic);
        }

        diagnostic.Completed = true;
        diagnostic.FinishedAt = DateTimeOffset.Now;
        await report(diagnostic);
    }

    /// <summary>Desfaz um teste de memória agendado (reinício e inicialização no teste) e esquece o pendente.</summary>
    public static void CancelPendingMemoryTest()
    {
        if (MemoryTestMarker.Load() is null)
        {
            return;
        }

        MemoryTestMarker.Delete();
        if (OperatingSystem.IsWindows())
        {
            var system32 = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32");
            DiagnosticHelpers.Run(System.IO.Path.Combine(system32, "shutdown.exe"), "/a", 15);
            DiagnosticHelpers.Run(System.IO.Path.Combine(system32, "bcdedit.exe"), "/bootsequence {memdiag} /remove", 15);
        }
    }

    public async Task<bool> ResumeMemoryTest(string? serverHost, Func<DiagnosticReport, Task> report, SemaphoreSlim runLock, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows() || MemoryTestMarker.Load() is not { } pending)
        {
            return false;
        }

        var (diagnostic, scheduledAt) = pending;

        // Ainda não reiniciou (ex.: o agente só reconectou): espera o próximo início.
        var bootTime = DateTimeOffset.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
        if (bootTime < scheduledAt && DateTimeOffset.Now - scheduledAt < TimeSpan.FromHours(12))
        {
            return false;
        }

        var memory = diagnostic.Tests.FirstOrDefault(x => x.Id == DiagnosticTests.MemoryTest);
        if (memory is null)
        {
            MemoryTestMarker.Delete();
            return false;
        }

        _logger.LogInformation("Resuming memory test of run {runId}.", diagnostic.RunId);

        // Mostra que o computador voltou enquanto o Windows registra o resultado.
        memory.Summary = "O computador voltou. Aguardando o resultado do Diagnóstico de Memória do Windows...";
        await report(diagnostic);

        // O Windows grava o resultado alguns minutos depois de iniciar (às vezes só após o logon).
        (bool HasErrors, DateTime Time)? result = null;
        var tooOld = DateTimeOffset.Now - scheduledAt > TimeSpan.FromHours(12);
        var deadline = DateTimeOffset.Now.AddMinutes(45);
        while (!tooOld && DateTimeOffset.Now < deadline)
        {
            result = WindowsDiagnostics.ReadMemoryResult(scheduledAt.LocalDateTime);
            if (result is not null)
            {
                break;
            }
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
        }

        await runLock.WaitAsync(cancellationToken);
        try
        {
            memory.Items.Clear();
            if (result is { } found)
            {
                memory.Status = found.HasErrors ? DiagnosticStatus.Error : DiagnosticStatus.Ok;
                memory.Summary = found.HasErrors
                    ? "O Windows encontrou erros na memória RAM."
                    : "Nenhum erro encontrado na memória RAM.";
                memory.Items.Add(Item("Resultado", found.HasErrors ? "Encontrou erros" : "Sem erros",
                    memory.Status, found.HasErrors ? "Memória RAM com defeito: troque o módulo (teste um pente por vez para achar qual)." : null));
                memory.Items.Add(Item("Concluído em", found.Time.ToString("dd/MM/yyyy HH:mm")));
            }
            else
            {
                memory.Status = DiagnosticStatus.Warning;
                memory.Summary = "O computador voltou, mas o Windows não registrou o resultado.";
                memory.Items.Add(Item("Resultado", "Não registrado", DiagnosticStatus.Warning,
                    "O teste pode ter sido cancelado na tela (Esc) ou pulado no início do Windows. Rode de novo se precisar."));
            }
            memory.Items.Add(Item("Reiniciado em", (DateTimeOffset.Now - TimeSpan.FromMilliseconds(Environment.TickCount64)).ToString("dd/MM/yyyy HH:mm")));
            memory.FinishedAt = DateTimeOffset.Now;

            // O teste Sistema rodou antes do reinício: refaz agora (reinício pendente e último teste de memória).
            if (diagnostic.Tests.FirstOrDefault(x => x.Id == DiagnosticTests.System) is { } system)
            {
                system.Items.Clear();
                system.Summary = null;
                system.Status = DiagnosticStatus.Running;
                try
                {
                    await RunTest(system, serverHost, cancellationToken);
                    if (system.Status == DiagnosticStatus.Running)
                    {
                        system.Status = system.Items.Count == 0 ? DiagnosticStatus.Skipped : Worst(system.Items);
                    }
                    system.Summary = $"{DefaultSummary(system)} (refeito depois do reinício)";
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "System test failed after memory test.");
                    system.Status = DiagnosticStatus.Error;
                    system.Summary = $"Falha ao executar o teste: {ex.Message}";
                }
                system.FinishedAt = DateTimeOffset.Now;
            }

            diagnostic.Completed = true;
            diagnostic.FinishedAt = DateTimeOffset.Now;
            await report(diagnostic);
            MemoryTestMarker.Delete();
            return true;
        }
        finally
        {
            runLock.Release();
        }
    }

    public async Task RunRepair(
        string runId,
        string repairId,
        string? target,
        Func<DiagnosticReport, Task> report,
        CancellationToken cancellationToken)
    {
        var diagnostic = new DiagnosticReport { RunId = runId, StartedAt = DateTimeOffset.Now };
        var repair = DiagnosticRepairs.Get(repairId);
        var test = new DiagnosticTestResult
        {
            Id = DiagnosticRepairs.ToTestId(repairId),
            Name = repair?.Name ?? repairId,
            Status = DiagnosticStatus.Running,
            StartedAt = DateTimeOffset.Now
        };
        diagnostic.Tests.Add(test);

        // O servidor já validou; valida de novo para não depender só dele.
        var normalized = repair is null ? null : DiagnosticRepairs.NormalizeTarget(repair, target);
        if (repair is null || normalized is null)
        {
            test.Status = DiagnosticStatus.Error;
            test.Summary = "Reparo ou alvo inválido.";
        }
        else
        {
            await report(diagnostic);
            _logger.LogInformation("Running repair {repair} ({target}). Run: {runId}", repair.Id, normalized, runId);
            try
            {
                await RepairRunner.Run(test, repair, normalized, () => report(diagnostic), cancellationToken);
                if (test.Status == DiagnosticStatus.Running)
                {
                    test.Status = test.Items.Count == 0 ? DiagnosticStatus.Skipped : Worst(test.Items);
                }
                test.Summary ??= test.Status switch
                {
                    DiagnosticStatus.Error => "O reparo não foi concluído. Veja os detalhes abaixo.",
                    DiagnosticStatus.Warning => "Reparo concluído, com pontos de atenção.",
                    DiagnosticStatus.Skipped => "Nada a fazer neste equipamento.",
                    _ => "Reparo concluído."
                };
            }
            catch (OperationCanceledException)
            {
                test.Status = DiagnosticStatus.Error;
                test.Summary = "Tempo limite esgotado ou agente encerrado durante o reparo.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Repair {repair} failed.", repair.Id);
                test.Status = DiagnosticStatus.Error;
                test.Summary = $"Falha ao executar o reparo: {ex.Message}";
            }
        }

        test.FinishedAt = DateTimeOffset.Now;
        diagnostic.Completed = true;
        diagnostic.FinishedAt = DateTimeOffset.Now;
        await report(diagnostic);
    }

    private async Task RunTest(DiagnosticTestResult test, string? serverHost, CancellationToken cancellationToken)
    {
        if (DiagnosticTests.Get(test.Id)?.WindowsOnly == true && !OperatingSystem.IsWindows())
        {
            test.Status = DiagnosticStatus.Skipped;
            test.Summary = "Disponível só no Windows.";
            return;
        }

        switch (test.Id)
        {
            case DiagnosticTests.Health:
                if (OperatingSystem.IsWindows())
                {
                    await Health(test, serverHost, cancellationToken);
                }
                break;

            case DiagnosticTests.Startup:
                if (OperatingSystem.IsWindows())
                {
                    WindowsMaintenance.Startup(test);
                }
                break;

            case DiagnosticTests.Software:
                if (OperatingSystem.IsWindows())
                {
                    await WindowsMaintenance.Software(test, cancellationToken);
                }
                break;

            case DiagnosticTests.Drivers:
                if (OperatingSystem.IsWindows())
                {
                    await WindowsMaintenance.Drivers(test, cancellationToken);
                }
                break;

            case DiagnosticTests.Disks:
                if (OperatingSystem.IsWindows())
                {
                    WindowsDiagnostics.Disks(test);
                }
                else if (OperatingSystem.IsLinux())
                {
                    LinuxDiagnostics.Disks(test);
                }
                FreeSpace(test);
                if (DiskHealth.Summarize(test.Items) is { } diskSummary)
                {
                    var diskGroups = test.Items.Where(x => x.Label == DiskHealth.VerdictLabel).Select(x => x.Group).ToHashSet();
                    var volumeAlerts = test.Items.Count(x => !diskGroups.Contains(x.Group) &&
                        x.Status is DiagnosticStatus.Warning or DiagnosticStatus.Error);
                    test.Summary = volumeAlerts > 0 ? $"{diskSummary} {volumeAlerts} alerta(s) de espaço." : diskSummary;
                }
                break;

            case DiagnosticTests.Battery:
                var hasBattery = OperatingSystem.IsWindows() ? WindowsDiagnostics.Battery(test)
                    : OperatingSystem.IsLinux() && LinuxDiagnostics.Battery(test);
                if (!hasBattery)
                {
                    test.Status = DiagnosticStatus.Skipped;
                    test.Summary = "Sem bateria (computador de mesa ou servidor).";
                }
                break;

            case DiagnosticTests.Devices:
                if (OperatingSystem.IsWindows())
                {
                    WindowsDiagnostics.Devices(test);
                }
                else if (OperatingSystem.IsLinux())
                {
                    LinuxDiagnostics.Devices(test);
                }
                break;

            case DiagnosticTests.Network:
                await Network(test, serverHost, cancellationToken);
                break;

            case DiagnosticTests.System:
                Uptime(test);
                if (OperatingSystem.IsWindows())
                {
                    WindowsDiagnostics.SystemHealth(test);
                }
                else if (OperatingSystem.IsLinux())
                {
                    LinuxDiagnostics.SystemHealth(test);
                }
                break;

            case DiagnosticTests.DiskSpeed:
                await DiskSpeed(test, cancellationToken);
                break;

            case DiagnosticTests.CpuStress:
                await CpuStress(test, TimeSpan.FromSeconds(60), cancellationToken);
                break;

            case DiagnosticTests.MemoryTest:
                // No Windows, Run agenda o teste antes de chegar aqui.
                test.Status = DiagnosticStatus.Skipped;
                test.Summary = "Disponível só no Windows. No Linux, use o memtest86+ no menu de inicialização.";
                break;
        }
    }

    // -----------------------------------------------------------------
    // Nota de saúde
    // -----------------------------------------------------------------

    private sealed record HealthStep(string Label, int Weight, DiagnosticStatus Status, string Value, string? Hint, string? Repair = null, string? Target = null);

    /// <summary>
    /// Confere o computador em 10 etapas, cada uma com um peso, e dá uma nota de 0 a 100 (ideia da
    /// verificação do WinForge, https://github.com/guilhermehenn/winforge). Etapas sem dados saem da conta.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task Health(DiagnosticTestResult test, string? serverHost, CancellationToken ct)
    {
        async Task<DiagnosticTestResult> Sub(string id)
        {
            var sub = new DiagnosticTestResult { Id = id, Name = DiagnosticTests.Get(id)?.Name ?? id, Status = DiagnosticStatus.Running };
            try
            {
                await RunTest(sub, serverHost, ct);
                if (sub.Status == DiagnosticStatus.Running)
                {
                    sub.Status = sub.Items.Count == 0 ? DiagnosticStatus.Skipped : Worst(sub.Items);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Health step {test} failed.", id);
                sub.Status = DiagnosticStatus.Skipped;
            }
            return sub;
        }

        static DiagnosticItem? FirstRepair(IEnumerable<DiagnosticItem> items) =>
            items.Where(x => x.Status is DiagnosticStatus.Warning or DiagnosticStatus.Error && x.Repair is not null)
                .OrderByDescending(x => x.Status)
                .FirstOrDefault();

        static string Problems(IEnumerable<DiagnosticItem> items) =>
            string.Join("; ", items.Where(x => x.Status is DiagnosticStatus.Warning or DiagnosticStatus.Error)
                .Take(3).Select(x => string.IsNullOrWhiteSpace(x.Group) ? $"{x.Label}: {x.Value}" : $"{x.Group} · {x.Label}: {x.Value}"));

        var steps = new List<HealthStep>();

        // 1. Discos (saúde e espaço)
        var disks = await Sub(DiagnosticTests.Disks);
        {
            var repair = FirstRepair(disks.Items);
            steps.Add(new HealthStep("Discos", 20, disks.Status, disks.Summary ?? DefaultSummary(disks),
                disks.Status is DiagnosticStatus.Ok ? null : Problems(disks.Items), repair?.Repair, repair?.RepairTarget));
        }

        // 2. Telas azuis (30 dias) e 3. Dispositivos com erro
        try
        {
            var screens = WindowsMaintenance.BlueScreens(30);
            var status = screens.Count >= 3 ? DiagnosticStatus.Error : screens.Count >= 1 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok;
            string? hint = null;
            string? repair = null;
            if (screens.Count > 0)
            {
                var (cause, advice, causeRepair) = WindowsMaintenance.DescribeCause(WindowsMaintenance.MainCause(screens)!);
                hint = $"Causa provável: {cause}. {advice}";
                repair = DiagnosticRepairs.Get(causeRepair)?.Target == RepairTargetKind.None ? causeRepair : null;
            }
            steps.Add(new HealthStep("Telas azuis (30 dias)", 15, status, screens.Count == 0 ? "Nenhuma" : $"{screens.Count} tela(s) azul(is)", hint, repair));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read blue screens.");
        }

        var devices = await Sub(DiagnosticTests.Devices);
        {
            var problems = devices.Items.Where(x => x.Group == "Dispositivos com problema").ToList();
            var status = problems.Count == 0 ? DiagnosticStatus.Skipped : Worst(problems);
            var bad = problems.Count(x => x.Status is DiagnosticStatus.Warning or DiagnosticStatus.Error);
            var repair = FirstRepair(problems);
            steps.Add(new HealthStep("Dispositivos com erro", 5, status, bad == 0 ? "Nenhum" : $"{bad} dispositivo(s)",
                bad == 0 ? null : Problems(problems), repair?.Repair, repair?.RepairTarget));
        }

        // 4. Proteção e 5. Windows (reinício pendente, atualizações, ativação)
        var system = new DiagnosticTestResult { Id = DiagnosticTests.System, Name = "Sistema", Status = DiagnosticStatus.Running };
        try
        {
            WindowsDiagnostics.SystemHealth(system);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "System checks failed.");
        }
        {
            var protection = system.Items.Where(x => x.Label.StartsWith("Antivírus") || x.Label.StartsWith("Firewall")).ToList();
            if (protection.Count > 0)
            {
                var status = Worst(protection);
                var repair = FirstRepair(protection);
                steps.Add(new HealthStep("Proteção (antivírus e firewall)", 15, status,
                    status == DiagnosticStatus.Ok ? "Ligada e atualizada" : "Com problema", status == DiagnosticStatus.Ok ? null : Problems(protection), repair?.Repair, repair?.RepairTarget));
            }
            var windows = system.Items.Where(x => !protection.Contains(x) && !x.Label.StartsWith("BitLocker") &&
                                                  !x.Label.StartsWith("Último teste") && x.Label != "Tempo ligado").ToList();
            if (windows.Count > 0)
            {
                var status = Worst(windows);
                var repair = FirstRepair(windows);
                steps.Add(new HealthStep("Windows (reinício, atualizações, ativação)", 10, status,
                    status == DiagnosticStatus.Ok ? "Em dia" : "Com pendências", status == DiagnosticStatus.Ok ? null : Problems(windows), repair?.Repair, repair?.RepairTarget));
            }
        }

        // 6. Programas desatualizados (winget)
        try
        {
            // Na nota, o winget tem no máximo 45 s; se demorar mais, a etapa fica de fora.
            var (updates, _) = await WindowsMaintenance.ListPackageUpdates(ct, 45);
            if (updates is not null)
            {
                var status = updates.Count > 15 ? DiagnosticStatus.Error : updates.Count > 0 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok;
                steps.Add(new HealthStep("Programas desatualizados", 10, status, updates.Count == 0 ? "Todos em dia" : $"{updates.Count} programa(s)",
                    updates.Count == 0 ? null : string.Join(", ", updates.Take(5).Select(x => x.Name)) + (updates.Count > 5 ? "…" : ""),
                    updates.Count == 0 ? null : DiagnosticRepairs.ProgramsUpdate, updates.Count == 0 ? null : DiagnosticRepairs.AllPackages));
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "winget check failed.");
        }

        // 7. Inicialização
        try
        {
            var (enabled, orphans) = WindowsMaintenance.StartupCounts();
            var status = enabled > 25 ? DiagnosticStatus.Error : enabled > 15 || orphans > 0 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok;
            steps.Add(new HealthStep("Inicialização", 5, status, $"{enabled} programa(s){(orphans > 0 ? $", {orphans} órfão(s)" : "")}",
                status == DiagnosticStatus.Ok ? null : "Rode o teste Inicialização para desligar o que não precisa abrir com o Windows."));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Startup check failed.");
        }

        // 8. Arquivos temporários
        {
            var bytes = TempBytes();
            var gb = bytes / (double)(1L << 30);
            var status = gb > 8 ? DiagnosticStatus.Error : gb > 2 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok;
            steps.Add(new HealthStep("Arquivos temporários", 5, status, gb >= 1 ? $"{gb:0.0} GB".Replace(',', '.') : $"{bytes / (1L << 20)} MB",
                status == DiagnosticStatus.Ok ? null : "A limpeza de disco libera esse espaço.", status == DiagnosticStatus.Ok ? null : DiagnosticRepairs.Cleanup));
        }

        // 9. Memória em uso
        try
        {
            var os = Wmi("SELECT FreePhysicalMemory, TotalVisibleMemorySize FROM Win32_OperatingSystem").FirstOrDefault();
            var free = ToLong(Get(os, "FreePhysicalMemory")) ?? 0;
            var total = ToLong(Get(os, "TotalVisibleMemorySize")) ?? 0;
            if (total > 0)
            {
                var used = 100.0 * (total - free) / total;
                var status = used > 97 ? DiagnosticStatus.Error : used > 90 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok;
                steps.Add(new HealthStep("Memória em uso", 5, status, $"{used:0}% de {total / 1024.0 / 1024.0:0.#} GB".Replace(',', '.'),
                    status == DiagnosticStatus.Ok ? null : "Pouca memória livre: veja os processos pesados ou reinicie."));
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Memory check failed.");
        }

        // 10. Tempo ligado
        {
            var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
            var status = uptime.TotalDays > 30 ? DiagnosticStatus.Error : uptime.TotalDays > 14 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok;
            steps.Add(new HealthStep("Tempo ligado", 10, status, FormatDuration(uptime),
                status == DiagnosticStatus.Ok ? null : "Reiniciar conclui atualizações e libera memória.", status == DiagnosticStatus.Ok ? null : DiagnosticRepairs.Reboot,
                status == DiagnosticStatus.Ok ? null : "5"));
        }

        var counted = steps.Where(x => x.Status is DiagnosticStatus.Ok or DiagnosticStatus.Warning or DiagnosticStatus.Error).ToList();
        var possible = counted.Sum(x => x.Weight);
        var points = counted.Sum(x => x.Status switch
        {
            DiagnosticStatus.Ok => x.Weight,
            DiagnosticStatus.Warning => x.Weight / 2.0,
            _ => 0.0
        });

        foreach (var step in steps)
        {
            var earned = step.Status switch
            {
                DiagnosticStatus.Ok => step.Weight,
                DiagnosticStatus.Warning => step.Weight / 2.0,
                DiagnosticStatus.Error => 0.0,
                _ => (double?)null
            };
            var item = Item(step.Label, earned is null ? $"Sem dados · {step.Value}" : $"{earned:0.#}/{step.Weight} · {step.Value}".Replace(',', '.'),
                earned is null ? DiagnosticStatus.Info : step.Status, step.Hint, "Etapas");
            if (step.Repair is not null)
            {
                item.WithRepair(step.Repair, step.Target);
            }
            test.Items.Add(item);
        }

        if (possible == 0)
        {
            test.Status = DiagnosticStatus.Skipped;
            test.Summary = "Não foi possível avaliar o computador.";
            return;
        }

        var score = (int)Math.Round(points / possible * 100);
        test.Score = score;
        var verdict = score >= 85 ? "ótima" : score >= 70 ? "boa" : score >= 50 ? "regular" : "ruim";
        test.Status = score >= 85 ? DiagnosticStatus.Ok : score >= 50 ? DiagnosticStatus.Warning : DiagnosticStatus.Error;
        var worst = steps.Where(x => x.Status is DiagnosticStatus.Error or DiagnosticStatus.Warning)
            .OrderBy(x => x.Status == DiagnosticStatus.Error ? 0 : 1).ThenByDescending(x => x.Weight)
            .Take(2).Select(x => x.Label.Split(" (")[0].ToLowerInvariant()).ToList();
        test.Summary = $"Nota {score} de 100 ({verdict})" + (worst.Count > 0 ? $". Pesam: {string.Join(" e ", worst)}." : ".");
    }

    /// <summary>Tamanho das pastas temporárias (Windows e de cada perfil), com limite de arquivos lidos.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static long TempBytes()
    {
        var dirs = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp") };
        var users = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "Users");
        try
        {
            // Sem seguir links do usuário (poderiam levar a outra pasta ou a um compartilhamento de rede).
            dirs.AddRange(Directory.EnumerateDirectories(users)
                .Select(x => (Profile: x, Temp: Path.Combine(x, "AppData", "Local", "Temp")))
                .Where(x => SafeFileDelete.IsPlainPath(x.Profile, x.Temp))
                .Select(x => x.Temp));
        }
        catch
        {
            // Sem acesso: conta só a do Windows.
        }
        long total = 0;
        var files = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var dir in dirs)
        {
            try
            {
                foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*", options))
                {
                    total += file.Length;
                    if (++files > 200_000)
                    {
                        return total;
                    }
                }
            }
            catch
            {
                // Pasta sumiu ou sem acesso.
            }
        }
        return total;
    }

    private static string DefaultSummary(DiagnosticTestResult test)
    {
        var errors = test.Items.Count(x => x.Status == DiagnosticStatus.Error);
        var warnings = test.Items.Count(x => x.Status == DiagnosticStatus.Warning);
        return test.Status switch
        {
            DiagnosticStatus.Error => $"{errors} problema(s) encontrado(s){(warnings > 0 ? $" e {warnings} alerta(s)" : "")}.",
            DiagnosticStatus.Warning => $"{warnings} ponto(s) de atenção.",
            DiagnosticStatus.Skipped => "Sem dados para este equipamento.",
            _ => "Tudo certo."
        };
    }

    // -----------------------------------------------------------------
    // Espaço livre e tempo ligado (todos os sistemas)
    // -----------------------------------------------------------------

    private static void FreeSpace(DiagnosticTestResult test)
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed || drive.TotalSize < 1024L * 1024 * 1024)
                {
                    continue;
                }
                var mount = drive.RootDirectory.FullName;
                if (!OperatingSystem.IsWindows() && (mount.StartsWith("/snap") || mount.StartsWith("/boot") || mount.StartsWith("/run")))
                {
                    continue;
                }

                var freePercent = 100.0 * drive.AvailableFreeSpace / drive.TotalSize;
                var freeGb = drive.AvailableFreeSpace / 1024.0 / 1024 / 1024;
                var item = Item(
                    $"Espaço livre em {mount.TrimEnd('\\')}",
                    $"{freeGb:0.0} GB ({freePercent:0}%)".Replace(',', '.'),
                    freePercent < 5 ? DiagnosticStatus.Error : freePercent < 10 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok,
                    freePercent < 10 ? "Pouco espaço deixa o sistema lento e impede atualizações." : null,
                    "Volumes");
                var isSystemVolume = OperatingSystem.IsWindows()
                    ? string.Equals(Path.GetPathRoot(Environment.SystemDirectory), mount, StringComparison.OrdinalIgnoreCase)
                    : mount == "/";
                if (freePercent < 10 && isSystemVolume)
                {
                    item.WithRepair(DiagnosticRepairs.Cleanup);
                }
                test.Items.Add(item);
            }
            catch
            {
                // Unidade indisponível.
            }
        }
    }

    private static void Uptime(DiagnosticTestResult test)
    {
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var item = Item(
            "Tempo ligado",
            FormatDuration(uptime),
            uptime.TotalDays > 30 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok,
            uptime.TotalDays > 30 ? "Muito tempo sem reiniciar: atualizações e memória podem ficar pendentes." : null);
        if (uptime.TotalDays > 30)
        {
            item.WithRepair(DiagnosticRepairs.Reboot);
        }
        test.Items.Add(item);
    }

    // -----------------------------------------------------------------
    // Rede
    // -----------------------------------------------------------------

    private async Task Network(DiagnosticTestResult test, string? serverHost, CancellationToken cancellationToken)
    {
        var active = NetworkInterface.GetAllNetworkInterfaces()
            .Where(x => x.OperationalStatus == OperationalStatus.Up &&
                        x.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                        x.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
            .ToList();

        if (active.Count == 0)
        {
            test.Status = DiagnosticStatus.Error;
            test.Summary = "Nenhuma rede com gateway ativa.";
            return;
        }

        var nic = active[0];
        var isWifi = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
        var gateway = nic.GetIPProperties().GatewayAddresses
            .First(g => g.Address.AddressFamily == AddressFamily.InterNetwork).Address;

        test.Items.Add(Item("Interface", $"{nic.Name} ({(isWifi ? "Wi-Fi" : "cabo")})", group: "Conexão"));
        try
        {
            // Interfaces virtuais informam valores absurdos (ex.: 4 bilhões de Mbps).
            if (nic.Speed > 0 && nic.Speed <= 400_000_000_000)
            {
                var mbps = nic.Speed / 1_000_000;
                test.Items.Add(Item("Velocidade do link", mbps >= 1000 ? $"{mbps / 1000.0:0.#} Gbps".Replace(',', '.') : $"{mbps} Mbps",
                    !isWifi && mbps < 1000 ? DiagnosticStatus.Warning : DiagnosticStatus.Info,
                    !isWifi && mbps < 1000 ? "Cabo ou porta do switch negociando abaixo de 1 Gbps: verifique cabo e porta." : null,
                    "Conexão"));
            }
        }
        catch
        {
            // Velocidade indisponível.
        }

        if (isWifi)
        {
            var signal = OperatingSystem.IsWindows() ? WindowsDiagnostics.WifiSignal()
                : OperatingSystem.IsLinux() ? LinuxDiagnostics.WifiSignal() : null;
            if (int.TryParse(signal, out var percent))
            {
                test.Items.Add(Item("Sinal do Wi-Fi", $"{percent}%",
                    percent < 40 ? DiagnosticStatus.Error : percent < 60 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok,
                    percent < 60 ? "Sinal fraco: aproxime do roteador ou use cabo." : null, "Conexão"));
            }
        }

        await PingTarget(test, "Gateway", gateway, isWifi ? 30 : 10, cancellationToken);
        await PingTarget(test, $"{InternetPingLabel} (1.1.1.1)", IPAddress.Parse("1.1.1.1"), 150, cancellationToken);
        await PingTarget(test, $"{InternetPingLabel} (8.8.8.8)", IPAddress.Parse("8.8.8.8"), 150, cancellationToken);

        // DNS.
        var dnsWatch = Stopwatch.StartNew();
        try
        {
            using var dnsCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            dnsCts.CancelAfter(TimeSpan.FromSeconds(5));
            var addresses = await Dns.GetHostAddressesAsync("www.microsoft.com", dnsCts.Token);
            dnsWatch.Stop();
            test.Items.Add(Item("Resolução de nomes (DNS)", $"{dnsWatch.ElapsedMilliseconds} ms",
                dnsWatch.ElapsedMilliseconds > 500 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok,
                dnsWatch.ElapsedMilliseconds > 500 ? "DNS lento." : null, "Testes"));
        }
        catch
        {
            test.Items.Add(Item("Resolução de nomes (DNS)", "Falhou", DiagnosticStatus.Error, "O computador não consegue resolver nomes. Verifique o DNS.", "Testes")
                .WithRepair(DiagnosticRepairs.NetworkFlush));
        }

        // Servidor do Monitaris (TCP, porque ICMP costuma ser bloqueado).
        if (!string.IsNullOrWhiteSpace(serverHost) && Uri.TryCreate(serverHost, UriKind.Absolute, out var serverUri))
        {
            var times = new List<long>();
            for (var i = 0; i < 3; i++)
            {
                try
                {
                    using var client = new TcpClient();
                    var watch = Stopwatch.StartNew();
                    using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    connectCts.CancelAfter(TimeSpan.FromSeconds(5));
                    await client.ConnectAsync(serverUri.Host, serverUri.Port, connectCts.Token);
                    times.Add(watch.ElapsedMilliseconds);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // Tempo esgotado.
                }
                catch (SocketException)
                {
                    // Sem conexão.
                }
            }

            test.Items.Add(times.Count == 0
                ? Item("Servidor do Monitaris", "Sem conexão", DiagnosticStatus.Error, group: "Testes")
                : Item("Servidor do Monitaris", $"{times.Average():0} ms ({serverUri.Host})",
                    times.Average() > 300 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok, group: "Testes"));

            // Se o servidor responde mas nenhum ping à internet volta, o ICMP está bloqueado
            // (firewall da empresa), não é falta de conexão.
            var internetPings = test.Items.Where(x => x.Label.StartsWith(InternetPingLabel, StringComparison.Ordinal)).ToList();
            if (times.Count > 0 && internetPings.Count > 0 && internetPings.All(x => x.Status == DiagnosticStatus.Error))
            {
                foreach (var item in internetPings)
                {
                    item.Status = DiagnosticStatus.Info;
                    item.Hint = "O firewall da rede bloqueia ping; a conexão com o servidor funciona.";
                }
            }
        }
    }

    /// <summary>Início do rótulo dos pings de internet; usado para achá-los no resultado.</summary>
    private const string InternetPingLabel = "Internet";

    private static async Task PingTarget(DiagnosticTestResult test, string label, IPAddress address, int warnLatencyMs, CancellationToken cancellationToken)
    {
        const int count = 10;
        var times = new List<long>();
        using var ping = new Ping();
        for (var i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var reply = await ping.SendPingAsync(address, 1000);
                if (reply.Status == IPStatus.Success)
                {
                    times.Add(reply.RoundtripTime);
                }
            }
            catch (PingException)
            {
                // Conta como perdido.
            }
            await Task.Delay(100, cancellationToken);
        }

        var loss = 100.0 * (count - times.Count) / count;
        if (times.Count == 0)
        {
            test.Items.Add(Item(label, $"Sem resposta ({address})", DiagnosticStatus.Error,
                "Pode ser bloqueio de ping no firewall ou falta de conexão.", "Testes"));
            return;
        }

        var average = times.Average();
        var status = loss >= 20 ? DiagnosticStatus.Error
            : loss > 0 || average > warnLatencyMs ? DiagnosticStatus.Warning
            : DiagnosticStatus.Ok;

        test.Items.Add(Item(
            label,
            $"{average:0} ms em média (máx. {times.Max()} ms), perda de {loss:0}%",
            status,
            loss > 0 ? "Pacotes perdidos: cabo, Wi-Fi ou equipamento de rede com problema." :
                average > warnLatencyMs ? "Latência alta." : null,
            "Testes"));
    }

    // -----------------------------------------------------------------
    // Velocidade do disco
    // -----------------------------------------------------------------

    private async Task DiskSpeed(DiagnosticTestResult test, CancellationToken cancellationToken)
    {
        var directory = OperatingSystem.IsWindows()
            ? Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "Windows", "Temp")
            : "/var/tmp";
        if (!Directory.Exists(directory))
        {
            directory = Path.GetTempPath();
        }

        var drive = new DriveInfo(Path.GetPathRoot(directory) ?? directory);
        const long maxSize = 1024L * 1024 * 1024;
        var size = Math.Min(maxSize, drive.AvailableFreeSpace / 10);
        const int blockSize = 4 * 1024 * 1024;
        size -= size % blockSize;
        if (size < 64L * 1024 * 1024)
        {
            test.Status = DiagnosticStatus.Skipped;
            test.Summary = "Pouco espaço livre para o teste.";
            return;
        }

        var path = Path.Combine(directory, $"monitaris-disk-test-{Guid.NewGuid():N}.tmp");

        // Buffer alinhado em 4 KB (exigência da escrita sem cache do Windows).
        var raw = GC.AllocateUninitializedArray<byte>(blockSize + 4096, pinned: true);
        var address = Marshal.UnsafeAddrOfPinnedArrayElement(raw, 0).ToInt64();
        var offset = (int)((4096 - address % 4096) % 4096);
        var buffer = raw.AsMemory(offset, blockSize);
        Random.Shared.NextBytes(buffer.Span);

        // 0x20000000 = FILE_FLAG_NO_BUFFERING: mede o disco, não a memória.
        var options = OperatingSystem.IsWindows()
            ? FileOptions.WriteThrough | (FileOptions)0x20000000
            : FileOptions.WriteThrough;

        try
        {
            double writeSeconds;
            using (var handle = File.OpenHandle(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, options, size))
            {
                var watch = Stopwatch.StartNew();
                for (long position = 0; position < size; position += blockSize)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await RandomAccess.WriteAsync(handle, buffer, position, cancellationToken);
                }
                watch.Stop();
                writeSeconds = watch.Elapsed.TotalSeconds;
            }

            var cacheDropped = OperatingSystem.IsWindows() || (OperatingSystem.IsLinux() && DropFileCache(path));

            double readSeconds;
            using (var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.None,
                       OperatingSystem.IsWindows() ? (FileOptions)0x20000000 : FileOptions.SequentialScan))
            {
                var watch = Stopwatch.StartNew();
                for (long position = 0; position < size; position += blockSize)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await RandomAccess.ReadAsync(handle, buffer, position, cancellationToken);
                }
                watch.Stop();
                readSeconds = watch.Elapsed.TotalSeconds;
            }

            var megabytes = size / 1024.0 / 1024;
            var write = megabytes / Math.Max(writeSeconds, 0.001);
            var read = megabytes / Math.Max(readSeconds, 0.001);

            test.Items.Add(Item("Arquivo de teste", $"{megabytes:0} MB em {directory}"));
            test.Items.Add(Item("Escrita sequencial", $"{write:0} MB/s",
                write < 20 ? DiagnosticStatus.Error : write < 60 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok,
                write < 60 ? "Disco lento. SSDs costumam passar de 300 MB/s e HDs de 80 MB/s." : null));
            test.Items.Add(Item("Leitura sequencial", $"{read:0} MB/s{(cacheDropped ? "" : " (pode incluir cache)")}",
                read < 30 ? DiagnosticStatus.Error : read < 80 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok,
                read < 80 ? "Disco lento. SSDs costumam passar de 400 MB/s e HDs de 100 MB/s." : null));
            test.Summary = $"Escrita {write:0} MB/s, leitura {read:0} MB/s.";
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Unable to delete disk test file {path}.", path);
            }
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int PosixFadvise(int fd, long offset, long len, int advice);

    private bool DropFileCache(string path)
    {
        try
        {
            IntPtr library = IntPtr.Zero;
            foreach (var name in new[] { "libc.so.6", "libc.so", "libc" })
            {
                if (NativeLibrary.TryLoad(name, out library))
                {
                    break;
                }
            }
            if (library == IntPtr.Zero || !NativeLibrary.TryGetExport(library, "posix_fadvise", out var export))
            {
                return false;
            }

            var fadvise = Marshal.GetDelegateForFunctionPointer<PosixFadvise>(export);
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read);
            var added = false;
            try
            {
                handle.DangerousAddRef(ref added);
                // 4 = POSIX_FADV_DONTNEED: tira o arquivo do cache para a leitura ir ao disco.
                return fadvise((int)handle.DangerousGetHandle(), 0, 0, 4) == 0;
            }
            finally
            {
                if (added)
                {
                    handle.DangerousRelease();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "posix_fadvise unavailable.");
            return false;
        }
    }

    // -----------------------------------------------------------------
    // Estresse de CPU
    // -----------------------------------------------------------------

    private async Task CpuStress(DiagnosticTestResult test, TimeSpan duration, CancellationToken cancellationToken)
    {
        (double? Mhz, double? BaseMhz) ReadFrequency() =>
            OperatingSystem.IsWindows() ? WindowsDiagnostics.CpuFrequency()
            : OperatingSystem.IsLinux() ? LinuxDiagnostics.CpuFrequency()
            : (null, null);

        double? ReadTemperature() =>
            OperatingSystem.IsWindows() ? WindowsDiagnostics.CpuTemperature()
            : OperatingSystem.IsLinux() ? LinuxDiagnostics.CpuTemperature()
            : null;

        var (idleMhz, baseMhz) = ReadFrequency();
        var idleTemperature = ReadTemperature();

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var counters = new long[Environment.ProcessorCount];
        var threads = new List<Thread>();
        for (var i = 0; i < counters.Length; i++)
        {
            var index = i;
            var thread = new Thread(() =>
            {
                double value = index + 1.5;
                long iterations = 0;
                while (!stop.IsCancellationRequested)
                {
                    for (var j = 0; j < 10_000; j++)
                    {
                        value = Math.Sqrt(value * 1.000001 + j) + Math.Sin(value);
                    }
                    iterations++;
                }
                counters[index] = iterations + (value > double.MaxValue ? 1 : 0);
            })
            {
                IsBackground = true,
                Name = $"Monitaris CPU stress {i}"
            };
            threads.Add(thread);
        }

        var watch = Stopwatch.StartNew();
        threads.ForEach(x => x.Start());

        var samples = new List<double>();
        var temperatures = new List<double>();
        try
        {
            // Os primeiros segundos de carga podem usar turbo; amostras a cada 3 s.
            while (watch.Elapsed < duration)
            {
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
                if (ReadFrequency().Mhz is { } mhz)
                {
                    samples.Add(mhz);
                }
                if (ReadTemperature() is { } temperature)
                {
                    temperatures.Add(temperature);
                }
            }
        }
        finally
        {
            stop.Cancel();
            threads.ForEach(x => x.Join(TimeSpan.FromSeconds(5)));
            watch.Stop();
        }

        var score = counters.Sum() / Math.Max(watch.Elapsed.TotalSeconds, 1);
        test.Items.Add(Item("Duração", $"{watch.Elapsed.TotalSeconds:0} s com {counters.Length} threads a 100%"));
        test.Items.Add(Item("Pontuação", $"{score:0} blocos/s (compare com execuções anteriores)"));

        if (idleMhz is { } idle)
        {
            test.Items.Add(Item("Frequência em repouso", $"{idle:0} MHz"));
        }

        if (samples.Count > 0)
        {
            var average = samples.Average();
            var minimum = samples.Min();
            var throttled = baseMhz is > 0 && minimum < baseMhz.Value * 0.6;
            test.Items.Add(Item("Frequência sob carga", $"{average:0} MHz em média, mínima {minimum:0} MHz{(baseMhz is > 0 ? $" (base {baseMhz:0} MHz)" : "")}",
                throttled ? DiagnosticStatus.Warning : DiagnosticStatus.Ok,
                throttled ? "A frequência caiu muito sob carga (throttling): superaquecimento, poeira, pasta térmica ou plano de energia." : null));
        }

        if (temperatures.Count > 0)
        {
            var max = temperatures.Max();
            test.Items.Add(Item("Temperatura máxima", $"{max:0} °C{(idleTemperature is { } t ? $" (em repouso {t:0} °C)" : "")}",
                max >= 95 ? DiagnosticStatus.Error : max >= 90 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok,
                max >= 90 ? "Temperatura alta: limpe o cooler e verifique a pasta térmica." : null));
        }
        else
        {
            test.Items.Add(Item("Temperatura", "Não informada por este equipamento"));
        }
    }
}
