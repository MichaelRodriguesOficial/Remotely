using Monitaris.Shared.Models;
using Monitaris.Shared.Protocol;

namespace Monitaris.Shared.Utilities;

/// <summary>
/// Monta a lista da aba Serviços no Linux a partir da saída do systemctl:
/// <c>list-units --type=service --all --plain --no-legend --full</c> (estado) e
/// <c>list-unit-files --type=service --plain --no-legend</c> (como inicia).
/// </summary>
public static class SystemdServiceParser
{
    public static List<DeviceServiceInfo> Parse(string unitsOutput, string unitFilesOutput)
    {
        var services = new Dictionary<string, DeviceServiceInfo>(StringComparer.Ordinal);

        foreach (var columns in Rows(unitsOutput, maxColumns: 5))
        {
            if (columns.Length < 4 || columns[1] == "not-found" || IsTemplate(columns[0]))
            {
                continue;
            }

            services[columns[0]] = new DeviceServiceInfo
            {
                Name = columns[0],
                DisplayName = columns.Length > 4 && columns[4].Length > 0 ? columns[4] : columns[0],
                State = MapState(columns[2]),
                StartupType = ServiceStartupTypes.Static,
                CanStop = true
            };
        }

        foreach (var columns in Rows(unitFilesOutput, maxColumns: 3))
        {
            if (columns.Length < 2 || IsTemplate(columns[0]))
            {
                continue;
            }

            if (!services.TryGetValue(columns[0], out var service))
            {
                service = new DeviceServiceInfo
                {
                    Name = columns[0],
                    DisplayName = columns[0],
                    State = ServiceStates.Stopped,
                    CanStop = true
                };
                services[columns[0]] = service;
            }
            service.StartupType = MapStartup(columns[1]);
        }

        foreach (var service in services.Values)
        {
            service.Protected = AgentServiceNames.IsAgent(service.Name);
        }

        return [.. services.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Valor de ACTIVE do systemctl para o estado comum.</summary>
    public static string MapState(string active) => active switch
    {
        "active" or "reloading" => ServiceStates.Running,
        "activating" => ServiceStates.Starting,
        "deactivating" => ServiceStates.Stopping,
        "failed" => ServiceStates.Failed,
        _ => ServiceStates.Stopped
    };

    /// <summary>
    /// Estado do arquivo da unidade: "enabled" inicia com o sistema, "disabled" só quando pedido
    /// (como o Manual do Windows) e "masked" não inicia de jeito nenhum.
    /// </summary>
    public static string MapStartup(string unitFileState) => unitFileState switch
    {
        "enabled" or "enabled-runtime" => ServiceStartupTypes.Automatic,
        "disabled" => ServiceStartupTypes.Manual,
        "masked" or "masked-runtime" => ServiceStartupTypes.Disabled,
        "static" or "indirect" or "generated" or "transient" or "alias" => ServiceStartupTypes.Static,
        _ => ServiceStartupTypes.Other
    };

    /// <summary>Nome de unidade seguro para passar ao systemctl.</summary>
    public static bool IsValidUnitName(string name) =>
        name.Length is > 0 and <= 256 &&
        name.EndsWith(".service", StringComparison.Ordinal) &&
        !name.StartsWith('-') &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '@' or '.' or '_' or ':' or '-' or '\\');

    private static bool IsTemplate(string unit) => unit.EndsWith("@.service", StringComparison.Ordinal);

    private static IEnumerable<string[]> Rows(string output, int maxColumns)
    {
        foreach (var rawLine in output.Split('\n'))
        {
            // Unidades com falha vêm com um marcador antes do nome.
            var line = rawLine.Trim().TrimStart('●', '*', '○').Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var columns = line.Split((char[]?)null, maxColumns, StringSplitOptions.RemoveEmptyEntries);
            if (columns.Length > 0 && columns[0].EndsWith(".service", StringComparison.Ordinal))
            {
                if (columns.Length == maxColumns)
                {
                    columns[^1] = columns[^1].Trim();
                }
                yield return columns;
            }
        }
    }
}
