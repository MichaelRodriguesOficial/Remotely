using Monitaris.Shared.Models;
using Monitaris.Shared.Protocol;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace Monitaris.Agent.Services.SystemTools;

/// <summary>
/// Aba Arquivos: navegar, criar pasta, renomear, excluir e preparar arquivos para o técnico baixar.
/// O agente roda como SYSTEM/root; quem pode usar a aba é decidido no servidor.
/// </summary>
public static class FileManager
{
    private static readonly EnumerationOptions _listOptions = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false
    };

    // Sistemas de arquivos virtuais que só poluem a lista de "Locais" no Linux.
    private static readonly HashSet<string> _pseudoFileSystems = new(StringComparer.OrdinalIgnoreCase)
    {
        "proc", "sysfs", "tmpfs", "devtmpfs", "devpts", "cgroup", "cgroup2", "pstore", "bpf", "debugfs",
        "tracefs", "securityfs", "configfs", "fusectl", "mqueue", "hugetlbfs", "autofs", "binfmt_misc",
        "overlay", "squashfs", "nsfs", "ramfs", "efivarfs", "rpc_pipefs", "selinuxfs"
    };

    public static DeviceDirectoryListing List(string? path)
    {
        var listing = new DeviceDirectoryListing { Places = GetPlaces() };

        if (string.IsNullOrWhiteSpace(path))
        {
            return listing;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path.Trim());
        }
        catch (Exception ex)
        {
            listing.Error = $"Caminho inválido: {ex.Message}";
            return listing;
        }

        listing.Path = fullPath;
        listing.ParentPath = Directory.GetParent(fullPath)?.FullName;

        var directory = new DirectoryInfo(fullPath);
        if (!directory.Exists)
        {
            listing.Error = File.Exists(fullPath)
                ? "Isso é um arquivo, não uma pasta."
                : "A pasta não existe (pode ter sido apagada ou renomeada).";
            return listing;
        }

        try
        {
            var entries = new List<DeviceFileEntry>();
            foreach (var info in directory.EnumerateFileSystemInfos("*", _listOptions))
            {
                if (entries.Count >= FileManagerLimits.MaxEntries)
                {
                    listing.Truncated = true;
                    break;
                }
                entries.Add(ToEntry(info));
            }

            listing.Entries = entries
                .OrderByDescending(x => x.IsDirectory)
                .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (UnauthorizedAccessException)
        {
            listing.Error = "Sem permissão para abrir essa pasta.";
        }
        catch (Exception ex)
        {
            listing.Error = $"Não foi possível abrir a pasta: {ex.Message}";
        }

        return listing;
    }

    public static DeviceCommandResult CreateFolder(string parentPath, string name)
    {
        if (!FileManagerLimits.IsValidName(name, out var error))
        {
            return DeviceCommandResult.Fail(error);
        }

        try
        {
            var parent = Path.GetFullPath(parentPath);
            if (!Directory.Exists(parent))
            {
                return DeviceCommandResult.Fail("A pasta de origem não existe mais.");
            }

            var target = Path.Combine(parent, name.Trim());
            if (Directory.Exists(target) || File.Exists(target))
            {
                return DeviceCommandResult.Fail("Já existe um item com esse nome.");
            }

            Directory.CreateDirectory(target);
            MatchOwnerWithParent(target, parent);
            return DeviceCommandResult.Ok($"Pasta \"{name.Trim()}\" criada.");
        }
        catch (UnauthorizedAccessException)
        {
            return DeviceCommandResult.Fail("Sem permissão para criar pasta aqui.");
        }
        catch (Exception ex)
        {
            return DeviceCommandResult.Fail($"Não foi possível criar a pasta: {ex.Message}");
        }
    }

    public static DeviceCommandResult Rename(string path, string newName)
    {
        if (!FileManagerLimits.IsValidName(newName, out var error))
        {
            return DeviceCommandResult.Fail(error);
        }

        try
        {
            var source = Path.GetFullPath(path);
            var parent = Path.GetDirectoryName(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(parent) || IsRoot(source))
            {
                return DeviceCommandResult.Fail("Não dá para renomear a raiz de uma unidade.");
            }

            var target = Path.Combine(parent, newName.Trim());
            var sameItem = string.Equals(source, target, OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);

            if (string.Equals(source, target, StringComparison.Ordinal))
            {
                return DeviceCommandResult.Ok("Nada mudou.");
            }
            // No Windows, trocar só maiúsculas/minúsculas é o mesmo item: deixa passar.
            if (!sameItem && (Directory.Exists(target) || File.Exists(target)))
            {
                return DeviceCommandResult.Fail("Já existe um item com esse nome.");
            }

            if (Directory.Exists(source))
            {
                Directory.Move(source, target);
            }
            else if (File.Exists(source))
            {
                File.Move(source, target);
            }
            else
            {
                return DeviceCommandResult.Fail("O item não existe mais.");
            }

            return DeviceCommandResult.Ok($"Renomeado para \"{newName.Trim()}\".");
        }
        catch (UnauthorizedAccessException)
        {
            return DeviceCommandResult.Fail("Sem permissão para renomear (ou o item está em uso).");
        }
        catch (IOException ex)
        {
            return DeviceCommandResult.Fail($"Não foi possível renomear (o item pode estar em uso): {ex.Message}");
        }
        catch (Exception ex)
        {
            return DeviceCommandResult.Fail($"Não foi possível renomear: {ex.Message}");
        }
    }

    public static DeviceCommandResult Delete(IReadOnlyCollection<string> paths)
    {
        if (paths.Count == 0)
        {
            return DeviceCommandResult.Fail("Nada selecionado.");
        }

        var deleted = 0;
        var failures = new List<string>();

        foreach (var raw in paths)
        {
            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(raw);
            }
            catch
            {
                failures.Add($"{raw}: caminho inválido");
                continue;
            }

            var name = Path.GetFileName(fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (IsRoot(fullPath))
            {
                failures.Add($"{fullPath}: não dá para excluir a raiz de uma unidade");
                continue;
            }

            try
            {
                if (Directory.Exists(fullPath))
                {
                    var info = new DirectoryInfo(fullPath);
                    if (IsLink(info))
                    {
                        // Atalho (link simbólico/junção): apaga só o atalho, nunca o conteúdo do destino.
                        info.Delete();
                    }
                    else
                    {
                        ClearReadOnly(info);
                        info.Delete(recursive: true);
                    }
                }
                else if (File.Exists(fullPath))
                {
                    File.SetAttributes(fullPath, FileAttributes.Normal);
                    File.Delete(fullPath);
                }
                else
                {
                    // Já não existe: conta como feito.
                }
                deleted++;
            }
            catch (UnauthorizedAccessException)
            {
                failures.Add($"{name}: sem permissão ou em uso");
            }
            catch (Exception ex)
            {
                failures.Add($"{name}: {ex.Message}");
            }
        }

        if (failures.Count == 0)
        {
            return DeviceCommandResult.Ok(deleted == 1 ? "Item excluído." : $"{deleted} itens excluídos.");
        }

        var message = deleted > 0
            ? $"{deleted} excluído(s); {failures.Count} com erro: {string.Join("; ", failures.Take(5))}"
            : $"Não foi possível excluir: {string.Join("; ", failures.Take(5))}";
        return DeviceCommandResult.Fail(message);
    }

    /// <summary>Arquivo pronto para enviar ao servidor: o próprio arquivo ou uma pasta compactada.</summary>
    /// <param name="TempFile">Se não for nulo, arquivo temporário que quem chamou deve apagar.</param>
    public sealed record PreparedUpload(string FilePath, string FileName, long Size, string? TempFile);

    /// <summary>
    /// Confere o tamanho e, se for pasta, compacta num .zip temporário (pulando o que não dá para ler).
    /// </summary>
    public static PreparedUpload Prepare(string path, CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(path);
        var max = FileManagerLimits.MaxDownloadBytes;

        if (File.Exists(fullPath))
        {
            var info = new FileInfo(fullPath);
            if (info.Length > max)
            {
                throw new InvalidOperationException(
                    $"O arquivo tem {FormatSize(info.Length)}; o limite para baixar é {FormatSize(max)}.");
            }
            return new PreparedUpload(fullPath, info.Name, info.Length, null);
        }

        if (!Directory.Exists(fullPath))
        {
            throw new FileNotFoundException("O item não existe mais.");
        }

        var directory = new DirectoryInfo(fullPath);
        var folderName = IsRoot(fullPath) ? "unidade" : directory.Name;
        var walkOptions = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        // Antes de compactar, soma o tamanho original para não passar horas zipando algo enorme.
        long total = 0;
        foreach (var file in directory.EnumerateFiles("*", walkOptions))
        {
            cancellationToken.ThrowIfCancellationRequested();
            total += SafeLength(file);
            if (total > max * 5)
            {
                throw new InvalidOperationException(
                    $"A pasta tem mais de {FormatSize(max * 5)}; compacte só o que precisar ou baixe por partes.");
            }
        }

        var tempFile = Path.Combine(Path.GetTempPath(), $"monitaris-{Guid.NewGuid():N}.zip");
        try
        {
            var skipped = 0;
            using (var stream = new FileStream(tempFile, FileMode.CreateNew, FileAccess.ReadWrite))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var file in directory.EnumerateFiles("*", walkOptions))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var entryName = Path.GetRelativePath(fullPath, file.FullName).Replace('\\', '/');
                    try
                    {
                        using var source = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                        var modified = file.LastWriteTime;
                        if (modified.Year is >= 1980 and <= 2107)
                        {
                            // O .zip só guarda datas nesse intervalo.
                            entry.LastWriteTime = modified;
                        }
                        using var target = entry.Open();
                        source.CopyTo(target);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        skipped++;
                    }

                    if (stream.Length > max)
                    {
                        throw new InvalidOperationException(
                            $"A pasta compactada passou de {FormatSize(max)}; baixe por partes.");
                    }
                }

                // Pastas vazias também entram, para a estrutura chegar igual.
                foreach (var sub in directory.EnumerateDirectories("*", walkOptions))
                {
                    try
                    {
                        if (!sub.EnumerateFileSystemInfos().Any())
                        {
                            zip.CreateEntry(Path.GetRelativePath(fullPath, sub.FullName).Replace('\\', '/') + "/");
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Pasta sem leitura: fica de fora.
                    }
                }

                if (skipped > 0)
                {
                    var note = zip.CreateEntry("_LEIA-ME_arquivos_pulados.txt");
                    using var writer = new StreamWriter(note.Open());
                    writer.Write($"{skipped} arquivo(s) estavam em uso ou sem permissão de leitura e ficaram de fora.");
                }
            }

            var size = new FileInfo(tempFile).Length;
            if (size > max)
            {
                throw new InvalidOperationException($"A pasta compactada passou de {FormatSize(max)}; baixe por partes.");
            }
            return new PreparedUpload(tempFile, $"{folderName}.zip", size, tempFile);
        }
        catch
        {
            TryDelete(tempFile);
            throw;
        }
    }

    public static void TryDelete(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }
        try
        {
            File.Delete(path);
        }
        catch
        {
            // Arquivo temporário: o sistema limpa depois.
        }
    }

    public static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : $"{value:0.#} {units[unit]}";
    }

    private static DeviceFileEntry ToEntry(FileSystemInfo info)
    {
        var isDirectory = (info.Attributes & FileAttributes.Directory) != 0;
        long? size = null;
        if (!isDirectory && info is FileInfo file)
        {
            size = SafeLength(file);
        }

        DateTimeOffset? modified = null;
        try
        {
            modified = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
        }
        catch
        {
            // Sem data.
        }

        return new DeviceFileEntry
        {
            Name = info.Name,
            FullPath = info.FullName,
            IsDirectory = isDirectory,
            Size = size,
            Modified = modified,
            Hidden = info.Name.StartsWith('.') || (info.Attributes & FileAttributes.Hidden) != 0,
            Kind = IsLink(info) ? "link" : null
        };
    }

    private static List<DeviceFileEntry> GetPlaces()
    {
        var places = new List<DeviceFileEntry>();
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        void Add(string path, string name, string kind, long? size = null, long? free = null)
        {
            try
            {
                if (Directory.Exists(path) && seen.Add(path))
                {
                    places.Add(new DeviceFileEntry
                    {
                        Name = name,
                        FullPath = path,
                        IsDirectory = true,
                        Kind = kind,
                        Size = size,
                        FreeSpace = free
                    });
                }
            }
            catch
            {
                // Local inacessível: fica de fora.
            }
        }

        if (!OperatingSystem.IsWindows())
        {
            Add("/", "/ (raiz)", "drive");
        }

        foreach (var drive in SafeDrives())
        {
            if (OperatingSystem.IsWindows())
            {
                var label = string.IsNullOrWhiteSpace(drive.label) ? drive.name.TrimEnd('\\') : $"{drive.label} ({drive.name.TrimEnd('\\')})";
                Add(drive.name, label, "drive", drive.size, drive.free);
            }
            else if (drive.name.StartsWith("/media/") || drive.name.StartsWith("/mnt/") || drive.name.StartsWith("/run/media/"))
            {
                Add(drive.name, drive.name, "drive", drive.size, drive.free);
            }
            else if (drive.name == "/")
            {
                var root = places.FirstOrDefault(x => x.FullPath == "/");
                if (root is not null)
                {
                    root.Size = drive.size;
                    root.FreeSpace = drive.free;
                }
            }
        }

        if (OperatingSystem.IsWindows())
        {
            var usersRoot = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "Users");
            foreach (var profile in SafeDirectories(usersRoot))
            {
                if (profile.Name is "Default" or "Default User" or "All Users" or "Public" ||
                    (profile.Attributes & (FileAttributes.Hidden | FileAttributes.ReparsePoint)) != 0)
                {
                    continue;
                }
                Add(profile.FullName, profile.Name, "user");
                Add(Path.Combine(profile.FullName, "Desktop"), $"{profile.Name} › Área de Trabalho", "user");
                Add(Path.Combine(profile.FullName, "Downloads"), $"{profile.Name} › Downloads", "user");
                Add(Path.Combine(profile.FullName, "Documents"), $"{profile.Name} › Documentos", "user");
            }
            Add(Path.Combine(usersRoot, "Public", "Desktop"), "Área de Trabalho pública", "user");
            Add(Path.GetTempPath().TrimEnd('\\'), "Temp do sistema", "other");
        }
        else
        {
            foreach (var home in SafeDirectories("/home"))
            {
                Add(home.FullName, home.Name, "user");
            }
            Add("/root", "root", "user");
            Add("/tmp", "/tmp", "other");
            Add("/var/log", "/var/log", "other");
        }

        return places;
    }

    private static IEnumerable<(string name, string label, long? size, long? free)> SafeDrives()
    {
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch
        {
            yield break;
        }

        foreach (var drive in drives)
        {
            (string, string, long?, long?)? item = null;
            try
            {
                if (drive.IsReady &&
                    drive.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Network &&
                    !_pseudoFileSystems.Contains(drive.DriveFormat))
                {
                    item = (drive.Name, OperatingSystem.IsWindows() ? drive.VolumeLabel : string.Empty, drive.TotalSize, drive.AvailableFreeSpace);
                }
            }
            catch
            {
                // Unidade sumiu ou sem leitura.
            }

            if (item is not null)
            {
                yield return item.Value;
            }
        }
    }

    private static IEnumerable<DirectoryInfo> SafeDirectories(string path)
    {
        try
        {
            return new DirectoryInfo(path).Exists
                ? new DirectoryInfo(path).EnumerateDirectories("*", _listOptions).OrderBy(x => x.Name).ToList()
                : [];
        }
        catch
        {
            return [];
        }
    }

    private static bool IsRoot(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        return !string.IsNullOrEmpty(root) &&
            string.Equals(
                fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLink(FileSystemInfo info)
    {
        try
        {
            return info.LinkTarget is not null;
        }
        catch
        {
            return false;
        }
    }

    private static long SafeLength(FileInfo file)
    {
        try
        {
            return file.Length;
        }
        catch
        {
            return 0;
        }
    }

    private static void ClearReadOnly(DirectoryInfo directory)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (var file in directory.EnumerateFiles("*", new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        }))
        {
            try
            {
                if (file.IsReadOnly)
                {
                    file.IsReadOnly = false;
                }
            }
            catch
            {
                // O Delete conta o erro.
            }
        }
    }

    /// <summary>No Linux, a pasta criada como root fica com o mesmo dono da pasta onde foi criada.</summary>
    private static void MatchOwnerWithParent(string path, string parent)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var psi = new ProcessStartInfo("chown")
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            psi.ArgumentList.Add($"--reference={parent}");
            psi.ArgumentList.Add(path);
            using var process = Process.Start(psi);
            process?.WaitForExit(5000);
        }
        catch
        {
            // Sem chown: a pasta fica do root.
        }
    }
}
