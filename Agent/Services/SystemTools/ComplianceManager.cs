using Microsoft.Win32;
using Monitaris.Shared.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.Versioning;

namespace Monitaris.Agent.Services.SystemTools;

/// <summary>Relatório de conformidade: criptografia, antivírus, firewall, atualizações e afins.</summary>
public static class ComplianceManager
{
    public static DeviceComplianceReport Collect(bool includeRecoveryKeys)
    {
        var report = new DeviceComplianceReport { CollectedAt = DateTimeOffset.Now };
        try
        {
            if (OperatingSystem.IsWindows())
            {
                CollectWindows(report, includeRecoveryKeys);
            }
            else if (OperatingSystem.IsLinux())
            {
                CollectLinux(report);
            }
            else
            {
                report.Error = "Conformidade disponível em Windows e Linux.";
            }
        }
        catch (Exception ex)
        {
            report.Error = "Erro ao montar o relatório: " + ex.Message;
        }
        return report;
    }

    // ---------- Windows ----------

    [SupportedOSPlatform("windows")]
    private static void CollectWindows(DeviceComplianceReport report, bool includeRecoveryKeys)
    {
        report.Volumes = Safe(() => BitLockerVolumes(includeRecoveryKeys)) ?? [];
        var system = report.Volumes.FirstOrDefault(x => x.IsSystem);
        report.Checks.Add(system is null
            ? new ComplianceCheck { Key = ComplianceKeys.BitLocker, Label = "BitLocker no disco do sistema", Detail = "BitLocker indisponível nesta edição do Windows ou sem acesso." }
            : new ComplianceCheck
            {
                Key = ComplianceKeys.BitLocker,
                Label = "BitLocker no disco do sistema",
                Status = system.ProtectionOn ? ComplianceStatuses.Ok : system.EncryptionPercent > 0 ? ComplianceStatuses.Warning : ComplianceStatuses.Fail,
                Detail = system.ProtectionOn
                    ? $"{system.Drive} protegido ({system.Conversion})."
                    : $"{system.Drive} sem proteção ({system.Conversion}, {system.EncryptionPercent}%)."
            });

        report.Checks.Add(Safe(Antivirus) ?? new ComplianceCheck { Key = ComplianceKeys.Antivirus, Label = "Antivírus", Detail = "Sem dados do Central de Segurança." });
        report.Checks.Add(Safe(Firewall) ?? new ComplianceCheck { Key = ComplianceKeys.Firewall, Label = "Firewall", Detail = "Sem dados do firewall." });
        report.Checks.Add(Safe(() => ComplianceRules.Updates(LastHotfix(), DateTimeOffset.Now))
            ?? new ComplianceCheck { Key = ComplianceKeys.Updates, Label = "Atualizações do sistema" });
        report.Checks.Add(Safe(SecureBoot) ?? new ComplianceCheck { Key = ComplianceKeys.SecureBoot, Label = "Inicialização segura (Secure Boot)" });
        report.Checks.Add(Safe(Tpm) ?? new ComplianceCheck { Key = ComplianceKeys.Tpm, Label = "TPM" });
        report.Checks.Add(Safe(Uac) ?? new ComplianceCheck { Key = ComplianceKeys.Uac, Label = "Controle de Conta de Usuário (UAC)" });
        report.Checks.Add(Safe(PendingReboot) ?? new ComplianceCheck { Key = ComplianceKeys.PendingReboot, Label = "Reinício pendente" });
    }

