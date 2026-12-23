using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Monitaris.Shared.Models;

/// <summary>Tipos de valor do registro, como o regedit mostra.</summary>
public static class RegistryValueKinds
{
    public const string String = "REG_SZ";
    public const string ExpandString = "REG_EXPAND_SZ";
    public const string MultiString = "REG_MULTI_SZ";
    public const string DWord = "REG_DWORD";
    public const string QWord = "REG_QWORD";
    public const string Binary = "REG_BINARY";
    public const string None = "REG_NONE";

    /// <summary>Tipos que dá para criar e editar pela tela.</summary>
    public static readonly string[] Editable = [String, ExpandString, MultiString, DWord, QWord, Binary];

    public static bool IsEditable(string? kind) => Editable.Contains(kind);

    public static string Label(string? kind) => kind switch
    {
        String => "Texto",
        ExpandString => "Texto expansível",
        MultiString => "Várias linhas",
        DWord => "Número (32 bits)",
        QWord => "Número (64 bits)",
        Binary => "Binário",
        None => "Nenhum",
        _ => kind ?? string.Empty
    };

    public static string Icon(string? kind) => kind switch
    {
        String or ExpandString or MultiString => "fa-solid fa-font",
        DWord or QWord => "fa-solid fa-hashtag",
        _ => "fa-solid fa-barcode"
    };
}

/// <summary>Operações de edição do registro (aba Registro).</summary>
public static class RegistryOperations
{
    public const string CreateKey = "create-key";
    public const string RenameKey = "rename-key";
    public const string DeleteKey = "delete-key";
    public const string SetValue = "set-value";
    public const string RenameValue = "rename-value";
    public const string DeleteValue = "delete-value";

    public static readonly string[] All = [CreateKey, RenameKey, DeleteKey, SetValue, RenameValue, DeleteValue];

    public static bool IsKnown(string? operation) => All.Contains(operation);
}

public class DeviceRegistryKey
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public int SubKeyCount { get; set; }
    public int ValueCount { get; set; }

    /// <summary>Nome amigável (ex.: conta do perfil em HKEY_USERS).</summary>
    public string? Description { get; set; }
}

public class DeviceRegistryValue
{
    /// <summary>Vazio = "(Padrão)".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Um de <see cref="RegistryValueKinds"/>.</summary>
    public string Kind { get; set; } = RegistryValueKinds.String;

    /// <summary>
    /// Dados como texto: números em decimal, binário em hexadecimal ("01 0A FF"),
    /// várias linhas separadas por "\n".
    /// </summary>
    public string Data { get; set; } = string.Empty;

    /// <summary>Os dados foram cortados por serem grandes demais.</summary>
    public bool Truncated { get; set; }
}

public class DeviceRegistryListing
{
    /// <summary>Caminho completo (ex.: "HKEY_LOCAL_MACHINE\SOFTWARE"). Vazio = raízes.</summary>
    public string Path { get; set; } = string.Empty;
    public string? ParentPath { get; set; }
    public List<DeviceRegistryKey> SubKeys { get; set; } = [];
    public List<DeviceRegistryValue> Values { get; set; } = [];
    public bool Truncated { get; set; }
    public string? Error { get; set; }
}

public class DeviceRegistryMatch
{
    public string KeyPath { get; set; } = string.Empty;

    /// <summary>null = o nome da chave bateu.</summary>
    public string? ValueName { get; set; }
    public string? Kind { get; set; }
    public string? Data { get; set; }
}

public class DeviceRegistrySearchResult
{
    public List<DeviceRegistryMatch> Matches { get; set; } = [];
    public int KeysVisited { get; set; }

    /// <summary>Parou antes de olhar tudo (limite de resultados, de chaves ou de tempo).</summary>
    public bool Incomplete { get; set; }
    public string? Error { get; set; }
}

public class DeviceRegistryEdit
{
    /// <summary>Um de <see cref="RegistryOperations"/>.</summary>
    public string Operation { get; set; } = string.Empty;

