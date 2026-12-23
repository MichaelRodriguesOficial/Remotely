using System.ComponentModel.DataAnnotations;

namespace Monitaris.Shared.Entities;

/// <summary>Último relatório de conformidade de cada computador.</summary>
public class DeviceComplianceRecord
{
    [Key]
    [StringLength(64)]
    public string DeviceID { get; set; } = string.Empty;

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    public DateTimeOffset CollectedAt { get; set; }

    public int Score { get; set; }

    /// <summary><see cref="Models.ComplianceStatuses"/>.</summary>
    [StringLength(10)]
    public string Overall { get; set; } = string.Empty;

    /// <summary>JSON do <see cref="Models.DeviceComplianceReport"/> (sem as senhas do BitLocker).</summary>
    public string Report { get; set; } = "{}";
}

/// <summary>Chave de recuperação do BitLocker guardada no servidor (criptografada).</summary>
public class BitLockerKey
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(64)]
    public string DeviceID { get; set; } = string.Empty;

    [StringLength(10)]
    public string Drive { get; set; } = string.Empty;

    [StringLength(64)]
    public string KeyId { get; set; } = string.Empty;

    /// <summary>Senha de recuperação protegida pelo Data Protection do servidor.</summary>
    public string ProtectedPassword { get; set; } = string.Empty;

    public DateTimeOffset CollectedAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
}