    [SupportedOSPlatform("windows")]
    private static List<BitLockerVolume> BitLockerVolumes(bool includeRecoveryKeys)
    {
        var volumes = new List<BitLockerVolume>();
        var systemDrive = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\');
        var scope = new ManagementScope(@"\\.\root\CIMV2\Security\MicrosoftVolumeEncryption");
        using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM Win32_EncryptableVolume"));
        foreach (ManagementObject volume in searcher.Get())
        {
            using (volume)
            {
                var drive = volume["DriveLetter"]?.ToString();
                if (string.IsNullOrEmpty(drive))
                {
                    continue;
                }
                var item = new BitLockerVolume
                {
                    Drive = drive,
                    IsSystem = string.Equals(drive, systemDrive, StringComparison.OrdinalIgnoreCase),
                    ProtectionOn = Convert.ToUInt32(volume["ProtectionStatus"] ?? 0u) == 1
                };

                using (var conversion = volume.InvokeMethod("GetConversionStatus", null, null))
                {
                    var status = Convert.ToUInt32(conversion?["ConversionStatus"] ?? 0u);
                    item.EncryptionPercent = Convert.ToInt32(conversion?["EncryptionPercentage"] ?? 0);
                    item.Conversion = status switch
                    {
                        0 => "descriptografado",
                        1 => "criptografado",
                        2 => "criptografando",
                        3 => "descriptografando",
                        4 => "criptografia pausada",
                        5 => "descriptografia pausada",
                        _ => $"estado {status}"
                    };
                }

                // Protetores do tipo 3 = senha numérica (a "chave de recuperação" de 48 dígitos).
                var input = volume.GetMethodParameters("GetKeyProtectors");
                input["KeyProtectorType"] = 3u;
                using var protectors = volume.InvokeMethod("GetKeyProtectors", input, null);
                if (protectors?["VolumeKeyProtectorID"] is string[] ids)
                {
                    foreach (var id in ids)
                    {
                        var key = new BitLockerRecoveryKey { KeyId = id };
                        if (includeRecoveryKeys)
                        {
                            var passwordInput = volume.GetMethodParameters("GetKeyProtectorNumericalPassword");
                            passwordInput["VolumeKeyProtectorID"] = id;
                            using var password = volume.InvokeMethod("GetKeyProtectorNumericalPassword", passwordInput, null);
                            var text = password?["NumericalPassword"]?.ToString();
                            if (ComplianceRules.IsRecoveryPassword(text))
                            {
                                key.Password = text;
                            }
                        }
                        item.RecoveryKeys.Add(key);
                    }
                }
                volumes.Add(item);
            }
        }
        return volumes.OrderByDescending(x => x.IsSystem).ThenBy(x => x.Drive).ToList();
    }

    [SupportedOSPlatform("windows")]
    private static ComplianceCheck Antivirus()
    {
        var check = new ComplianceCheck { Key = ComplianceKeys.Antivirus, Label = "Antivírus" };
        var products = new List<(string Name, bool Enabled, bool UpToDate)>();
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct");
            foreach (ManagementObject item in searcher.Get())
            {
                using (item)
                {
                    var (enabled, upToDate) = ComplianceRules.ParseProductState(Convert.ToUInt32(item["productState"] ?? 0u));
                    products.Add((item["displayName"]?.ToString() ?? "Antivírus", enabled, upToDate));
                }
            }
        }
        catch
        {
            // Windows Server não tem o SecurityCenter2: tenta o Defender abaixo.
        }

