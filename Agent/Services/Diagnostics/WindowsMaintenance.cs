using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Monitaris.Shared.Models.Diagnostics;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Monitaris.Agent.Services.Diagnostics.DiagnosticHelpers;

namespace Monitaris.Agent.Services.Diagnostics;

/// <summary>
/// Telas azuis com a causa provável, programas que abrem com o Windows, programas desatualizados
/// (winget) e drivers do Windows Update.
/// A tabela de códigos de tela azul e a forma de juntar os eventos 1001 e 41 vêm do WinForge
/// (https://github.com/guilhermehenn/winforge, © 2026 Guilherme Henn, GPLv3), portados para C#.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsMaintenance
{
    // -----------------------------------------------------------------
    // Telas azuis
    // -----------------------------------------------------------------

    public sealed record BlueScreen(DateTime When, uint Code, string Name, string Cause);

    private static readonly Dictionary<uint, (string Name, string Cause)> _bugChecks = new()
    {
        [0x0A] = ("IRQL_NOT_LESS_OR_EQUAL", "driver"),
        [0x19] = ("BAD_POOL_HEADER", "driver"),
        [0x1A] = ("MEMORY_MANAGEMENT", "memory"),
        [0x1E] = ("KMODE_EXCEPTION_NOT_HANDLED", "driver"),
        [0x24] = ("NTFS_FILE_SYSTEM", "disk"),
        [0x3B] = ("SYSTEM_SERVICE_EXCEPTION", "driver"),
        [0x4E] = ("PFN_LIST_CORRUPT", "memory"),
        [0x50] = ("PAGE_FAULT_IN_NONPAGED_AREA", "memory"),
        [0x7A] = ("KERNEL_DATA_INPAGE_ERROR", "disk"),
        [0x7B] = ("INACCESSIBLE_BOOT_DEVICE", "disk"),
        [0x7E] = ("SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", "driver"),
        [0x7F] = ("UNEXPECTED_KERNEL_MODE_TRAP", "hardware"),
        [0x9C] = ("MACHINE_CHECK_EXCEPTION", "hardware"),
        [0x9F] = ("DRIVER_POWER_STATE_FAILURE", "driver"),
        [0xBE] = ("ATTEMPTED_WRITE_TO_READONLY_MEMORY", "driver"),
        [0xC2] = ("BAD_POOL_CALLER", "driver"),
        [0xC4] = ("DRIVER_VERIFIER_DETECTED_VIOLATION", "driver"),
        [0xC5] = ("DRIVER_CORRUPTED_EXPOOL", "driver"),
        [0xD1] = ("DRIVER_IRQL_NOT_LESS_OR_EQUAL", "driver"),
        [0xEF] = ("CRITICAL_PROCESS_DIED", "system"),
        [0xF4] = ("CRITICAL_OBJECT_TERMINATION", "disk"),
        [0xFC] = ("ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY", "driver"),
        [0x101] = ("CLOCK_WATCHDOG_TIMEOUT", "hardware"),
        [0x10E] = ("VIDEO_MEMORY_MANAGEMENT_INTERNAL", "video"),
        [0x113] = ("VIDEO_DXGKRNL_FATAL_ERROR", "video"),
        [0x116] = ("VIDEO_TDR_FAILURE", "video"),
        [0x117] = ("VIDEO_TDR_TIMEOUT_DETECTED", "video"),
        [0x119] = ("VIDEO_SCHEDULER_INTERNAL_ERROR", "video"),
        [0x124] = ("WHEA_UNCORRECTABLE_ERROR", "hardware"),
        [0x12B] = ("FAULTY_HARDWARE_CORRUPTED_PAGE", "memory"),
        [0x133] = ("DPC_WATCHDOG_VIOLATION", "driver"),
        [0x139] = ("KERNEL_SECURITY_CHECK_FAILURE", "driver"),
        [0x154] = ("UNEXPECTED_STORE_EXCEPTION", "disk"),
        [0x1CA] = ("SYNTHETIC_WATCHDOG_TIMEOUT", "hardware"),
        [0xC000021A] = ("STATUS_SYSTEM_PROCESS_TERMINATED", "system"),
    };

    /// <summary>A causa provável em palavras, o que fazer e o reparo/teste que ajuda.</summary>
    public static (string Cause, string Advice, string? Repair) DescribeCause(string cause) => cause switch
    {
        "memory" => ("a memória (RAM)", "Faça o teste de memória.", null),
        "hardware" => ("o hardware: memória, processador ou superaquecimento", "Faça o teste de memória e o estresse de CPU; confira a ventilação.", null),
        "driver" => ("um driver", "Atualize os drivers (principalmente rede, vídeo e chipset).", DiagnosticRepairs.DriversInstall),
        "video" => ("o driver da placa de vídeo", "Atualize o driver de vídeo.", DiagnosticRepairs.DriversInstall),
        "disk" => ("o disco ou a ligação com ele", "Confira a saúde dos discos e faça backup.", DiagnosticRepairs.DiskScan),
        "system" => ("arquivos do Windows danificados", "Repare os arquivos do Windows.", DiagnosticRepairs.SystemFiles),
        _ => ("não identificada pelo código", "Repare os arquivos do Windows e atualize os drivers.", DiagnosticRepairs.SystemFiles)
    };

    private static (string Name, string Cause) BugCheckInfo(uint code)
    {
        if (_bugChecks.TryGetValue(code, out var info))
        {
            return info;
        }
        // 0x1000xxxx é o 0x0000xxxx com mais parâmetros (0x1000007E = 0x7E).
        if ((code & 0x10000000) != 0 && _bugChecks.TryGetValue(code & 0x0FFFFFFF, out info))
        {
            return info;
        }
        return (string.Empty, "unknown");
    }

    /// <summary>
    /// Telas azuis dos últimos dias, da mais nova para a mais antiga. Vêm do relatório que o Windows grava
    /// ao voltar de uma tela azul (WER 1001) e, sem ele, do reinício inesperado com o código (Kernel-Power 41);
    /// as duas leituras do mesmo travamento contam uma vez.
    /// </summary>
    public static List<BlueScreen> BlueScreens(int days = 90)
    {
        var window = (long)TimeSpan.FromDays(days).TotalMilliseconds;
        var reports = new List<(DateTime When, uint Code)>();
        foreach (var record in ReadEvents($"*[System[Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001 and TimeCreated[timediff(@SystemTime) <= {window}]]]"))
        {
            var text = record.Values.FirstOrDefault() ?? string.Empty;
            var match = Regex.Match(text, "0x([0-9A-Fa-f]{1,8})");
            if (match.Success && uint.TryParse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
            {
                reports.Add((record.When, code));
            }
        }

        // Reinícios inesperados (41), do mais antigo ao mais novo; código zero = desligamento sem tela azul.
        var boots = ReadEvents($"*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41 and TimeCreated[timediff(@SystemTime) <= {window}]]]")
            .Select(x => (x.When, Code: uint.TryParse(x.Values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) ? c : 0u))
            .OrderBy(x => x.When)
            .ToList();

        var found = new List<(DateTime When, uint Code)>(reports);
        var ordered = reports.OrderBy(x => x.When).ToList();
        var used = new HashSet<int>();
        for (var i = 0; i < boots.Count; i++)
        {
            var boot = boots[i];
            if (boot.Code == 0)
            {
                continue;
            }
            var from = boot.When.AddMinutes(-15);
            var until = i + 1 < boots.Count ? boots[i + 1].When : DateTime.MaxValue;
            var match = -1;
            for (var j = 0; j < ordered.Count; j++)
            {
                if (!used.Contains(j) && ordered[j].Code == boot.Code && ordered[j].When >= from && ordered[j].When < until)
                {
                    match = j;
                    break;
                }
            }
            if (match >= 0)
            {
                used.Add(match);
            }
            else
            {
                found.Add((boot.When, boot.Code));
            }
        }

        return found
            .OrderByDescending(x => x.When)
            .Select(x =>
            {
                var info = BugCheckInfo(x.Code);
                return new BlueScreen(x.When, x.Code, info.Name, info.Cause);
            })
            .ToList();
    }

    /// <summary>A causa mais frequente (empate: a da mais recente).</summary>
    public static string? MainCause(IReadOnlyList<BlueScreen> screens) =>
        screens.Count == 0 ? null
        : screens.GroupBy(x => x.Cause)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Max(x => x.When))
            .First().Key;

    /// <summary>Linhas das telas azuis no teste Dispositivos: cada uma com o código e a causa provável.</summary>
    public static void AddBlueScreenItems(DiagnosticTestResult test)
    {
        const string group = "Telas azuis (90 dias)";
        List<BlueScreen> screens;
        try
        {
            screens = BlueScreens(90);
        }
        catch (Exception ex)
        {
            test.Items.Add(Item("Telas azuis", "Não foi possível ler o log de eventos", DiagnosticStatus.Info, ex.Message, group));
            return;
        }

        if (screens.Count == 0)
        {
            test.Items.Add(Item("Telas azuis", "Nenhuma nos últimos 90 dias", DiagnosticStatus.Ok, group: group));
            return;
        }

        var cause = MainCause(screens)!;
        var (causeText, advice, repair) = DescribeCause(cause);
        var recent = screens.Count(x => x.When >= DateTime.Now.AddDays(-30));
        var status = recent >= 3 ? DiagnosticStatus.Error : recent >= 1 ? DiagnosticStatus.Warning : DiagnosticStatus.Info;
        var summary = Item("Causa provável", causeText, status,
            $"{screens.Count} tela(s) azul(is) em 90 dias ({recent} nos últimos 30). {advice}", group);
        if (repair is not null && DiagnosticRepairs.Get(repair)?.Target == RepairTargetKind.None)
        {
            summary.WithRepair(repair);
        }
        test.Items.Add(summary);

        foreach (var screen in screens.Take(8))
        {
            var name = string.IsNullOrEmpty(screen.Name) ? "código desconhecido" : screen.Name;
            test.Items.Add(Item(screen.When.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
                $"0x{screen.Code:X8} · {name}", DiagnosticStatus.Info, $"Causa provável: {DescribeCause(screen.Cause).Cause}.", group));
        }
    }

    private sealed record EventData(DateTime When, List<string> Values);

    private static List<EventData> ReadEvents(string xpath)
    {
        var result = new List<EventData>();
        var query = new EventLogQuery("System", PathType.LogName, xpath) { ReverseDirection = true };
        using var reader = new EventLogReader(query);
        for (var record = reader.ReadEvent(); record is not null && result.Count < 500; record = reader.ReadEvent())
        {
            using (record)
            {
                var values = record.Properties.Select(p => Convert.ToString(p.Value, CultureInfo.InvariantCulture) ?? string.Empty).ToList();
                result.Add(new EventData(record.TimeCreated ?? DateTime.MinValue, values));
            }
        }
        return result;
    }

    // -----------------------------------------------------------------
    // Inicialização
    // -----------------------------------------------------------------

    public sealed record StartupEntry(StartupItemRef Ref, string Owner, string Command, bool Enabled, string? MissingTarget);

    private const string RunPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32Path = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    /// <summary>Usuários com o registro carregado (logados), com o nome e a pasta do perfil.</summary>
    private static IEnumerable<(string Sid, string Name, string? Profile)> LoadedUsers()
    {
        using var users = Registry.Users;
        foreach (var sid in users.GetSubKeyNames().Where(x => x.StartsWith("S-1-5-21-", StringComparison.Ordinal) && !x.EndsWith("_Classes", StringComparison.Ordinal)))
        {
            string name;
            try
            {
                name = new System.Security.Principal.SecurityIdentifier(sid).Translate(typeof(System.Security.Principal.NTAccount)).Value;
            }
            catch
            {
                name = sid;
            }
            using var profileKey = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\{sid}");
            var profile = profileKey?.GetValue("ProfileImagePath") as string;
            yield return (sid, name, profile is null ? null : Environment.ExpandEnvironmentVariables(profile));
        }
    }

    public static List<StartupEntry> StartupEntries()
    {
        var entries = new List<StartupEntry>();
        using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        {
            ReadRun(entries, hklm, RunPath, ApprovedPath + "Run", StartupItemRef.HklmRun, null, "Todos os usuários", null);
            ReadRun(entries, hklm, Run32Path, ApprovedPath + "Run32", StartupItemRef.HklmRun32, null, "Todos os usuários (32 bits)", null);

            var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
            ReadFolder(entries, hklm, common, ApprovedPath + "StartupFolder", StartupItemRef.CommonFolder, null, "Todos os usuários (pasta)", null);
        }

        foreach (var (sid, name, profile) in LoadedUsers())
        {
            using var hive = Registry.Users.OpenSubKey(sid);
            if (hive is null)
            {
                continue;
            }
            ReadRun(entries, hive, RunPath, ApprovedPath + "Run", StartupItemRef.UserRun, sid, name, profile);
            if (profile is not null)
            {
                var folder = Path.Combine(profile, @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup");
                ReadFolder(entries, hive, folder, ApprovedPath + "StartupFolder", StartupItemRef.UserFolder, sid, $"{name} (pasta)", profile);
            }
        }
        return entries;
    }

    private static void ReadRun(List<StartupEntry> entries, RegistryKey root, string runPath, string approvedPath, string location, string? sid, string owner, string? profile)
    {
        using var run = root.OpenSubKey(runPath);
        if (run is null)
        {
            return;
        }
        using var approved = root.OpenSubKey(approvedPath);
        foreach (var name in run.GetValueNames().Where(x => !string.IsNullOrEmpty(x)))
        {
            var command = run.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? string.Empty;
            entries.Add(new StartupEntry(new StartupItemRef(location, sid, name), owner, command,
                IsApproved(approved, name), MissingTarget(command, profile)));
        }
    }

    private static void ReadFolder(List<StartupEntry> entries, RegistryKey root, string folder, string approvedPath, string location, string? sid, string owner, string? profile)
    {
        // Pasta do usuário: sem seguir links que ele tenha posto no caminho.
        if (profile is not null ? !SafeFileDelete.IsPlainPath(profile, folder) : !Directory.Exists(folder))
        {
            return;
        }
        using var approved = root.OpenSubKey(approvedPath);
        foreach (var file in Directory.EnumerateFiles(folder).Where(x => !Path.GetFileName(x).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)))
        {
            var name = Path.GetFileName(file);
            entries.Add(new StartupEntry(new StartupItemRef(location, sid, name), owner, file, IsApproved(approved, name), null));
        }
    }

    /// <summary>Como o Gerenciador de Tarefas: no StartupApproved, primeiro byte par = ligado, ímpar = desligado.</summary>
    private static bool IsApproved(RegistryKey? approved, string name) =>
        approved?.GetValue(name) is not byte[] { Length: > 0 } bytes || bytes[0] % 2 == 0;

    /// <summary>O programa apontado pelo comando, se ele não existir mais (item órfão).</summary>
    private static string? MissingTarget(string command, string? profile)
    {
        var path = CommandPath(command, profile);
        // Caminho de rede: o agente (SYSTEM) não consulta. Um usuário poderia apontar um item para um
        // servidor dele e capturar a autenticação da conta do computador.
        if (path is null || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) ||
            path.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }
        try
        {
            if (new DriveInfo(Path.GetPathRoot(path)!).DriveType is not (DriveType.Fixed or DriveType.Removable))
            {
                return null;
            }
        }
        catch
        {
            return null;
        }
        return File.Exists(path) ? null : path;
    }

    private static string? CommandPath(string command, string? profile)
    {
        var text = command.Trim();
        if (text.Length == 0)
        {
            return null;
        }
        if (profile is not null)
        {
            text = Regex.Replace(text, "%(USERPROFILE|HOMEPATH)%", profile, RegexOptions.IgnoreCase);
            text = Regex.Replace(text, "%APPDATA%", Path.Combine(profile, @"AppData\Roaming"), RegexOptions.IgnoreCase);
            text = Regex.Replace(text, "%LOCALAPPDATA%", Path.Combine(profile, @"AppData\Local"), RegexOptions.IgnoreCase);
        }
        text = Environment.ExpandEnvironmentVariables(text);
        string path;
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            path = end > 1 ? text[1..end] : text.Trim('"');
        }
        else
        {
            var exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            path = exe > 0 ? text[..(exe + 4)] : text.Split(' ')[0];
        }
        // rundll32/cmd e afins: o arquivo verdadeiro está nos argumentos; não dá para afirmar que sumiu.
        var file = Path.GetFileName(path).ToLowerInvariant();
        return file is "rundll32.exe" or "cmd.exe" or "powershell.exe" or "wscript.exe" or "cscript.exe" or "mshta.exe" ? null : path;
    }

    public static void Startup(DiagnosticTestResult test)
    {
        var entries = StartupEntries();
        if (entries.Count == 0)
        {
            test.Status = DiagnosticStatus.Ok;
            test.Summary = "Nada abre junto com o Windows.";
            return;
        }

        foreach (var entry in entries.OrderBy(x => x.Owner).ThenBy(x => x.Ref.Name, StringComparer.OrdinalIgnoreCase))
        {
            var target = entry.Ref.Encode();
            DiagnosticItem item;
            if (entry.MissingTarget is not null)
            {
                item = Item(entry.Ref.Name, "Órfão: o programa não existe mais", DiagnosticStatus.Warning,
                    $"Aponta para {entry.MissingTarget}. Sobra de uma desinstalação: pode ser tirado.", entry.Owner)
                    .WithRepair(DiagnosticRepairs.StartupRemove, target);
            }
            else if (entry.Enabled)
            {
                item = Item(entry.Ref.Name, "Ligado", DiagnosticStatus.Info, Shorten(entry.Command), entry.Owner)
                    .WithRepair(DiagnosticRepairs.StartupDisable, target);
            }
            else
            {
                item = Item(entry.Ref.Name, "Desligado", DiagnosticStatus.Info, Shorten(entry.Command), entry.Owner)
                    .WithRepair(DiagnosticRepairs.StartupEnable, target);
            }
            test.Items.Add(item);
        }

        var enabled = entries.Count(x => x.Enabled && x.MissingTarget is null);
        var orphans = entries.Count(x => x.MissingTarget is not null);
        test.Status = orphans > 0 || enabled > 15 ? DiagnosticStatus.Warning : DiagnosticStatus.Ok;
        test.Summary = $"{enabled} programa(s) abrem com o Windows" +
                       (orphans > 0 ? $"; {orphans} item(ns) órfão(s)." : ".") +
                       (enabled > 15 ? " Muitos itens deixam o início lento." : string.Empty);
    }

    /// <summary>Quantos programas abrem com o Windows (para a nota de saúde).</summary>
    public static (int Enabled, int Orphans) StartupCounts()
    {
        var entries = StartupEntries();
        return (entries.Count(x => x.Enabled && x.MissingTarget is null), entries.Count(x => x.MissingTarget is not null));
    }

    private static string Shorten(string text) => text.Length > 180 ? text[..180] + "…" : text;

    /// <summary>Liga, desliga ou apaga um item (StartupApproved, como o Gerenciador de Tarefas).</summary>
    public static (bool Ok, string Message) ChangeStartup(StartupItemRef item, string action)
    {
        var entry = StartupEntries().FirstOrDefault(x => x.Ref == item);
        if (entry is null)
        {
            return (false, "Item não encontrado (pode ter sido tirado ou o usuário saiu do Windows).");
        }

        RegistryKey root = item.Location switch
        {
            StartupItemRef.UserRun or StartupItemRef.UserFolder => Registry.Users.OpenSubKey(item.Sid!, true)
                ?? throw new InvalidOperationException("O usuário não está mais logado."),
            _ => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
        };

        using (root)
        {
            if (action == DiagnosticRepairs.StartupRemove)
            {
                if (entry.MissingTarget is null)
                {
                    return (false, "Só itens órfãos podem ser tirados. Para os outros, use Desligar.");
                }
                if (item.Location is StartupItemRef.CommonFolder or StartupItemRef.UserFolder)
                {
                    File.Delete(entry.Command);
                }
                else
                {
                    using var run = root.OpenSubKey(item.Location == StartupItemRef.HklmRun32 ? Run32Path : RunPath, true);
                    run?.DeleteValue(item.Name, false);
                }
                using var approvedKey = root.OpenSubKey(ApprovedPath + ApprovedName(item.Location), true);
                approvedKey?.DeleteValue(item.Name, false);
                return (true, "Item tirado da inicialização.");
            }

            var enable = action == DiagnosticRepairs.StartupEnable;
            using var approved = root.CreateSubKey(ApprovedPath + ApprovedName(item.Location), true);
            var value = new byte[12];
            value[0] = enable ? (byte)2 : (byte)3;
            if (!enable)
            {
                BitConverter.GetBytes(DateTime.Now.ToFileTimeUtc()).CopyTo(value, 4);
            }
            approved.SetValue(item.Name, value, RegistryValueKind.Binary);
            return (true, enable ? "Vai abrir junto com o Windows no próximo login." : "Não abre mais junto com o Windows (vale no próximo login).");
        }
    }

    private static string ApprovedName(string location) => location switch
    {
        StartupItemRef.HklmRun32 => "Run32",
        StartupItemRef.CommonFolder or StartupItemRef.UserFolder => "StartupFolder",
        _ => "Run"
    };

    // -----------------------------------------------------------------
    // Programas (winget)
    // -----------------------------------------------------------------

    public sealed record PackageUpdate(string Name, string Id, string Version, string Available);

    /// <summary>
    /// O winget.exe instalado para todos (o agente roda como SYSTEM, sem o alias do usuário):
    /// a versão mais nova do Instalador de Aplicativo em WindowsApps.
    /// </summary>
    public static string? FindWinget()
    {
        try
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            var arch = Environment.Is64BitOperatingSystem ? (System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64") : "x86";
            return Directory.EnumerateDirectories(root, $"Microsoft.DesktopAppInstaller_*_{arch}__8wekyb3d8bbwe")
                .Select(x => Path.Combine(x, "winget.exe"))
                .Where(File.Exists)
                .OrderByDescending(x => Version.TryParse(Path.GetFileName(Path.GetDirectoryName(x))!.Split('_')[1], out var v) ? v : new Version())
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    public static readonly string[] WingetCommon = ["--accept-source-agreements", "--disable-interactivity"];

    public static async Task<(List<PackageUpdate>? Updates, string? Error)> ListPackageUpdates(CancellationToken ct, int timeoutSeconds = 180)
    {
        var winget = FindWinget();
        if (winget is null)
        {
            return (null, "O winget (Instalador de Aplicativo) não está instalado neste computador.");
        }
        var (exit, output) = await RunProcess(winget, ["upgrade", "--include-unknown", .. WingetCommon], timeoutSeconds, ct);
        var updates = ParseWingetTable(output);
        if (updates is null)
        {
            return exit == 0 || output.Contains("No installed package", StringComparison.OrdinalIgnoreCase) ||
                   output.Contains("Nenhum pacote", StringComparison.OrdinalIgnoreCase)
                ? ([], null)
                : (null, $"O winget não respondeu como esperado (código {exit}).");
        }
        return (updates, null);
    }

    /// <summary>
    /// Lê a tabela do "winget upgrade" (Nome, ID, Versão, Disponível, Origem), em qualquer idioma:
    /// as colunas começam onde começam as palavras do cabeçalho, logo acima da linha de traços.
    /// </summary>
    public static List<PackageUpdate>? ParseWingetTable(string output)
    {
        var lines = output.Replace("\r", string.Empty).Split('\n')
            .Select(x => x.Contains('\b') || x.Contains('\u001b') ? Regex.Replace(x, @"\u001b\[[0-9;]*[A-Za-z]|.\b", string.Empty) : x)
            .ToList();
        var dashes = lines.FindIndex(x => x.Trim().Length > 10 && x.Trim().All(c => c == '-'));
        if (dashes < 1)
        {
            return null;
        }
        // O cabeçalho pode vir depois de um resto de animação na mesma linha.
        var header = lines[dashes - 1];
        var starts = Regex.Matches(header, @"\S+").Select(m => m.Index).ToList();
        if (starts.Count < 4)
        {
            return null;
        }
        var offset = Math.Max(0, header.Length - lines[dashes].TrimEnd().Length);
        starts = starts.Select(x => x - offset).Where(x => x >= 0).ToList();
        if (starts.Count < 4)
        {
            return null;
        }

        var result = new List<PackageUpdate>();
        foreach (var line in lines.Skip(dashes + 1))
        {
            if (line.Length < starts[3] || string.IsNullOrWhiteSpace(line))
            {
                // Fim da tabela ("3 atualizações disponíveis.") ou outra seção.
                if (result.Count > 0)
                {
                    break;
                }
                continue;
            }
            string Col(int i) => i + 1 < starts.Count
                ? line.Substring(starts[i], Math.Max(0, Math.Min(line.Length, starts[i + 1]) - starts[i])).Trim()
                : line[starts[i]..].Trim();
            var id = Col(1);
            if (id.Length == 0 || id.Contains(' ') || id.EndsWith('…'))
            {
                continue;
            }
            result.Add(new PackageUpdate(Col(0), id, Col(2), Col(3)));
        }
        return result;
    }

    public static async Task Software(DiagnosticTestResult test, CancellationToken ct)
    {
        var (updates, error) = await ListPackageUpdates(ct);
        if (updates is null)
        {
            test.Status = DiagnosticStatus.Skipped;
            test.Summary = error;
            return;
        }
        if (updates.Count == 0)
        {
            test.Items.Add(Item("Programas", "Todos em dia", DiagnosticStatus.Ok));
            test.Status = DiagnosticStatus.Ok;
            test.Summary = "Nenhum programa com versão nova no winget.";
            return;
        }

        test.Items.Add(Item("Atualizar todos", $"{updates.Count} programa(s)", DiagnosticStatus.Info,
            "Atualiza em silêncio; programas abertos podem fechar.", "Ações")
            .WithRepair(DiagnosticRepairs.ProgramsUpdate, DiagnosticRepairs.AllPackages));
        foreach (var update in updates.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
        {
            var target = DiagnosticRepairs.NormalizeTarget(DiagnosticRepairs.Get(DiagnosticRepairs.ProgramsUpdate)!, update.Id);
            var item = Item(update.Name, $"{update.Version} → {update.Available}", DiagnosticStatus.Warning, update.Id, "Com versão nova");
            if (target is not null)
            {
                item.WithRepair(DiagnosticRepairs.ProgramsUpdate, target);
            }
            test.Items.Add(item);
        }
        test.Status = updates.Count > 15 ? DiagnosticStatus.Error : DiagnosticStatus.Warning;
        test.Summary = $"{updates.Count} programa(s) com versão nova.";
    }

    // -----------------------------------------------------------------
    // Drivers (Windows Update)
    // -----------------------------------------------------------------

    public sealed record DriverUpdate(string Title, string Id, string? Date);

    private const string DriverSearchScript = """
        $ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
        $s = New-Object -ComObject Microsoft.Update.Session
        $r = $s.CreateUpdateSearcher().Search("IsInstalled=0 and Type='Driver' and IsHidden=0")
        $list = @(foreach ($u in $r.Updates) { [pscustomobject]@{ Title = $u.Title; Id = $u.Identity.UpdateID; Date = $(try { $u.DriverVerDate.ToString('yyyy-MM-dd') } catch { $null }) } })
        '###' + (ConvertTo-Json -InputObject $list -Compress)
        """;

    /// <summary>
    /// Um driver de cada vez (baixa e instala), avisando o andamento em linhas "##..." para o painel
    /// mostrar em que pé está. No fim, o mesmo JSON de sempre depois de "###".
    /// </summary>
    public const string DriverInstallScript = """
        $ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
        $s = New-Object -ComObject Microsoft.Update.Session
        $r = $s.CreateUpdateSearcher().Search("IsInstalled=0 and Type='Driver' and IsHidden=0")
        $n = $r.Updates.Count
        '##FOUND ' + (ConvertTo-Json -InputObject @(foreach ($u in $r.Updates) { [string]$u.Title }) -Compress)
        if ($n -eq 0) { '###' + (ConvertTo-Json -InputObject @{ Count = 0 } -Compress); return }
        $items = @(); $reboot = $false
        for ($k = 0; $k -lt $n; $k++) {
            $u = $r.Updates.Item($k)
            $code = 4
            try {
                if (-not $u.EulaAccepted) { $u.AcceptEula() }
                $one = New-Object -ComObject Microsoft.Update.UpdateColl; [void]$one.Add($u)
                '##DL ' + $k
                $d = $s.CreateUpdateDownloader(); $d.Updates = $one; $dr = $d.Download()
                $code = $dr.ResultCode
                if ($code -eq 2 -or $code -eq 3) {
                    '##IN ' + $k
                    $i = $s.CreateUpdateInstaller(); $i.Updates = $one; $ir = $i.Install()
                    if ($ir.RebootRequired) { $reboot = $true }
                    $code = $ir.GetUpdateResult(0).ResultCode
                }
            } catch { $code = 4 }
            '##DONE ' + $k + ' ' + $code
            $items += [pscustomobject]@{ Title = [string]$u.Title; Result = $code }
        }
        '###' + (ConvertTo-Json -InputObject @{ Count = $n; Reboot = $reboot; Items = $items } -Compress -Depth 4)
        """;

    public static async Task<(List<DriverUpdate>? Drivers, string? Error)> ListDriverUpdates(CancellationToken ct)
    {
        var (exit, output) = await RunPowerShell(DriverSearchScript, 300, ct);
        var json = JsonAfterMarker(output);
        if (json is null)
        {
            return (null, $"Não foi possível consultar o Windows Update (código {exit}).");
        }
        try
        {
            using var doc = JsonDocument.Parse(json);
            var list = new List<DriverUpdate>();
            List<JsonElement> items = doc.RootElement.ValueKind switch
            {
                JsonValueKind.Array => doc.RootElement.EnumerateArray().ToList(),
                JsonValueKind.Object => [doc.RootElement],
                _ => []
            };
            foreach (var element in items)
            {
                list.Add(new DriverUpdate(
                    element.TryGetProperty("Title", out var t) ? t.GetString() ?? "Driver" : "Driver",
                    element.TryGetProperty("Id", out var i) ? i.GetString() ?? string.Empty : string.Empty,
                    element.TryGetProperty("Date", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null));
            }
            return (list, null);
        }
        catch (JsonException)
        {
            return (null, $"Resposta inesperada do Windows Update: {Shorten(json)}");
        }
    }

    public static async Task Drivers(DiagnosticTestResult test, CancellationToken ct)
    {
        var (drivers, error) = await ListDriverUpdates(ct);
        if (drivers is null)
        {
            test.Status = DiagnosticStatus.Skipped;
            test.Summary = error;
            return;
        }
        if (drivers.Count == 0)
        {
            test.Items.Add(Item("Drivers", "Nenhum driver novo no Windows Update", DiagnosticStatus.Ok));
            test.Status = DiagnosticStatus.Ok;
            test.Summary = "Drivers em dia pelo Windows Update.";
            return;
        }
        test.Items.Add(Item("Instalar todos", $"{drivers.Count} driver(s)", DiagnosticStatus.Info, "Alguns drivers pedem reinício.", "Ações")
            .WithRepair(DiagnosticRepairs.DriversInstall));
        foreach (var driver in drivers)
        {
            test.Items.Add(Item(driver.Title, driver.Date is null ? "Versão nova" : $"Versão de {driver.Date}", DiagnosticStatus.Warning, group: "Com versão nova"));
        }
        test.Status = DiagnosticStatus.Warning;
        test.Summary = $"{drivers.Count} driver(s) com versão nova no Windows Update.";
    }

    // -----------------------------------------------------------------
    // Auxiliares
    // -----------------------------------------------------------------

    public static string? JsonAfterMarker(string output)
    {
        var index = output.LastIndexOf("###", StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }
        // A saída de erro do PowerShell vem colada depois (avisos de progresso em "#< CLIXML"): fica de fora.
        // O JSON é compacto (sem quebras de linha dentro); quebras que sobrarem são da largura do console.
        var json = output[(index + 3)..];
        var clixml = json.IndexOf("#< CLIXML", StringComparison.Ordinal);
        if (clixml >= 0)
        {
            json = json[..clixml];
        }
        json = json.Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
        return json.Length == 0 ? null : json;
    }

    /// <summary>
    /// Como <see cref="RunPowerShell"/>, mas entrega cada linha da saída assim que ela sai (para
    /// mostrar o andamento de tarefas demoradas). A saída completa volta no fim, como sempre.
    /// </summary>
    public static async Task<(int ExitCode, string Output)> RunPowerShellWithProgress(
        string script, int timeoutSeconds, Func<string, Task> onLine, CancellationToken ct)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes("[Console]::OutputEncoding=[Text.Encoding]::UTF8\n" + script));
        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        try
        {
            var psi = new ProcessStartInfo(powershell)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded })
            {
                psi.ArgumentList.Add(argument);
            }
            using var process = Process.Start(psi);
            if (process is null)
            {
                return (-1, string.Empty);
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            var output = new StringBuilder();
            try
            {
                while (await process.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
                {
                    output.AppendLine(line);
                    try
                    {
                        await onLine(line);
                    }
                    catch (Exception) when (!ct.IsCancellationRequested)
                    {
                        // O andamento é só informativo: falhar ao avisar não para a tarefa.
                    }
                }
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Já terminou.
                }
                ct.ThrowIfCancellationRequested();
                return (-1, output + "Tempo limite esgotado.");
            }
            return (process.ExitCode, output + await error);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    public static Task<(int ExitCode, string Output)> RunPowerShell(string script, int timeoutSeconds, CancellationToken ct)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes("[Console]::OutputEncoding=[Text.Encoding]::UTF8\n" + script));
        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        return RunProcess(powershell, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded], timeoutSeconds, ct, Encoding.UTF8);
    }

    public static async Task<(int ExitCode, string Output)> RunProcess(string fileName, IEnumerable<string> arguments, int timeoutSeconds, CancellationToken ct, Encoding? encoding = null)
    {
        try
        {
            var psi = new ProcessStartInfo(fileName)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = encoding ?? Encoding.UTF8,
                StandardErrorEncoding = encoding ?? Encoding.UTF8
            };
            foreach (var argument in arguments)
            {
                psi.ArgumentList.Add(argument);
            }
            using var process = Process.Start(psi);
            if (process is null)
            {
                return (-1, string.Empty);
            }
            var output = process.StandardOutput.ReadToEndAsync(ct);
            var error = process.StandardError.ReadToEndAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Já terminou.
                }
                ct.ThrowIfCancellationRequested();
                return (-1, "Tempo limite esgotado.");
            }
            return (process.ExitCode, await output + await error);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}