    /// <summary>Chave onde a operação acontece (para chaves: a própria chave; para criar: a chave de cima).</summary>
    public string KeyPath { get; set; } = string.Empty;

    /// <summary>Nome da chave nova ou do valor.</summary>
    public string? Name { get; set; }
    public string? NewName { get; set; }
    public string? Kind { get; set; }
    public string? Data { get; set; }
}

public class DeviceRegistryExport
{
    public string FileName { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string? Error { get; set; }
}

/// <summary>Regras e limites da aba Registro (servidor e agente usam as mesmas).</summary>
public static class RegistryRules
{
    public const int MaxSubKeys = 3000;
    public const int MaxValues = 2000;
    public const int MaxDataChars = 4096;
    public const int MaxSearchResults = 200;
    public const int MaxSearchKeys = 300_000;
    public const int SearchSeconds = 25;
    public const int MaxExportChars = 20 * 1024 * 1024;
    public const int MaxNameLength = 255;

    public const string LocalMachine = "HKEY_LOCAL_MACHINE";
    public const string Users = "HKEY_USERS";
    public const string ClassesRoot = "HKEY_CLASSES_ROOT";
    public const string CurrentConfig = "HKEY_CURRENT_CONFIG";
    public const string CurrentUser = "HKEY_CURRENT_USER";

    /// <summary>Raízes mostradas. HKEY_CURRENT_USER do agente seria o perfil do SYSTEM: o do usuário fica em HKEY_USERS.</summary>
    public static readonly string[] Hives = [LocalMachine, Users, ClassesRoot, CurrentConfig];

    private static readonly Dictionary<string, string> _aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["HKLM"] = LocalMachine,
        [LocalMachine] = LocalMachine,
        ["HKU"] = Users,
        [Users] = Users,
        ["HKCR"] = ClassesRoot,
        [ClassesRoot] = ClassesRoot,
        ["HKCC"] = CurrentConfig,
        [CurrentConfig] = CurrentConfig,
        ["HKCU"] = CurrentUser,
        [CurrentUser] = CurrentUser,
    };

    /// <summary>Chaves que a tela nunca apaga nem renomeia (além das raízes e do primeiro nível).</summary>
    private static readonly string[] _protected =
    [
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet",
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services",
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control",
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Enum",
        @"HKEY_LOCAL_MACHINE\SYSTEM\ControlSet001",
        @"HKEY_LOCAL_MACHINE\SYSTEM\ControlSet002",
        @"HKEY_LOCAL_MACHINE\SYSTEM\Setup",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies",
    ];

