using System.ComponentModel.DataAnnotations;

namespace Monitaris.Shared.Entities;

/// <summary>Posição de um computador num momento (histórico da aba Localização).</summary>
public class DeviceLocation
{
    [Key]
    [StringLength(64)]
    public string ID { get; set; } = Guid.NewGuid().ToString();

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(64)]
    public string DeviceID { get; set; } = string.Empty;

    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? AccuracyMeters { get; set; }

    /// <summary><see cref="Models.LocationSources"/>.</summary>
    [StringLength(20)]
    public string Source { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Address { get; set; }

    [StringLength(64)]
    public string? Ip { get; set; }

    public DateTimeOffset CapturedAt { get; set; }

    [StringLength(256)]
    public string? RequestedBy { get; set; }
}

/// <summary>Computador em modo perdido.</summary>
public class DeviceLostMode
{
    [Key]
    [StringLength(64)]
    public string DeviceID { get; set; } = string.Empty;

    [StringLength(64)]
    public string OrganizationID { get; set; } = string.Empty;

    [StringLength(400)]
    public string? Message { get; set; }

    [StringLength(60)]
    public string? Phone { get; set; }

    public DateTimeOffset EnabledAt { get; set; }

    [StringLength(256)]
    public string? EnabledBy { get; set; }
}
