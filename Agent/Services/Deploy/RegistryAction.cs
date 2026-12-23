using Microsoft.Win32;
using Monitaris.Shared.Models;
using Monitaris.Shared.Models.Deploy;
using System;
using System.Linq;
using System.Runtime.Versioning;

namespace Monitaris.Agent.Services.Deploy;

/// <summary>Passo "Registro" dos pacotes: grava ou apaga um valor, ou apaga uma chave (visão de 64 bits).</summary>
[SupportedOSPlatform("windows")]
internal static class RegistryAction
{
    public static (bool Ok, string Detail) Apply(DeployAction action)
    {
        if (!RegistryRules.TryNormalize(action.Path, out var keyPath, out var error) || keyPath.Length == 0)
        {
            return (false, string.IsNullOrEmpty(error) ? "chave inválida" : error);
        }

        var (hiveName, subKey) = RegistryRules.Split(keyPath);
        var hive = hiveName switch
        {
            RegistryRules.LocalMachine => RegistryHive.LocalMachine,
            RegistryRules.Users => RegistryHive.Users,
            RegistryRules.ClassesRoot => RegistryHive.ClassesRoot,
            RegistryRules.CurrentConfig => RegistryHive.CurrentConfig,
            _ => (RegistryHive?)null
        };
        if (hive is null || subKey.Length == 0)
        {
            return (false, "informe uma chave abaixo da raiz");
        }

        using var root = RegistryKey.OpenBaseKey(hive.Value, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
        var name = action.ValueName ?? string.Empty;
        var label = name.Length == 0 ? "(Padrão)" : name;

        try
        {
            switch (action.RegistryMode ?? RegistryActionModes.SetValue)
            {
                case RegistryActionModes.DeleteKey:
                    {
                        if (RegistryRules.IsProtectedKey(keyPath))
                        {
                            return (false, "chave essencial do Windows: não apaga");
                        }
                        using (var existing = root.OpenSubKey(subKey, false))
                        {
                            if (existing is null)
                            {
                                return (true, $"{keyPath} já não existia");
                            }
                        }
                        root.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
                        return (true, $"{keyPath} apagada");
                    }
                case RegistryActionModes.DeleteValue:
                    {
                        using var key = root.OpenSubKey(subKey, true);
                        if (key is null || !key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase))
                        {
                            return (true, $"{label} já não existia");
                        }
                        key.DeleteValue(name, false);
                        return (true, $"{label} apagado de {keyPath}");
                    }
                default:
                    {
                        var kind = action.ValueKind ?? RegistryValueKinds.String;
                        if (!RegistryRules.TryParseData(kind, action.ValueData, out var value, out var dataError))
                        {
                            return (false, dataError);
                        }
                        using var key = root.CreateSubKey(subKey, true);
                        if (key is null)
                        {
                            return (false, $"não foi possível abrir ou criar {keyPath}");
                        }
                        var before = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        var beforeKind = before is null ? (RegistryValueKind?)null : key.GetValueKind(name);
                        var target = ToValueKind(kind);
                        if (before is not null && beforeKind == target &&
                            RegistryRules.FormatData(kind, before) == RegistryRules.FormatData(kind, value))
                        {
                            return (true, $"{label} já estava com esse valor");
                        }
                        key.SetValue(name, value, target);
                        return (true, $"{label} = {Short(RegistryRules.FormatData(kind, value))} em {keyPath}");
                    }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return (false, "sem permissão nessa chave");
        }
    }

    private static RegistryValueKind ToValueKind(string kind) => kind switch
    {
        RegistryValueKinds.ExpandString => RegistryValueKind.ExpandString,
        RegistryValueKinds.MultiString => RegistryValueKind.MultiString,
        RegistryValueKinds.DWord => RegistryValueKind.DWord,
        RegistryValueKinds.QWord => RegistryValueKind.QWord,
        RegistryValueKinds.Binary => RegistryValueKind.Binary,
        _ => RegistryValueKind.String
    };

    private static string Short(string text) => text.Length > 120 ? text[..120] + "…" : text;
}