    /// <summary>
    /// Deixa o caminho no formato completo ("HKLM\Software\" → "HKEY_LOCAL_MACHINE\Software").
    /// Aceita o "Computador\" que o regedit copia. Vazio continua vazio (lista as raízes).
    /// </summary>
    public static bool TryNormalize(string? path, out string normalized, out string error)
    {
        normalized = string.Empty;
        error = string.Empty;

        var text = (path ?? string.Empty).Trim().Trim('"').Replace('/', '\\');
        while (text.Contains(@"\\"))
        {
            text = text.Replace(@"\\", @"\");
        }
        text = text.Trim('\\');

        foreach (var prefix in new[] { "Computador", "Computer" })
        {
            if (text.Equals(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (text.StartsWith(prefix + @"\", StringComparison.OrdinalIgnoreCase))
            {
                text = text[(prefix.Length + 1)..];
            }
        }

        if (text.Length == 0)
        {
            return true;
        }

        var parts = text.Split('\\');
        if (!_aliases.TryGetValue(parts[0], out var hive))
        {
            error = $"\"{parts[0]}\" não é uma raiz do registro. Use HKLM, HKU, HKCR ou HKCC.";
            return false;
        }
        if (hive == CurrentUser)
        {
            error = "O agente roda como sistema: o HKEY_CURRENT_USER de cada usuário fica em HKEY_USERS\\<SID do usuário>.";
            return false;
        }

        parts[0] = hive;
        normalized = string.Join('\\', parts);
        return true;
    }

    /// <summary>Raiz e subchave ("HKEY_LOCAL_MACHINE", "SOFTWARE\X").</summary>
    public static (string Hive, string SubKey) Split(string normalizedPath)
    {
        var index = normalizedPath.IndexOf('\\');
        return index < 0
            ? (normalizedPath, string.Empty)
            : (normalizedPath[..index], normalizedPath[(index + 1)..]);
    }

    public static string? Parent(string normalizedPath)
    {
        if (string.IsNullOrEmpty(normalizedPath))
        {
            return null;
        }
        var index = normalizedPath.LastIndexOf('\\');
        return index < 0 ? string.Empty : normalizedPath[..index];
    }

    public static string Combine(string keyPath, string name) =>
        string.IsNullOrEmpty(keyPath) ? name : keyPath + "\\" + name;

    /// <summary>Partes do caminho para a trilha ("Computador › HKEY_LOCAL_MACHINE › SOFTWARE").</summary>
    public static List<(string Name, string Path)> Breadcrumbs(string normalizedPath)
    {
        var result = new List<(string, string)> { ("Computador", string.Empty) };
        if (string.IsNullOrEmpty(normalizedPath))
        {
            return result;
        }
        var current = string.Empty;
        foreach (var part in normalizedPath.Split('\\'))
        {
            current = Combine(current, part);
            result.Add((part, current));
        }
        return result;
    }

    /// <summary>Raiz, primeiro nível (ex.: HKLM\SOFTWARE) e chaves vitais do Windows não podem ser apagadas nem renomeadas.</summary>
    public static bool IsProtectedKey(string normalizedPath)
    {
        if (string.IsNullOrEmpty(normalizedPath) || normalizedPath.Count(x => x == '\\') < 2)
        {
            return true;
        }
        return _protected.Any(x => string.Equals(x, normalizedPath, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsValidKeyName(string? name, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            error = "Digite um nome.";
            return false;
        }
        if (name.Contains('\\'))
        {
            error = "O nome da chave não pode ter \"\\\".";
            return false;
        }
        if (name.Length > MaxNameLength)
        {
            error = $"Use no máximo {MaxNameLength} caracteres.";
            return false;
        }
        return true;
    }

    public static bool IsValidValueName(string? name, out string error)
    {
        error = string.Empty;
        if ((name ?? string.Empty).Length > 16383)
        {
            error = "Nome grande demais.";
            return false;
        }
        return true;
    }

    /// <summary>
    /// Converte o texto digitado no valor que vai para o registro.
    /// DWORD/QWORD aceitam decimal ou "0x" hexadecimal; binário aceita "01 0a ff", "01,0a,ff" ou "010aff".
    /// </summary>
    public static bool TryParseData(string? kind, string? text, out object value, out string error)
    {
        value = string.Empty;
        error = string.Empty;
        text ??= string.Empty;

        switch (kind)
        {
            case RegistryValueKinds.String:
            case RegistryValueKinds.ExpandString:
                value = text;
                return true;

            case RegistryValueKinds.MultiString:
                value = text.Replace("\r\n", "\n").Split('\n')
                    .Select(x => x.TrimEnd('\r'))
                    .Where(x => x.Length > 0)
                    .ToArray();
                return true;

            case RegistryValueKinds.DWord:
                if (TryParseNumber(text, uint.MaxValue, out var dword))
                {
                    // O .NET grava DWORD como int; o valor de bits é o mesmo.
                    value = unchecked((int)(uint)dword);
                    return true;
                }
                error = "Número inválido. Use de 0 a 4294967295 (ou 0x0 a 0xFFFFFFFF).";
                return false;

            case RegistryValueKinds.QWord:
                if (TryParseNumber(text, ulong.MaxValue, out var qword))
                {
                    value = unchecked((long)qword);
                    return true;
                }
                error = "Número inválido. Use de 0 a 18446744073709551615 (ou 0x...).";
                return false;

            case RegistryValueKinds.Binary:
                var hex = new string(text.Where(x => !char.IsWhiteSpace(x) && x != ',' && x != '-').ToArray());
                if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    hex = hex[2..];
                }
                if (hex.Length % 2 != 0 || !hex.All(Uri.IsHexDigit))
                {
                    error = "Binário inválido. Use pares hexadecimais, ex.: 01 0A FF.";
                    return false;
                }
                value = Convert.FromHexString(hex);
                return true;

            default:
                error = "Tipo de valor não suportado.";
                return false;
        }
    }

    private static bool TryParseNumber(string text, ulong max, out ulong number)
    {
        text = text.Trim().Replace("_", "");
        var ok = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? ulong.TryParse(text[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out number)
            : ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);
        return ok && number <= max;
    }

    /// <summary>Texto mostrado na tela para um valor lido do registro.</summary>
    public static string FormatData(string kind, object? value) => value switch
    {
        null => string.Empty,
        string[] lines => string.Join("\n", lines),
        byte[] bytes => FormatBinary(bytes),
        int number when kind == RegistryValueKinds.DWord => unchecked((uint)number).ToString(CultureInfo.InvariantCulture),
        long number when kind == RegistryValueKinds.QWord => unchecked((ulong)number).ToString(CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };

    public static string FormatBinary(byte[] bytes) =>
        string.Join(' ', bytes.Select(x => x.ToString("X2", CultureInfo.InvariantCulture)));

    /// <summary>"0x0000000a (10)", como o regedit mostra os números.</summary>
    public static string DisplayNumber(string kind, string data)
    {
        if (!ulong.TryParse(data, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return data;
        }
        var digits = kind == RegistryValueKinds.QWord ? 16 : 8;
        return $"0x{number.ToString("x" + digits, CultureInfo.InvariantCulture)} ({number})";
    }
}

/// <summary>Monta um arquivo .reg (Registry Editor 5.00), igual ao "Exportar" do regedit.</summary>
public sealed class RegFileWriter
{
    private readonly StringBuilder _builder = new("Windows Registry Editor Version 5.00\r\n");

    public int Length => _builder.Length;

    public void Key(string path)
    {
        _builder.Append("\r\n[").Append(path).Append("]\r\n");
    }

    public void Value(string name, string kind, object? value)
    {
        _builder.Append(name.Length == 0 ? "@" : Quote(name)).Append('=');
        switch (kind)
        {
            case RegistryValueKinds.String when value is string text:
                _builder.Append(Quote(text));
                break;
            case RegistryValueKinds.DWord when value is int number:
                _builder.Append("dword:").Append(unchecked((uint)number).ToString("x8", CultureInfo.InvariantCulture));
                break;
            case RegistryValueKinds.QWord when value is long number:
                _builder.Append("hex(b):").Append(Hex(BitConverter.GetBytes(number)));
                break;
            case RegistryValueKinds.ExpandString when value is string text:
                _builder.Append("hex(2):").Append(Hex(Encoding.Unicode.GetBytes(text + "\0")));
                break;
            case RegistryValueKinds.MultiString when value is string[] lines:
                _builder.Append("hex(7):").Append(Hex(Encoding.Unicode.GetBytes(string.Concat(lines.Select(x => x + "\0")) + "\0")));
                break;
            case RegistryValueKinds.Binary when value is byte[] bytes:
                _builder.Append("hex:").Append(Hex(bytes));
                break;
            default:
                _builder.Append("hex(0):").Append(value is byte[] raw ? Hex(raw) : string.Empty);
                break;
        }
        _builder.Append("\r\n");
    }

    public override string ToString() => _builder.ToString();

    private static string Quote(string text) =>
        "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n") + "\"";

    private static string Hex(byte[] bytes) =>
        string.Join(',', bytes.Select(x => x.ToString("x2", CultureInfo.InvariantCulture)));
}