        if (products.Count == 0)
        {
            using var searcher = new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender",
                "SELECT AntivirusEnabled, RealTimeProtectionEnabled, AntivirusSignatureAge FROM MSFT_MpComputerStatus");
            foreach (ManagementObject item in searcher.Get())
            {
                using (item)
                {
                    var enabled = item["AntivirusEnabled"] is true && item["RealTimeProtectionEnabled"] is true;
                    var age = Convert.ToInt32(item["AntivirusSignatureAge"] ?? 999);
                    products.Add(("Microsoft Defender", enabled, age <= 3));
                }
            }
        }

        var active = products.Where(x => x.Enabled).ToList();
        if (products.Count == 0)
        {
            check.Status = ComplianceStatuses.Fail;
            check.Detail = "Nenhum antivírus encontrado.";
        }
        else if (active.Count == 0)
        {
            check.Status = ComplianceStatuses.Fail;
            check.Detail = "Antivírus desligado: " + string.Join(", ", products.Select(x => x.Name).Distinct());
        }
        else if (active.Any(x => !x.UpToDate))
        {
            check.Status = ComplianceStatuses.Warning;
            check.Detail = "Definições desatualizadas: " + string.Join(", ", active.Select(x => x.Name).Distinct());
        }
        else
        {
            check.Status = ComplianceStatuses.Ok;
            check.Detail = "Ligado e atualizado: " + string.Join(", ", active.Select(x => x.Name).Distinct());
        }
        return check;
    }

    [SupportedOSPlatform("windows")]
    private static ComplianceCheck Firewall()
    {
        var check = new ComplianceCheck { Key = ComplianceKeys.Firewall, Label = "Firewall do Windows" };
        var profiles = new List<(string Name, bool Enabled)>();
        using var searcher = new ManagementObjectSearcher(@"root\StandardCimv2", "SELECT Name, Enabled FROM MSFT_NetFirewallProfile");
        foreach (ManagementObject item in searcher.Get())
        {
            using (item)
            {
                // Enabled: 1 = ligado, 0 = desligado, 2 = não configurado (segue o padrão, que é ligado).
                var value = Convert.ToInt32(item["Enabled"] ?? 1);
                profiles.Add((ProfileName(item["Name"]?.ToString()), value != 0));
            }
        }
        if (profiles.Count == 0)
        {
            check.Detail = "Sem dados do firewall.";
            return check;
        }
        var off = profiles.Where(x => !x.Enabled).Select(x => x.Name).ToList();
        check.Status = off.Count == 0 ? ComplianceStatuses.Ok : off.Count == profiles.Count ? ComplianceStatuses.Fail : ComplianceStatuses.Warning;
        check.Detail = off.Count == 0 ? "Ligado em todos os perfis." : "Desligado em: " + string.Join(", ", off) + ".";
        return check;
    }

    private static string ProfileName(string? name) => name switch
    {
        "Domain" => "Domínio",
        "Private" => "Particular",
        "Public" => "Público",
        _ => name ?? "?"
    };

    [SupportedOSPlatform("windows")]
    private static DateTimeOffset? LastHotfix()
    {
        DateTime? last = null;
        using var searcher = new ManagementObjectSearcher("SELECT InstalledOn FROM Win32_QuickFixEngineering");
        foreach (ManagementObject item in searcher.Get())
        {
            using (item)
            {
                var text = item["InstalledOn"]?.ToString();
                if (DateTime.TryParse(text, CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.AssumeLocal, out var date) ||
                    DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out date))
                {
                    if (date <= DateTime.Now.AddDays(1) && (last is null || date > last))
                    {
                        last = date;
                    }
                }
            }
        }
        return last is null ? null : new DateTimeOffset(last.Value);
    }

    [SupportedOSPlatform("windows")]
    private static ComplianceCheck SecureBoot()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
        var value = key?.GetValue("UEFISecureBootEnabled");
        return new ComplianceCheck
        {
            Key = ComplianceKeys.SecureBoot,
            Label = "Inicialização segura (Secure Boot)",
            Status = value is null ? ComplianceStatuses.Warning : Convert.ToInt32(value) == 1 ? ComplianceStatuses.Ok : ComplianceStatuses.Warning,
            Detail = value is null ? "Computador sem UEFI (BIOS antiga) ou sem informação." : Convert.ToInt32(value) == 1 ? "Ligada." : "Desligada no firmware."
        };
    }

    [SupportedOSPlatform("windows")]
    private static ComplianceCheck Tpm()
    {
        var check = new ComplianceCheck { Key = ComplianceKeys.Tpm, Label = "TPM" };
        using var searcher = new ManagementObjectSearcher(@"root\CIMV2\Security\MicrosoftTpm", "SELECT IsEnabled_InitialValue, IsActivated_InitialValue, SpecVersion FROM Win32_Tpm");
        foreach (ManagementObject item in searcher.Get())
        {
            using (item)
            {
                var enabled = item["IsEnabled_InitialValue"] is true && item["IsActivated_InitialValue"] is true;
                var version = item["SpecVersion"]?.ToString()?.Split(',').FirstOrDefault()?.Trim();
                check.Status = enabled ? ComplianceStatuses.Ok : ComplianceStatuses.Warning;
                check.Detail = enabled ? $"TPM {version} ativo." : "TPM presente, mas desligado no firmware.";
                return check;
            }
        }
        check.Status = ComplianceStatuses.Warning;
        check.Detail = "Sem TPM (o BitLocker vai pedir senha ou pendrive na inicialização).";
        return check;
    }

    [SupportedOSPlatform("windows")]
    private static ComplianceCheck Uac()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System");
        var on = Convert.ToInt32(key?.GetValue("EnableLUA") ?? 1) == 1;
        return new ComplianceCheck
        {
            Key = ComplianceKeys.Uac,
            Label = "Controle de Conta de Usuário (UAC)",
            Status = on ? ComplianceStatuses.Ok : ComplianceStatuses.Fail,
            Detail = on ? "Ligado." : "Desligado: programas rodam como administrador sem perguntar."
        };
    }

    [SupportedOSPlatform("windows")]
    private static ComplianceCheck PendingReboot()
    {
        var reasons = new List<string>();
        using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
        {
            if (key is not null) reasons.Add("Windows Update");
        }
        using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
        {
            if (key is not null) reasons.Add("componentes do Windows");
        }
        return new ComplianceCheck
        {
            Key = ComplianceKeys.PendingReboot,
            Label = "Reinício pendente",
            Status = reasons.Count == 0 ? ComplianceStatuses.Ok : ComplianceStatuses.Warning,
            Detail = reasons.Count == 0 ? "Nada esperando reinício." : "Precisa reiniciar para concluir: " + string.Join(", ", reasons) + "."
        };
    }

    // ---------- Linux ----------

    private static void CollectLinux(DeviceComplianceReport report)
    {
        // Firewall: ufw ou firewalld.
        var ufw = Run("ufw", "status");
        var firewalld = ufw.ExitCode == 0 ? (ExitCode: -1, Output: "") : Run("firewall-cmd", "--state");
        report.Checks.Add(new ComplianceCheck
        {
            Key = ComplianceKeys.Firewall,
            Label = "Firewall",
            Status = ufw.ExitCode == 0
                ? (ufw.Output.Contains("Status: active") ? ComplianceStatuses.Ok : ComplianceStatuses.Fail)
                : firewalld.ExitCode == 0 && firewalld.Output.Contains("running") ? ComplianceStatuses.Ok
                : ComplianceStatuses.Unknown,
            Detail = ufw.ExitCode == 0 ? (ufw.Output.Contains("Status: active") ? "ufw ligado." : "ufw desligado.")
                : firewalld.ExitCode == 0 ? "firewalld " + firewalld.Output.Trim() + "."
                : "Sem ufw nem firewalld."
        });

        // Criptografia: algum volume do tipo "crypt" (LUKS).
        var lsblk = Run("lsblk", "-o", "TYPE", "-n");
        report.Checks.Add(new ComplianceCheck
        {
            Key = ComplianceKeys.DiskEncryption,
            Label = "Disco criptografado (LUKS)",
            Status = lsblk.ExitCode != 0 ? ComplianceStatuses.Unknown : lsblk.Output.Contains("crypt") ? ComplianceStatuses.Ok : ComplianceStatuses.Fail,
            Detail = lsblk.ExitCode != 0 ? "Sem lsblk." : lsblk.Output.Contains("crypt") ? "Há volume criptografado." : "Nenhum volume criptografado."
        });

        // Atualizações: data do último apt/dnf e pendentes (apt).
        DateTimeOffset? last = null;
        foreach (var log in new[] { "/var/log/apt/history.log", "/var/log/dnf.rpm.log" })
        {
            if (File.Exists(log))
            {
                var when = File.GetLastWriteTime(log);
                if (last is null || when > last) last = new DateTimeOffset(when);
            }
        }
        int? pending = null;
        var apt = Run("apt", "list", "--upgradable");
        if (apt.ExitCode == 0)
        {
            pending = apt.Output.Split('\n').Count(x => x.Contains("[upgradable"));
        }
        report.Checks.Add(ComplianceRules.Updates(last, DateTimeOffset.Now, pending));

        report.Checks.Add(new ComplianceCheck
        {
            Key = ComplianceKeys.PendingReboot,
            Label = "Reinício pendente",
            Status = File.Exists("/var/run/reboot-required") ? ComplianceStatuses.Warning : ComplianceStatuses.Ok,
            Detail = File.Exists("/var/run/reboot-required") ? "Precisa reiniciar para concluir atualizações." : "Nada esperando reinício."
        });
    }

    private static T? Safe<T>(Func<T> read) where T : class
    {
        try
        {
            return read();
        }
        catch
        {
            return null;
        }
    }

    private static (int ExitCode, string Output) Run(string file, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in args)
            {
                info.ArgumentList.Add(arg);
            }
            using var process = Process.Start(info);
            if (process is null)
            {
                return (-1, string.Empty);
            }
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(30_000))
            {
                try { process.Kill(true); } catch { }
                return (-1, string.Empty);
            }
            return (process.ExitCode, output.Result);
        }
        catch
        {
            return (-1, string.Empty);
        }
    }
}
