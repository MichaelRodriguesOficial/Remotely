using Microsoft.Win32;
using Monitaris.Shared.Models.Deploy;
using System;
using System.Linq;
using System.Runtime.Versioning;

namespace Monitaris.Agent.Services.Deploy;

/// <summary>Verificações de registro do Windows (procura na visão 64 e 32 bits).</summary>
[SupportedOSPlatform("windows")]
internal static class RegistryCheck
{
    public static bool Evaluate(DeployCheck check)
    {
        var (hive, subKey) = Parse(check.Path);
        var valueName = check.Name?.Trim() ?? string.Empty;
        var keyFound = false;
        var valueFound = false;
        string? value = null;

        foreach (var view in Environment.Is64BitOperatingSystem ? new[] { RegistryView.Registry64, RegistryView.Registry32 } : new[] { RegistryView.Default })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var key = string.IsNullOrEmpty(subKey) ? root : root.OpenSubKey(subKey);
            if (key is null)
            {
                continue;
            }

            keyFound = true;
            if (key.GetValueNames().Contains(valueName, StringComparer.OrdinalIgnoreCase) ||
                (valueName.Length == 0 && key.GetValue(null) is not null))
            {
                valueFound = true;
                value = Format(key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
                break;
            }
        }

        var expected = check.Value?.Trim() ?? string.Empty;
        return check.Type switch
        {
            DeployCheckTypes.RegistryKeyExists => keyFound,
            DeployCheckTypes.RegistryKeyMissing => !keyFound,
            DeployCheckTypes.RegistryValueExists => valueFound,
            DeployCheckTypes.RegistryValueMissing => !valueFound,
            DeployCheckTypes.RegistryValueEquals => valueFound && string.Equals(value, expected, StringComparison.OrdinalIgnoreCase),
            DeployCheckTypes.RegistryValueDiffers => !valueFound || !string.Equals(value, expected, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static string? Format(object? value) => value switch
    {
        null => null,
        string[] lines => string.Join("\n", lines),
        byte[] bytes => Convert.ToHexString(bytes),
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)
    };

    private static (RegistryHive Hive, string SubKey) Parse(string? path)
    {
        var value = (path ?? string.Empty).Trim().Replace('/', '\\').Trim('\\');
        if (value.StartsWith("Registry::", StringComparison.OrdinalIgnoreCase))
        {
            value = value["Registry::".Length..];
        }
        var split = value.IndexOf('\\');
        var hiveName = (split < 0 ? value : value[..split]).TrimEnd(':').ToUpperInvariant();
        var subKey = split < 0 ? string.Empty : value[(split + 1)..];
        var hive = hiveName switch
        {
            "HKLM" or "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine,
            "HKCU" or "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
            "HKCR" or "HKEY_CLASSES_ROOT" => RegistryHive.ClassesRoot,
            "HKU" or "HKEY_USERS" => RegistryHive.Users,
            "HKCC" or "HKEY_CURRENT_CONFIG" => RegistryHive.CurrentConfig,
            _ => throw new ArgumentException($"chave do registro inválida: {path} (use HKLM\\...)")
        };
        return (hive, subKey);
    }
}
