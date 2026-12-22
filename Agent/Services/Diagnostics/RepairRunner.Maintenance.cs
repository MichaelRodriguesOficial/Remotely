using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Remotely.Shared.Models.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Remotely.Agent.Services.Diagnostics.DiagnosticHelpers;

namespace Remotely.Agent.Services.Diagnostics;

/// <summary>
/// Reparos de programas (winget), drivers, inicialização, impressão e DNS. A leitura do CBS.log
/// depois do sfc segue a do WinForge (https://github.com/guilhermehenn/winforge, GPLv3).
/// </summary>
internal static partial class RepairRunner
{
    [SupportedOSPlatform("windows")]
    /// <summary>"##DL 3" -> item do 4º driver da lista.</summary>
    private static bool TryDriverStep(string line, string prefix, List<DiagnosticItem> live, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out DiagnosticItem? item)
    {
        item = null;
        if (!line.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }
        var index = line[prefix.Length..].Split(' ')[0];
        if (int.TryParse(index, out var n) && n >= 0 && n < live.Count)
        {
            item = live[n];
            return true;
        }
        return false;
    }

    private static async Task RunMaintenance(DiagnosticTestResult test, DiagnosticRepairs.RepairInfo repair, string target, Func<Task> progress, CancellationToken ct)
    {
        switch (repair.Id)
        {
            case DiagnosticRepairs.ProgramsUpdate:
            {
                var winget = WindowsMaintenance.FindWinget();
                if (winget is null)
                {
                    Step(test, "winget", "Não instalado", DiagnosticStatus.Error, "Instale o Instalador de Aplicativo (App Installer) pela Microsoft Store.");
                    return;
                }

                List<string> ids;
                if (target == DiagnosticRepairs.AllPackages)
                {
                    var (updates, error) = await WindowsMaintenance.ListPackageUpdates(ct);
                    if (updates is null)
                    {
                        Step(test, "Programas com versão nova", error ?? "Não foi possível listar", DiagnosticStatus.Error);
                        return;
                    }
                    ids = updates.Select(x => x.Id).ToList();
                    if (ids.Count == 0)
                    {
                        Step(test, "Programas", "Todos já estão em dia", DiagnosticStatus.Ok);
                        test.Summary = "Nada a atualizar.";
                        return;
                    }
                }
                else
                {
                    ids = [target];
                }

                var ok = 0;
                foreach (var id in ids)
                {
                    Step(test, id, "Atualizando...", DiagnosticStatus.Running);
                    await progress();
                    var (exit, output) = await WindowsMaintenance.RunProcess(winget,
                        ["upgrade", "--id", id, "--exact", "--silent", "--accept-package-agreements", .. WindowsMaintenance.WingetCommon],
                        20 * 60, ct);
                    test.Items.RemoveAt(test.Items.Count - 1);
                    // 0 = ok; 0x8A15002B = já está na versão mais nova.
                    if (exit == 0 || unchecked((uint)exit) == 0x8A15002B)
                    {
                        ok++;
                        Step(test, id, exit == 0 ? "Atualizado" : "Já estava em dia", DiagnosticStatus.Ok);
                    }
                    else
                    {
                        Step(test, id, $"Falhou (código 0x{unchecked((uint)exit):X8})", DiagnosticStatus.Warning,
                            Tail(output) ?? "O programa pode estar aberto ou exigir atualização pelo próprio instalador.");
                    }
                }
                test.Summary = $"{ok} de {ids.Count} programa(s) atualizado(s).";
                break;
            }

            case DiagnosticRepairs.DriversInstall:
            {
                // Passo a passo no painel: procurando -> um item por driver (na fila, baixando,
                // instalando, resultado). Antes era um passo só por até 40 minutos, sem sinal de vida.
                var firstLive = test.Items.Count;
                var searching = Step(test, "Windows Update", "Procurando drivers novos (pode levar alguns minutos)...", DiagnosticStatus.Running);
                await progress();
                var live = new List<DiagnosticItem>();
                async Task OnLine(string line)
                {
                    if (line.StartsWith("##FOUND ", StringComparison.Ordinal))
                    {
                        var titles = JsonSerializer.Deserialize<string[]>(line[8..]) ?? [];
                        searching.Status = DiagnosticStatus.Ok;
                        searching.Value = titles.Length == 0 ? "Nenhum driver novo" : $"{titles.Length} driver(s) encontrado(s)";
                        foreach (var title in titles)
                        {
                            live.Add(Step(test, title, "Na fila", DiagnosticStatus.Pending));
                        }
                    }
                    else if (TryDriverStep(line, "##DL ", live, out var item))
                    {
                        item.Status = DiagnosticStatus.Running;
                        item.Value = "Baixando...";
                    }
                    else if (TryDriverStep(line, "##IN ", live, out item))
                    {
                        item.Status = DiagnosticStatus.Running;
                        item.Value = "Instalando...";
                    }
                    else if (TryDriverStep(line, "##DONE ", live, out item))
                    {
                        item.Status = DiagnosticStatus.Info;
                        item.Value = "Terminado";
                    }
                    else
                    {
                        return;
                    }
                    await progress();
                }
                var (exit, output) = await WindowsMaintenance.RunPowerShellWithProgress(WindowsMaintenance.DriverInstallScript, 60 * 60, OnLine, ct);
                // O resultado final (abaixo) refaz a lista com o que cada driver deu.
                test.Items.RemoveRange(firstLive, test.Items.Count - firstLive);
                var json = WindowsMaintenance.JsonAfterMarker(output);
                if (json is null)
                {
                    Failed(test, "Drivers do Windows Update", exit, output);
                    return;
                }
                using var doc = JsonDocument.Parse(json);
                var count = doc.RootElement.TryGetProperty("Count", out var c) ? c.GetInt32() : 0;
                if (count == 0)
                {
                    Step(test, "Drivers", "Nenhum driver novo", DiagnosticStatus.Ok);
                    test.Summary = "Drivers já estavam em dia.";
                    return;
                }
                var installed = 0;
                if (doc.RootElement.TryGetProperty("Items", out var items))
                {
                    var list = items.ValueKind == JsonValueKind.Array ? items.EnumerateArray().ToList() : [items];
                    foreach (var item in list)
                    {
                        var title = item.TryGetProperty("Title", out var t) ? t.GetString() ?? "Driver" : "Driver";
                        // ResultCode do Windows Update: 2 = ok, 3 = ok com erros, 4 = falhou, 5 = cancelado.
                        var result = item.TryGetProperty("Result", out var r) ? r.GetInt32() : 0;
                        if (result is 2 or 3)
                        {
                            installed++;
                        }
                        Step(test, title, result switch { 2 => "Instalado", 3 => "Instalado com avisos", 4 => "Falhou", 5 => "Cancelado", _ => "Não instalado" },
                            result is 2 ? DiagnosticStatus.Ok : result is 3 ? DiagnosticStatus.Warning : DiagnosticStatus.Error);
                    }
                }
                if (doc.RootElement.TryGetProperty("Reboot", out var reboot) && reboot.ValueKind == JsonValueKind.True)
                {
                    RebootNeeded(test, "Reinicie para concluir a instalação dos drivers.");
                }
                test.Summary = $"{installed} de {count} driver(s) instalado(s).";
                break;
            }

            case DiagnosticRepairs.StartupDisable:
            case DiagnosticRepairs.StartupEnable:
            case DiagnosticRepairs.StartupRemove:
            {
                if (!StartupItemRef.TryDecode(target, out var item))
                {
                    Step(test, "Item", "Inválido", DiagnosticStatus.Error);
                    return;
                }
                try
                {
                    var (ok, message) = WindowsMaintenance.ChangeStartup(item, repair.Id);
                    Step(test, item.Name, message, ok ? DiagnosticStatus.Ok : DiagnosticStatus.Warning);
                    test.Summary = message;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException or System.Security.SecurityException)
                {
                    Step(test, item.Name, "Não foi possível mudar", DiagnosticStatus.Error, ex.Message);
                }
                break;
            }

            case DiagnosticRepairs.PrintSpooler:
            {
                var (stopExit, stopOutput) = await Tool(System32("net.exe"), ["stop", "spooler", "/y"], 60, ct);
                Step(test, "Parar o spooler de impressão", stopExit is 0 or 2 ? "Parado" : $"Código {stopExit}",
                    stopExit is 0 or 2 ? DiagnosticStatus.Ok : DiagnosticStatus.Warning, stopExit is 0 or 2 ? null : Tail(stopOutput));
                var queue = Path.Combine(Environment.SystemDirectory, "spool", "PRINTERS");
                var (files, bytes) = DeleteContents([queue], TimeSpan.Zero, ct);
                Step(test, "Fila de impressão", files == 0 ? "Já estava vazia" : $"{files} arquivo(s) descartado(s), {FormatBytes(bytes)}", DiagnosticStatus.Ok);
                var (startExit, startOutput) = await Tool(System32("net.exe"), ["start", "spooler"], 60, ct);
                if (startExit == 0 || Normalize(startOutput).Contains("already been started") || Normalize(startOutput).Contains("ja foi iniciado"))
                {
                    Step(test, "Ligar o spooler", "Funcionando", DiagnosticStatus.Ok);
                    test.Summary = "Impressão destravada.";
                }
                else
                {
                    Failed(test, "Ligar o spooler", startExit, startOutput);
                }
                break;
            }

            case DiagnosticRepairs.DnsFlush:
            {
                var (exit, output) = await Tool(System32("ipconfig.exe"), ["/flushdns"], 30, ct);
                if (exit == 0)
                {
                    Step(test, "Cache de DNS", "Limpo", DiagnosticStatus.Ok);
                    test.Summary = "Cache de DNS limpo (a conexão não caiu).";
                }
                else
                {
                    Failed(test, "Limpar o cache de DNS", exit, output);
                }
                break;
            }
        }
    }

    /// <summary>
    /// Arquivos que o sfc achou corrompidos e não conseguiu reparar, pelo fim do CBS.log
    /// ("Cannot repair member file [l:...]"nome.dll"...").
    /// </summary>
    private static List<string> SfcUnrepairedFiles()
    {
        try
        {
            var log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Logs", "CBS", "CBS.log");
            if (!File.Exists(log))
            {
                return [];
            }
            using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = Math.Min(stream.Length, 4L * 1024 * 1024);
            stream.Seek(-length, SeekOrigin.End);
            using var reader = new StreamReader(stream);
            var text = reader.ReadToEnd();
            return Regex.Matches(text, @"Cannot repair member file \[l:\d+\{?\d*\}?\]""([^""]+)""", RegexOptions.CultureInvariant)
                .Select(m => m.Groups[1].Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(8)
                .ToList();
        }
        catch
        {
            return [];
        }
    }
}
