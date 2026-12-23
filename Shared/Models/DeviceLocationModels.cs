using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace Monitaris.Shared.Models;

public static class LocationSources
{
    /// <summary>Serviço de localização do Windows (GPS, Wi-Fi ou rede celular).</summary>
    public const string Windows = "windows";

    /// <summary>Aproximada pelo IP público (cidade).</summary>
    public const string Ip = "ip";

    public static string Label(string? source) => source switch
    {
        Windows => "Localização do Windows",
        Ip => "Aproximada pelo IP",
        _ => source ?? string.Empty
    };
}

/// <summary>Leitura de posição feita pelo agente.</summary>
public class DeviceLocationReading
{
    public bool Ok { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? AccuracyMeters { get; set; }
    public string Source { get; set; } = LocationSources.Windows;

    /// <summary>O serviço de localização do Windows está desligado ou sem permissão.</summary>
    public bool ServiceOff { get; set; }

    public string? Error { get; set; }
}

/// <summary>Pedido de modo perdido.</summary>
public class LostModeRequest
{
    public bool Enabled { get; set; }
    public string? Message { get; set; }
    public string? Phone { get; set; }

    /// <summary>Encerra as sessões abertas: a mensagem aparece antes do login.</summary>
    public bool LogoffSessions { get; set; } = true;
}

public static class LocationRules
{
    public const int MaxMessageLength = 300;

    /// <summary>
    /// Lê a saída do script do GeoCoordinateWatcher:
    /// "OK lat lon precisão", "DENIED" ou "UNKNOWN status".
    /// </summary>
    public static DeviceLocationReading ParseWatcherOutput(string? output, int exitCode)
    {
        var line = (output ?? string.Empty).Split('\n').Select(x => x.Trim()).LastOrDefault(x => x.Length > 0) ?? string.Empty;
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (exitCode == 0 && parts.Length >= 3 && parts[0] == "OK" &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) &&
            double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) &&
            IsValidCoordinate(lat, lon))
        {
            double? accuracy = parts.Length >= 4 &&
                double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var acc) &&
                !double.IsNaN(acc) && acc > 0
                ? acc
                : null;
            return new DeviceLocationReading { Ok = true, Latitude = lat, Longitude = lon, AccuracyMeters = accuracy };
        }
        if (line.StartsWith("DENIED"))
        {
            return new DeviceLocationReading
            {
                ServiceOff = true,
                Error = "A localização do Windows está desligada neste computador (ou sem permissão para aplicativos)."
            };
        }
        if (line.StartsWith("UNKNOWN"))
        {
            return new DeviceLocationReading { Error = "O Windows não conseguiu a posição agora (sem GPS, Wi-Fi ou sinal)." };
        }
        return new DeviceLocationReading { Error = "Não foi possível ler a localização: " + (line.Length > 0 ? line : $"código {exitCode}") };
    }

    public static bool IsValidCoordinate(double latitude, double longitude) =>
        latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180 &&
        !(latitude == 0 && longitude == 0) && !double.IsNaN(latitude) && !double.IsNaN(longitude);

    /// <summary>IP que não dá para localizar pela internet (rede interna, loopback, link-local).</summary>
    public static bool IsPrivateIp(string? ip)
    {
        if (!IPAddress.TryParse(ip?.Trim(), out var address))
        {
            return true;
        }
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        if (IPAddress.IsLoopback(address))
        {
            return true;
        }
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 10 ||
                (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                (b[0] == 192 && b[1] == 168) ||
                (b[0] == 169 && b[1] == 254) ||
                (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
        }
        return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal;
    }

    public static string GoogleMapsUrl(double latitude, double longitude) =>
        string.Create(CultureInfo.InvariantCulture, $"https://www.google.com/maps/search/?api=1&query={latitude:0.######},{longitude:0.######}");

    public static string OpenStreetMapUrl(double latitude, double longitude) =>
        string.Create(CultureInfo.InvariantCulture, $"https://www.openstreetmap.org/?mlat={latitude:0.######}&mlon={longitude:0.######}#map=17/{latitude:0.######}/{longitude:0.######}");

    public static string Coordinates(double latitude, double longitude) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{Math.Abs(latitude):0.#####}°{(latitude < 0 ? "S" : "N")} {Math.Abs(longitude):0.#####}°{(longitude < 0 ? "O" : "L")}");

    /// <summary>Texto que aparece na tela de entrada do Windows no modo perdido.</summary>
    public static (string Caption, string Text) LostModeNotice(string? message, string? phone)
    {
        var text = string.IsNullOrWhiteSpace(message)
            ? "Este computador foi marcado como perdido. Se você o encontrou, entre em contato com a empresa."
            : message.Trim();
        if (!string.IsNullOrWhiteSpace(phone))
        {
            text += " Contato: " + phone.Trim();
        }
        text = new string(text.Where(c => !char.IsControl(c)).ToArray());
        return ("Computador perdido", text.Length > MaxMessageLength + 60 ? text[..(MaxMessageLength + 60)] : text);
    }

    /// <summary>Script do Windows PowerShell 5 que lê a posição pelo serviço de localização.</summary>
    public const string WatcherScript = """
        $ErrorActionPreference = 'Stop'
        try {
            Add-Type -AssemblyName System.Device
            $w = New-Object System.Device.Location.GeoCoordinateWatcher([System.Device.Location.GeoPositionAccuracy]::High)
            [void]$w.TryStart($true, [TimeSpan]::FromSeconds(5))
            $limite = (Get-Date).AddSeconds(25)
            while (($w.Status -ne 'Ready') -and ($w.Permission -ne 'Denied') -and ((Get-Date) -lt $limite)) { Start-Sleep -Milliseconds 300 }
            if ($w.Permission -eq 'Denied') { Write-Output 'DENIED'; exit 2 }
            $c = $w.Position.Location
            if ($c.IsUnknown) { Write-Output ('UNKNOWN ' + $w.Status); exit 3 }
            $ci = [Globalization.CultureInfo]::InvariantCulture
            Write-Output ('OK ' + $c.Latitude.ToString($ci) + ' ' + $c.Longitude.ToString($ci) + ' ' + $c.HorizontalAccuracy.ToString($ci))
            $w.Stop()
            exit 0
        } catch {
            Write-Output ('ERRO ' + $_.Exception.Message)
            exit 1
        }
        """;
}
