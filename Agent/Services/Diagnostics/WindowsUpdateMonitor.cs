using Monitaris.Shared.Models.Diagnostics;
using System;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using static Monitaris.Agent.Services.Diagnostics.DiagnosticHelpers;

namespace Monitaris.Agent.Services.Diagnostics;

/// <summary>
/// Acompanha o Windows Update por fora do script enquanto um reparo demorado roda: tempo,
/// quanto já foi baixado, o último evento do Windows Update e se o instalador do Windows está
/// trabalhando. Assim o painel mostra sinal de vida (e avisa quando parece parado).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsUpdateMonitor
{
    private const string WuLog = "Microsoft-Windows-WindowsUpdateClient/Operational";
    private static readonly string DownloadDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SoftwareDistribution", "Download");
    private static readonly string[] InstallerProcesses = ["TiWorker", "TrustedInstaller", "DrvInst", "MoUsoCoreWorker", "wuauclt"];

    /// <summary>Sem evento novo, sem download e sem instalador ativo por esse tempo: avisa que parece parado.</summary>
    private static readonly TimeSpan IdleWarning = TimeSpan.FromMinutes(10);

    private readonly DateTimeOffset _startedAt = DateTimeOffset.Now;
    private readonly long _downloadStart = FolderSize(DownloadDir);
    private long _lastDownload;
    private int _lastEventCount;
    private DateTimeOffset _lastActivity = DateTimeOffset.Now;

    public WindowsUpdateMonitor()
    {
        _lastDownload = _downloadStart;
    }

    public DiagnosticItem Progress { get; } = Item("Andamento", "Começando...", DiagnosticStatus.Running);
    public DiagnosticItem Downloaded { get; } = Item("Baixado até agora", "0 MB");
    public DiagnosticItem LastEvent { get; } = Item("Último aviso do Windows Update", "Nenhum ainda");
    public DiagnosticItem Installer { get; } = Item("Instalador do Windows", "Parado");

    public DiagnosticItem[] Items => [Progress, Downloaded, LastEvent, Installer];

    /// <summary>Lê o estado atual e atualiza os itens (chamar a cada ~20 s).</summary>
    public void Refresh()
    {
        var now = DateTimeOffset.Now;
        var activity = false;

        var size = FolderSize(DownloadDir);
        if (size > _lastDownload + 512 * 1024)
        {
            activity = true;
        }
        _lastDownload = Math.Max(_lastDownload, size);
        var downloadedMb = Math.Max(0, _lastDownload - _downloadStart) / 1024d / 1024d;
        Downloaded.Value = downloadedMb < 1 ? "menos de 1 MB" : $"{downloadedMb:N0} MB";

        var (count, last, lastTime, failures) = ReadEvents(_startedAt);
        if (count > _lastEventCount)
        {
            activity = true;
            _lastEventCount = count;
        }
        if (last is not null)
        {
            LastEvent.Value = $"{lastTime:HH:mm} · {last}";
            LastEvent.Status = failures > 0 ? DiagnosticStatus.Warning : DiagnosticStatus.Info;
            LastEvent.Hint = failures > 0 ? $"{failures} falha(s) do Windows Update desde o início do reparo." : null;
        }

        var busy = InstallerProcesses.Where(IsRunning).ToList();
        if (busy.Count > 0)
        {
            activity = true;
            Installer.Value = "Trabalhando (" + string.Join(", ", busy) + ")";
            Installer.Status = DiagnosticStatus.Running;
        }
        else
        {
            Installer.Value = "Parado";
            Installer.Status = DiagnosticStatus.Info;
        }

        if (activity)
        {
            _lastActivity = now;
        }

        var elapsed = now - _startedAt;
        var idle = now - _lastActivity;
        Progress.Value = $"Rodando há {Minutes(elapsed)} · conferido às {now:HH:mm:ss}";
        if (idle >= IdleWarning)
        {
            Progress.Status = DiagnosticStatus.Warning;
            Progress.Hint = $"Sem download, aviso ou instalação há {Minutes(idle)}. O Windows Update pode estar preso; " +
                "dá para cancelar e tentar de novo depois de reiniciar o computador.";
        }
        else
        {
            Progress.Status = DiagnosticStatus.Running;
            Progress.Hint = null;
        }
    }

    public void Finish()
    {
        Progress.Value = $"Terminou em {Minutes(DateTimeOffset.Now - _startedAt)}";
        Progress.Status = DiagnosticStatus.Info;
        Progress.Hint = null;
        Installer.Status = DiagnosticStatus.Info;
    }

    private static string Minutes(TimeSpan time) =>
        time.TotalMinutes < 1 ? $"{Math.Max(1, (int)time.TotalSeconds)} s" : $"{(int)time.TotalMinutes} min";

    private static bool IsRunning(string name)
    {
        try
        {
            var processes = Process.GetProcessesByName(name);
            var running = processes.Length > 0;
            foreach (var process in processes)
            {
                process.Dispose();
            }
            return running;
        }
        catch
        {
            return false;
        }
    }

    private static long FolderSize(string path)
    {
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
            return new DirectoryInfo(path).EnumerateFiles("*", options).Sum(x => x.Length);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>Eventos do Windows Update desde o início: quantos, o último (texto) e quantas falhas.</summary>
    private static (int Count, string? Last, DateTimeOffset LastTime, int Failures) ReadEvents(DateTimeOffset since)
    {
        try
        {
            var utc = since.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            var query = new EventLogQuery(WuLog, PathType.LogName, $"*[System[TimeCreated[@SystemTime>='{utc}']]]");
            using var reader = new EventLogReader(query);
            var count = 0;
            var failures = 0;
            string? last = null;
            var lastTime = since;
            for (var record = reader.ReadEvent(); record is not null; record = reader.ReadEvent())
            {
                using (record)
                {
                    count++;
                    // 20 = falha na instalação, 31 = falha no download.
                    if (record.Id is 20 or 31)
                    {
                        failures++;
                    }
                    string? text;
                    try
                    {
                        text = record.FormatDescription();
                    }
                    catch
                    {
                        text = null;
                    }
                    text ??= $"Evento {record.Id}";
                    text = text.Replace("\r", " ").Replace("\n", " ").Trim();
                    last = text.Length > 180 ? text[..180] + "..." : text;
                    lastTime = record.TimeCreated is { } created ? new DateTimeOffset(created) : lastTime;
                }
            }
            return (count, last, lastTime, failures);
        }
        catch
        {
            return (0, null, since, 0);
        }
    }
}
