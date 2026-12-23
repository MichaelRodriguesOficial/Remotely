using System.Text;

namespace Monitaris.Shared.Utilities;

/// <summary>
/// Tags dos computadores: guardadas num texto só ("Financeiro, Notebook, Térreo"), mas tratadas
/// sempre como lista: sem repetição (sem diferenciar maiúsculas), sem espaços sobrando e com limite de tamanho.
/// </summary>
public static class DeviceTags
{
    /// <summary>Tamanho máximo do campo Tags do computador.</summary>
    public const int MaxTotalLength = 200;

    /// <summary>Tamanho máximo de uma tag.</summary>
    public const int MaxTagLength = 30;

    private static readonly char[] Separators = [',', ';', '\n', '\r'];

    public static List<string> Parse(string? tags)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(tags))
        {
            return result;
        }

        foreach (var raw in tags.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            var tag = Normalize(raw);
            if (tag.Length > 0 && !result.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(tag);
            }
        }
        return result;
    }

    /// <summary>Tira espaços repetidos e caracteres de controle e corta no tamanho máximo.</summary>
    public static string Normalize(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(tag.Length);
        var lastWasSpace = false;
        foreach (var c in tag.Trim())
        {
            // Espaço, tab e quebra de linha viram um espaço só (antes de descartar os demais caracteres de controle).
            if (char.IsWhiteSpace(c) || Array.IndexOf(Separators, c) >= 0)
            {
                if (!lastWasSpace)
                {
                    builder.Append(' ');
                }
                lastWasSpace = true;
                continue;
            }
            if (char.IsControl(c))
            {
                continue;
            }
            builder.Append(c);
            lastWasSpace = false;
        }

        var normalized = builder.ToString().Trim();
        return normalized.Length > MaxTagLength ? normalized[..MaxTagLength].TrimEnd() : normalized;
    }

    /// <summary>Junta as tags no formato guardado, parando antes de passar do tamanho do campo.</summary>
    public static string? Join(IEnumerable<string> tags)
    {
        var builder = new StringBuilder();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags.Select(Normalize))
        {
            if (tag.Length == 0 || !seen.Add(tag))
            {
                continue;
            }
            var piece = builder.Length == 0 ? tag : ", " + tag;
            if (builder.Length + piece.Length > MaxTotalLength)
            {
                break;
            }
            builder.Append(piece);
        }
        return builder.Length == 0 ? null : builder.ToString();
    }

    public static bool Has(string? tags, string tag) =>
        Parse(tags).Contains(Normalize(tag), StringComparer.OrdinalIgnoreCase);

    public static string? Add(string? tags, IEnumerable<string> toAdd) => Join(Parse(tags).Concat(toAdd));

    public static string? Remove(string? tags, IEnumerable<string> toRemove)
    {
        var remove = new HashSet<string>(toRemove.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        return Join(Parse(tags).Where(x => !remove.Contains(x)));
    }

    /// <summary>
    /// Cor fixa de cada tag (a mesma em todas as telas): índice de 0 a 7 calculado pelo nome.
    /// </summary>
    public static int ColorIndex(string tag)
    {
        var hash = 0;
        foreach (var c in Normalize(tag).ToLowerInvariant())
        {
            hash = unchecked(hash * 31 + c);
        }
        return Math.Abs(hash % 8);
    }
}
