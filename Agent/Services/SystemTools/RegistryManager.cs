using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Monitaris.Shared.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using System.Threading;

namespace Monitaris.Agent.Services.SystemTools;

/// <summary>
/// Aba Registro: lê, busca, edita e exporta o registro do Windows (visão de 64 bits).
/// Antes de apagar ou sobrescrever algo, guarda uma cópia .reg em ProgramData\Monitaris\RegistryBackups.
/// </summary>
[SupportedOSPlatform("windows")]
public static class RegistryManager
{
    private static readonly TimeSpan BackupRetention = TimeSpan.FromDays(30);

    public static string BackupFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Monitaris", "RegistryBackups");

    public static DeviceRegistryListing List(string? path)
    {
        if (!RegistryRules.TryNormalize(path, out var normalized, out var error))
        {
            return new DeviceRegistryListing { Path = path ?? string.Empty, Error = error };
        }

        var listing = new DeviceRegistryListing
        {
            Path = normalized,
            ParentPath = RegistryRules.Parent(normalized)
        };

        if (normalized.Length == 0)
        {
            foreach (var hive in RegistryRules.Hives)
            {
                using var root = OpenRoot(hive);
                listing.SubKeys.Add(new DeviceRegistryKey
                {
                    Name = hive,
                    FullPath = hive,
                    SubKeyCount = SafeCount(() => root.SubKeyCount),
                    ValueCount = SafeCount(() => root.ValueCount)
                });
            }
            return listing;
        }

        try
        {
            using var key = Open(normalized, writable: false);
            if (key is null)
            {
                listing.Error = "Chave não encontrada. Ela pode ter sido apagada.";
                return listing;
            }

            var names = key.GetSubKeyNames().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            listing.Truncated = names.Count > RegistryRules.MaxSubKeys;
            var isUsers = normalized.Equals(RegistryRules.Users, StringComparison.OrdinalIgnoreCase);
            foreach (var name in names.Take(RegistryRules.MaxSubKeys))
            {
                var item = new DeviceRegistryKey { Name = name, FullPath = RegistryRules.Combine(normalized, name) };
                try
                {
                    using var child = key.OpenSubKey(name, false);
                    if (child is not null)
                    {
                        item.SubKeyCount = SafeCount(() => child.SubKeyCount);
                        item.ValueCount = SafeCount(() => child.ValueCount);
                    }
                }
                catch
                {
                    // Sem acesso à subchave: mostra assim mesmo.
                }
                if (isUsers)
                {
                    item.Description = AccountName(name);
                }
                listing.SubKeys.Add(item);
            }

            var valueNames = key.GetValueNames()
                .OrderBy(x => x.Length == 0 ? 0 : 1)
                .ThenBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();
            listing.Truncated |= valueNames.Count > RegistryRules.MaxValues;
            foreach (var name in valueNames.Take(RegistryRules.MaxValues))
            {
                listing.Values.Add(ReadValue(key, name));
            }
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
        {
            listing.Error = "Sem acesso a esta chave (nem como sistema).";
        }
        catch (Exception ex)
        {
            listing.Error = "Não foi possível ler a chave: " + ex.Message;
        }

        return listing;
    }

    public static DeviceRegistrySearchResult Search(string? path, string? text, bool searchData, CancellationToken cancellationToken)
    {
        var result = new DeviceRegistrySearchResult();
        if (!RegistryRules.TryNormalize(path, out var normalized, out var error))
        {
            result.Error = error;
            return result;
        }
        if (normalized.Length == 0)
        {
            result.Error = "Abra uma chave antes de buscar (ex.: HKEY_LOCAL_MACHINE\\SOFTWARE).";
            return result;
        }
        var term = text?.Trim() ?? string.Empty;
        if (term.Length < 2)
        {
            result.Error = "Digite ao menos 2 letras.";
            return result;
        }

        var watch = Stopwatch.StartNew();
        var pending = new Stack<string>();
        pending.Push(normalized);

        bool Full() => result.Matches.Count >= RegistryRules.MaxSearchResults;

        while (pending.Count > 0)
        {
            if (cancellationToken.IsCancellationRequested ||
                watch.Elapsed.TotalSeconds > RegistryRules.SearchSeconds ||
                result.KeysVisited >= RegistryRules.MaxSearchKeys ||
                Full())
            {
                result.Incomplete = true;
                break;
            }

            var current = pending.Pop();
            result.KeysVisited++;
            try
            {
                using var key = Open(current, writable: false);
                if (key is null)
                {
                    continue;
                }

                foreach (var valueName in key.GetValueNames())
                {
                    if (Full())
                    {
                        break;
                    }
                    var nameHit = valueName.Contains(term, StringComparison.OrdinalIgnoreCase);
                    var value = searchData || nameHit ? ReadValue(key, valueName) : null;
                    var dataHit = searchData && value is not null &&
                        value.Kind is RegistryValueKinds.String or RegistryValueKinds.ExpandString or RegistryValueKinds.MultiString &&
                        value.Data.Contains(term, StringComparison.OrdinalIgnoreCase);
                    if (nameHit || dataHit)
                    {
                        result.Matches.Add(new DeviceRegistryMatch
                        {
                            KeyPath = current,
                            ValueName = valueName,
                            Kind = value?.Kind,
                            Data = value?.Data
                        });
                    }
                }

                var children = key.GetSubKeyNames();
                foreach (var child in children.Reverse())
                {
                    var childPath = RegistryRules.Combine(current, child);
                    if (child.Contains(term, StringComparison.OrdinalIgnoreCase) && !Full())
                    {
                        result.Matches.Add(new DeviceRegistryMatch { KeyPath = childPath });
                    }
                    pending.Push(childPath);
                }
            }
            catch
            {
                // Chaves sem acesso ficam de fora da busca.
            }
        }

        result.Matches = result.Matches
            .OrderBy(x => x.KeyPath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.ValueName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return result;
    }

    public static DeviceRegistryExport Export(string? path)
    {
        if (!RegistryRules.TryNormalize(path, out var normalized, out var error))
        {
            return new DeviceRegistryExport { Error = error };
        }
        if (normalized.Length == 0)
        {
            return new DeviceRegistryExport { Error = "Abra uma chave para exportar." };
        }

        var writer = new RegFileWriter();
        var exportError = WriteTree(normalized, writer);
        if (exportError is not null)
        {
            return new DeviceRegistryExport { Error = exportError };
        }

        var name = normalized.Split('\\').Last();
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }
        return new DeviceRegistryExport { FileName = name + ".reg", Content = writer.ToString() };
    }

    public static DeviceCommandResult Edit(DeviceRegistryEdit edit)
    {
        if (!RegistryOperations.IsKnown(edit.Operation))
        {
            return DeviceCommandResult.Fail("Operação desconhecida.");
        }
        if (!RegistryRules.TryNormalize(edit.KeyPath, out var keyPath, out var error))
        {
            return DeviceCommandResult.Fail(error);
        }
        if (keyPath.Length == 0)
        {
            return DeviceCommandResult.Fail("Abra uma chave antes.");
        }

        try
        {
            return edit.Operation switch
            {
                RegistryOperations.CreateKey => CreateKey(keyPath, edit.Name),
                RegistryOperations.RenameKey => RenameKey(keyPath, edit.NewName),
                RegistryOperations.DeleteKey => DeleteKey(keyPath),
                RegistryOperations.SetValue => SetValue(keyPath, edit.Name ?? string.Empty, edit.Kind, edit.Data),
                RegistryOperations.RenameValue => RenameValue(keyPath, edit.Name ?? string.Empty, edit.NewName ?? string.Empty),
                RegistryOperations.DeleteValue => DeleteValue(keyPath, edit.Name ?? string.Empty),
                _ => DeviceCommandResult.Fail("Operação desconhecida.")
            };
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
        {
            return DeviceCommandResult.Fail("O Windows não deixou alterar esta chave (sem permissão, nem como sistema).");
        }
        catch (Exception ex)
        {
            return DeviceCommandResult.Fail("Não foi possível alterar o registro: " + ex.Message);
        }
    }

    private static DeviceCommandResult CreateKey(string parentPath, string? name)
    {
        if (!RegistryRules.IsValidKeyName(name, out var error))
        {
            return DeviceCommandResult.Fail(error);
        }
        name = name!.Trim();
        using var parent = Open(parentPath, writable: true);
        if (parent is null)
        {
            return DeviceCommandResult.Fail("A chave de cima não existe mais.");
        }
        using (var existing = parent.OpenSubKey(name, false))
        {
            if (existing is not null)
            {
                return DeviceCommandResult.Fail($"Já existe uma chave \"{name}\" aqui.");
            }
        }
        using var created = parent.CreateSubKey(name, true);
        return created is null
            ? DeviceCommandResult.Fail("O Windows não criou a chave.")
            : DeviceCommandResult.Ok($"Chave \"{name}\" criada.");
    }

    private static DeviceCommandResult RenameKey(string keyPath, string? newName)
    {
        if (RegistryRules.IsProtectedKey(keyPath))
        {
            return DeviceCommandResult.Fail("Esta chave é essencial ao Windows e não pode ser renomeada por aqui.");
        }
        if (!RegistryRules.IsValidKeyName(newName, out var error))
        {
            return DeviceCommandResult.Fail(error);
        }
        newName = newName!.Trim();
        var parentPath = RegistryRules.Parent(keyPath)!;
        var oldName = keyPath[(parentPath.Length + 1)..];
        if (string.Equals(oldName, newName, StringComparison.Ordinal))
        {
            return DeviceCommandResult.Ok("Nada mudou.");
        }

        using var parent = Open(parentPath, writable: true);
        if (parent is null)
        {
            return DeviceCommandResult.Fail("A chave de cima não existe mais.");
        }
        if (!string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
        {
            using var existing = parent.OpenSubKey(newName, false);
            if (existing is not null)
            {
                return DeviceCommandResult.Fail($"Já existe uma chave \"{newName}\" aqui.");
            }
        }

        var status = RegRenameKey(parent.Handle, oldName, newName);
        return status == 0
            ? DeviceCommandResult.Ok($"Chave renomeada para \"{newName}\".")
            : DeviceCommandResult.Fail($"O Windows recusou renomear (código {status}).");
    }

    private static DeviceCommandResult DeleteKey(string keyPath)
    {
        if (RegistryRules.IsProtectedKey(keyPath))
        {
            return DeviceCommandResult.Fail("Esta chave é essencial ao Windows e não pode ser apagada por aqui.");
        }

        var parentPath = RegistryRules.Parent(keyPath)!;
        var name = keyPath[(parentPath.Length + 1)..];
        using var parent = Open(parentPath, writable: true);
        if (parent is null)
        {
            return DeviceCommandResult.Fail("A chave de cima não existe mais.");
        }

        var writer = new RegFileWriter();
        var exportError = WriteTree(keyPath, writer);
        if (exportError is not null)
        {
            return DeviceCommandResult.Fail("Sem cópia de segurança, a chave não foi apagada. " + exportError);
        }
        var backup = SaveBackup(keyPath, writer.ToString());

        parent.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
        return DeviceCommandResult.Ok($"Chave \"{name}\" apagada. Cópia de segurança: {backup}");
    }

    private static DeviceCommandResult SetValue(string keyPath, string name, string? kind, string? data)
    {
        if (!RegistryValueKinds.IsEditable(kind))
        {
            return DeviceCommandResult.Fail("Tipo de valor não suportado.");
        }
        if (!RegistryRules.IsValidValueName(name, out var nameError))
        {
            return DeviceCommandResult.Fail(nameError);
        }
        if (!RegistryRules.TryParseData(kind, data, out var value, out var dataError))
        {
            return DeviceCommandResult.Fail(dataError);
        }

        using var key = Open(keyPath, writable: true);
        if (key is null)
        {
            return DeviceCommandResult.Fail("Chave não encontrada.");
        }

        string? backup = null;
        if (key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            backup = BackupValue(key, keyPath, name);
        }

        key.SetValue(name, value, ToValueKind(kind!));
        var label = name.Length == 0 ? "(Padrão)" : name;
        return DeviceCommandResult.Ok(backup is null
            ? $"Valor \"{label}\" criado."
            : $"Valor \"{label}\" salvo. Cópia do anterior: {backup}");
    }

    private static DeviceCommandResult RenameValue(string keyPath, string name, string newName)
    {
        if (newName.Length == 0)
        {
            return DeviceCommandResult.Fail("Digite um nome.");
        }
        if (!RegistryRules.IsValidValueName(newName, out var error))
        {
            return DeviceCommandResult.Fail(error);
        }
        using var key = Open(keyPath, writable: true);
        if (key is null)
        {
            return DeviceCommandResult.Fail("Chave não encontrada.");
        }
        var names = key.GetValueNames();
        if (!names.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return DeviceCommandResult.Fail("O valor não existe mais.");
        }
        if (!string.Equals(name, newName, StringComparison.OrdinalIgnoreCase) &&
            names.Contains(newName, StringComparer.OrdinalIgnoreCase))
        {
            return DeviceCommandResult.Fail($"Já existe um valor \"{newName}\".");
        }

        var kind = key.GetValueKind(name);
        var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null)
        {
            return DeviceCommandResult.Fail("Não foi possível ler o valor.");
        }
        key.SetValue(newName, value, kind);
        if (!string.Equals(name, newName, StringComparison.OrdinalIgnoreCase))
        {
            key.DeleteValue(name, false);
        }
        return DeviceCommandResult.Ok($"Valor renomeado para \"{newName}\".");
    }

    private static DeviceCommandResult DeleteValue(string keyPath, string name)
    {
        using var key = Open(keyPath, writable: true);
        if (key is null)
        {
            return DeviceCommandResult.Fail("Chave não encontrada.");
        }
        if (!key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return DeviceCommandResult.Ok("O valor já não existia.");
        }
        var backup = BackupValue(key, keyPath, name);
        key.DeleteValue(name, false);
        return DeviceCommandResult.Ok($"Valor \"{(name.Length == 0 ? "(Padrão)" : name)}\" apagado. Cópia de segurança: {backup}");
    }

    private static string BackupValue(RegistryKey key, string keyPath, string name)
    {
        var writer = new RegFileWriter();
        writer.Key(keyPath);
        var kind = ToKindName(key.GetValueKind(name));
        writer.Value(name, kind, key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
        return SaveBackup(keyPath, writer.ToString());
    }

    private static string SaveBackup(string keyPath, string content)
    {
        Directory.CreateDirectory(BackupFolder);
        foreach (var old in Directory.EnumerateFiles(BackupFolder, "*.reg"))
        {
            try
            {
                if (DateTime.Now - File.GetCreationTime(old) > BackupRetention)
                {
                    File.Delete(old);
                }
            }
            catch
            {
                // Limpeza é só uma gentileza.
            }
        }

        var name = keyPath.Split('\\').Last();
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }
        if (name.Length > 60)
        {
            name = name[..60];
        }
        var file = Path.Combine(BackupFolder, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}_{name}.reg");
        // Unicode com BOM, como o regedit grava.
        File.WriteAllText(file, content, System.Text.Encoding.Unicode);
        return file;
    }

    /// <summary>Escreve a chave e as subchaves; devolve o erro, se houver.</summary>
    private static string? WriteTree(string keyPath, RegFileWriter writer)
    {
        var pending = new Stack<string>();
        pending.Push(keyPath);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            using var key = Open(current, writable: false);
            if (key is null)
            {
                if (current == keyPath)
                {
                    return "Chave não encontrada.";
                }
                continue;
            }

            writer.Key(current);
            foreach (var name in key.GetValueNames().OrderBy(x => x.Length == 0 ? 0 : 1).ThenBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                writer.Value(name, ToKindName(key.GetValueKind(name)),
                    key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
            }
            if (writer.Length > RegistryRules.MaxExportChars)
            {
                return $"A chave é grande demais (mais de {RegistryRules.MaxExportChars / 1024 / 1024} MB em .reg).";
            }
            foreach (var child in key.GetSubKeyNames().OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
            {
                pending.Push(RegistryRules.Combine(current, child));
            }
        }
        return null;
    }

    private static DeviceRegistryValue ReadValue(RegistryKey key, string name)
    {
        var item = new DeviceRegistryValue { Name = name };
        try
        {
            var kind = key.GetValueKind(name);
            item.Kind = ToKindName(kind);
            var data = RegistryRules.FormatData(item.Kind, key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
            if (data.Length > RegistryRules.MaxDataChars)
            {
                item.Data = data[..RegistryRules.MaxDataChars];
                item.Truncated = true;
            }
            else
            {
                item.Data = data;
            }
        }
        catch (Exception ex)
        {
            item.Kind = RegistryValueKinds.None;
            item.Data = "(não foi possível ler: " + ex.Message + ")";
        }
        return item;
    }

    private static string ToKindName(RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.String => RegistryValueKinds.String,
        RegistryValueKind.ExpandString => RegistryValueKinds.ExpandString,
        RegistryValueKind.MultiString => RegistryValueKinds.MultiString,
        RegistryValueKind.DWord => RegistryValueKinds.DWord,
        RegistryValueKind.QWord => RegistryValueKinds.QWord,
        RegistryValueKind.Binary => RegistryValueKinds.Binary,
        _ => RegistryValueKinds.None
    };

    private static RegistryValueKind ToValueKind(string kind) => kind switch
    {
        RegistryValueKinds.String => RegistryValueKind.String,
        RegistryValueKinds.ExpandString => RegistryValueKind.ExpandString,
        RegistryValueKinds.MultiString => RegistryValueKind.MultiString,
        RegistryValueKinds.DWord => RegistryValueKind.DWord,
        RegistryValueKinds.QWord => RegistryValueKind.QWord,
        _ => RegistryValueKind.Binary
    };

    private static RegistryKey OpenRoot(string hive)
    {
        var baseKey = hive switch
        {
            RegistryRules.LocalMachine => RegistryHive.LocalMachine,
            RegistryRules.Users => RegistryHive.Users,
            RegistryRules.ClassesRoot => RegistryHive.ClassesRoot,
            RegistryRules.CurrentConfig => RegistryHive.CurrentConfig,
            _ => throw new ArgumentException("Raiz desconhecida.", nameof(hive))
        };
        return RegistryKey.OpenBaseKey(baseKey, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
    }

    private static RegistryKey? Open(string normalizedPath, bool writable)
    {
        var (hive, subKey) = RegistryRules.Split(normalizedPath);
        var root = OpenRoot(hive);
        if (subKey.Length == 0)
        {
            return root;
        }
        using (root)
        {
            return root.OpenSubKey(subKey, writable);
        }
    }

    private static int SafeCount(Func<int> count)
    {
        try
        {
            return count();
        }
        catch
        {
            return 0;
        }
    }

    private static string? AccountName(string sid)
    {
        try
        {
            var name = sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase) ? sid[..^8] : sid;
            var account = new SecurityIdentifier(name).Translate(typeof(NTAccount)).Value;
            return sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase) ? account + " (classes)" : account;
        }
        catch
        {
            return sid.Equals(".DEFAULT", StringComparison.OrdinalIgnoreCase) ? "Usuário padrão (tela de logon)" : null;
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegRenameKey(SafeRegistryHandle hKey, string lpSubKeyName, string lpNewKeyName);
}
