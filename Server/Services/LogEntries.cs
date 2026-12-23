using System.Globalization;
using System.Text.RegularExpressions;

namespace Monitaris.Server.Services;

/// <summary>Um evento do log do servidor, já separado em partes (linhas de exceção vão em <see cref="Details"/>).</summary>
public sealed class LogEntry
{
    public DateTimeOffset Timestamp { get; init; }
    public LogLevel Level { get; init; }
    public string Message { get; init; } = string.Empty;

    /// <summary>Classe que registrou, sem o namespace (ex.: "AgentHub").</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>Propriedades estruturadas ({ SourceContext: ..., RequestPath: ... }).</summary>
    public string Properties { get; init; } = string.Empty;

    /// <summary>Linhas seguintes (pilha da exceção).</summary>
    public List<string> Details { get; } = [];

    /// <summary>Texto original, para copiar e baixar.</summary>
    public string Raw => Details.Count == 0
        ? Line
        : Line + Environment.NewLine + string.Join(Environment.NewLine, Details);

    public string Line { get; init; } = string.Empty;
}

/// <summary>Lê o formato do Serilog usado pelo servidor: "2026-12-07 10:38:18.270 -03:00 [INF] mensagem { propriedades }".</summary>
public static partial class LogEntryParser
{
    public static readonly (LogLevel Level, string Tag, string Label)[] Levels =
    [
        (LogLevel.Critical, "FTL", "Crítico"),
        (LogLevel.Error, "ERR", "Erro"),
        (LogLevel.Warning, "WRN", "Aviso"),
        (LogLevel.Information, "INF", "Informação"),
        (LogLevel.Debug, "DBG", "Depuração"),
        (LogLevel.Trace, "VRB", "Detalhado")
    ];

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2}) \[(\w{3})\] (.*)$")]
    private static partial Regex LineRegex();

    [GeneratedRegex(@"SourceContext: ""([^""]+)""")]
    private static partial Regex SourceRegex();

    public static string Label(LogLevel level) => Levels.FirstOrDefault(x => x.Level == level).Label ?? level.ToString();

    /// <summary>Junta as linhas em eventos. Linhas antes do primeiro evento reconhecido são ignoradas.</summary>
    public static IEnumerable<LogEntry> Parse(IEnumerable<string> lines)
    {
        LogEntry? current = null;
        foreach (var line in lines)
        {
            if (TryParseLine(line, out var entry))
            {
                if (current is not null)
                {
                    yield return current;
                }
                current = entry;
            }
            else if (current is not null && line.Length > 0)
            {
                current.Details.Add(line);
            }
        }
        if (current is not null)
        {
            yield return current;
        }
    }

    /// <summary>Onde começa o bloco de propriedades: a chave que fecha no fim do texto (pode ter chaves dentro).</summary>
    private static int FindPropertiesStart(string text)
    {
        var depth = 0;
        var inQuotes = false;
        for (var i = text.Length - 1; i >= 0; i--)
        {
            var c = text[i];
            if (c == '"' && (i == 0 || text[i - 1] != '\\'))
            {
                inQuotes = !inQuotes;
            }
            else if (!inQuotes && c == '}')
            {
                depth++;
            }
            else if (!inQuotes && c == '{' && --depth == 0)
            {
                return i > 0 && text[i - 1] == ' ' ? i : -1;
            }
        }
        return -1;
    }

    public static bool TryParseLine(string line, out LogEntry entry)
    {
        entry = null!;
        var match = LineRegex().Match(line);
        if (!match.Success ||
            !DateTimeOffset.TryParseExact(match.Groups[1].Value, "yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
        {
            return false;
        }

        var level = Levels.FirstOrDefault(x => x.Tag == match.Groups[2].Value);
        var text = match.Groups[3].Value;
        var properties = string.Empty;

        // As propriedades vêm no fim, entre chaves, depois da mensagem.
        if (text.EndsWith('}') && FindPropertiesStart(text) is var start and > 0)
        {
            properties = text[start..];
            text = text[..start].TrimEnd();
        }

        var source = SourceRegex().Match(properties) is { Success: true } sourceMatch
            ? sourceMatch.Groups[1].Value.Split('.').Last()
            : string.Empty;

        entry = new LogEntry
        {
            Timestamp = timestamp,
            Level = level.Tag is null ? LogLevel.Information : level.Level,
            Message = text,
            Source = source,
            Properties = properties,
            Line = line
        };
        return true;
    }
}
