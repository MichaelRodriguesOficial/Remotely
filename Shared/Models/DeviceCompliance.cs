using System;
using System.Collections.Generic;
using System.Linq;

namespace Monitaris.Shared.Models;

public static class ComplianceStatuses
{
    public const string Ok = "ok";
    public const string Warning = "warn";
    public const string Fail = "fail";
    public const string Unknown = "unknown";

    public static string Label(string? status) => status switch
    {
        Ok => "Em dia",
        Warning => "Atenção",
        Fail => "Fora do padrão",
        _ => "Sem dados"
    };
}

/// <summary>Itens conferidos no relatório de conformidade.</summary>
public static class ComplianceKeys
{
    public const string BitLocker = "bitlocker";
    public const string Antivirus = "antivirus";
    public const string Firewall = "firewall";
    public const string Updates = "updates";
    public const string SecureBoot = "secureboot";
    public const string Tpm = "tpm";
    public const string Uac = "uac";
    public const string PendingReboot = "reboot";
    public const string DiskEncryption = "encryption";

    public static string Icon(string key) => key switch
    {
        BitLocker or DiskEncryption => "fa-solid fa-lock",
        Antivirus => "fa-solid fa-shield-virus",
        Firewall => "fa-solid fa-fire-flame-curved",
        Updates => "fa-solid fa-rotate",
        SecureBoot => "fa-solid fa-microchip",
        Tpm => "fa-solid fa-key",
        Uac => "fa-solid fa-user-shield",
        PendingReboot => "fa-solid fa-power-off",
        _ => "fa-solid fa-circle-check"
    };
}

public class ComplianceCheck
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Status { get; set; } = ComplianceStatuses.Unknown;
    public string Detail { get; set; } = string.Empty;
}

/// <summary>Volume do BitLocker. As senhas de recuperação só vêm quando o servidor pede para guardá-las.</summary>
public class BitLockerVolume
{
    public string Drive { get; set; } = string.Empty;
    public bool ProtectionOn { get; set; }

    /// <summary>"Criptografado", "Descriptografado", "Criptografando"...</summary>
    public string Conversion { get; set; } = string.Empty;
    public int EncryptionPercent { get; set; }
    public bool IsSystem { get; set; }

    public List<BitLockerRecoveryKey> RecoveryKeys { get; set; } = [];
}

public class BitLockerRecoveryKey
{
    /// <summary>ID do protetor ("{XXXXXXXX-...}"), o que o Windows mostra na tela de recuperação.</summary>
    public string KeyId { get; set; } = string.Empty;

    /// <summary>Senha de recuperação de 48 dígitos.</summary>
    public string? Password { get; set; }
}

public class DeviceComplianceReport
{
    public DateTimeOffset CollectedAt { get; set; }
    public List<ComplianceCheck> Checks { get; set; } = [];
    public List<BitLockerVolume> Volumes { get; set; } = [];
    public string? Error { get; set; }

    /// <summary>Nota de 0 a 100: itens em dia sobre os itens com dados (atenção vale meio).</summary>
    public int Score => ComplianceRules.Score(Checks);

    public string Overall => ComplianceRules.Overall(Checks);
}

public static class ComplianceRules
{
    public static int Score(IEnumerable<ComplianceCheck> checks)
    {
        var known = checks.Where(x => x.Status != ComplianceStatuses.Unknown).ToList();
        if (known.Count == 0)
        {
            return 0;
        }
        var points = known.Sum(x => x.Status switch
        {
            ComplianceStatuses.Ok => 1.0,
            ComplianceStatuses.Warning => 0.5,
            _ => 0.0
        });
        return (int)Math.Round(100 * points / known.Count, MidpointRounding.AwayFromZero);
    }

    public static string Overall(IEnumerable<ComplianceCheck> checks)
    {
        var list = checks.ToList();
        if (list.Any(x => x.Status == ComplianceStatuses.Fail))
        {
            return ComplianceStatuses.Fail;
        }
        if (list.Any(x => x.Status == ComplianceStatuses.Warning))
        {
            return ComplianceStatuses.Warning;
        }
        return list.Any(x => x.Status == ComplianceStatuses.Ok) ? ComplianceStatuses.Ok : ComplianceStatuses.Unknown;
    }

    /// <summary>Atualizações: em dia até 35 dias da última instalada, atenção até 60, fora do padrão depois.</summary>
    public static ComplianceCheck Updates(DateTimeOffset? lastInstalled, DateTimeOffset now, int? pending = null)
    {
        var check = new ComplianceCheck { Key = ComplianceKeys.Updates, Label = "Atualizações do sistema" };
        if (lastInstalled is null)
        {
            check.Detail = "Não foi possível saber a data da última atualização.";
            return check;
        }
        var days = (int)(now - lastInstalled.Value).TotalDays;
        check.Status = days <= 35 ? ComplianceStatuses.Ok : days <= 60 ? ComplianceStatuses.Warning : ComplianceStatuses.Fail;
        check.Detail = $"Última instalada há {days} dia(s) ({lastInstalled.Value.ToLocalTime():dd/MM/yyyy})" +
            (pending is > 0 ? $", {pending} pendente(s)." : ".");
        return check;
    }

    /// <summary>
    /// productState do Security Center: byte do meio 0x10 = ligado; byte de baixo 0x10 = definições desatualizadas.
    /// </summary>
    public static (bool Enabled, bool UpToDate) ParseProductState(uint productState)
    {
        var scanner = (productState >> 8) & 0xFF;
        var definitions = productState & 0xFF;
        return ((scanner & 0x10) != 0, (definitions & 0x10) == 0);
    }

    /// <summary>Deixa só os dígitos e hífens da senha de recuperação (formato 000000-000000-...).</summary>
    public static bool IsRecoveryPassword(string? text) =>
        !string.IsNullOrEmpty(text) &&
        System.Text.RegularExpressions.Regex.IsMatch(text, @"^\d{6}(-\d{6}){7}$");
}
