using System.Text;
using Monitaris.Shared.Entities;

namespace Monitaris.Server.Services;

/// <summary>
/// Busca de texto livre nos dispositivos, igual em todas as telas: mesmos campos,
/// sem diferenciar maiúsculas nem acentos.
/// </summary>
public static class DeviceSearch
{
    public static bool Matches(Device device, string term, IEnumerable<string?>? extraValues = null)
    {
        if (string.IsNullOrWhiteSpace(term))
        {
            return true;
        }

        var folded = Fold(term.Trim());

        return TextFields(device)
            .Concat(extraValues ?? [])
            .Any(value => Fold(value).Contains(folded));
    }

    /// <summary>Minúsculas e sem acentos ("Localização" → "localizacao").</summary>
    public static string Fold(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var c in value.ToLowerInvariant())
        {
            builder.Append(c switch
            {
                'á' or 'à' or 'â' or 'ã' or 'ä' => 'a',
                'é' or 'è' or 'ê' or 'ë' => 'e',
                'í' or 'ì' or 'î' or 'ï' => 'i',
                'ó' or 'ò' or 'ô' or 'õ' or 'ö' => 'o',
                'ú' or 'ù' or 'û' or 'ü' => 'u',
                'ç' => 'c',
                'ñ' => 'n',
                _ => c
            });
        }
        return builder.ToString();
    }

    private static IEnumerable<string?> TextFields(Device device) =>
    [
        device.DeviceName,
        device.Alias,
        device.CurrentUser,
        device.CurrentUserGivenName,
        device.CurrentUserSurname,
        device.Notes,
        device.Platform,
        device.Tags,
        device.AssetTag,
        device.SerialNumber,
        device.Model,
        device.Manufacturer,
        device.Location,
        device.DeviceType,
        device.OSDescription
    ];
}
