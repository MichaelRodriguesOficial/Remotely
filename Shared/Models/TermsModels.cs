using System;
using System.Collections.Generic;
using System.Linq;

namespace Remotely.Shared.Models;

/// <summary>Termo enviado ao agente para a tela de entrada do Windows.</summary>
public class TermsNotice
{
    public int Version { get; set; }
    public bool Enabled { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}

/// <summary>Entrada de um usuário no computador depois que o termo foi aplicado (passou pela tela do termo).</summary>
public class TermsLogon
{
    public string UserName { get; set; } = string.Empty;
    public int Version { get; set; }
    public DateTimeOffset SeenAt { get; set; }
}

/// <summary>Estado guardado pelo agente (ProgramData\Remotely\terms.json).</summary>
public class TermsAgentState
{
    public int Version { get; set; }
    public bool Enabled { get; set; }
    public DateTimeOffset AppliedAt { get; set; }

    /// <summary>Sessões ("id|usuário") já vistas: só sessões novas contam como aceite.</summary>
    public List<string> Known { get; set; } = [];

    /// <summary>Entradas ainda não confirmadas pelo servidor.</summary>
    public List<TermsLogon> Pending { get; set; } = [];
}

public static class TermsRules
{
    public const int MaxTitle = 120;
    public const int MaxText = 4000;

    public static string? Validate(bool enabled, string? title, string? text)
    {
        if (!enabled)
        {
            return null;
        }
        if (string.IsNullOrWhiteSpace(title))
        {
            return "Dê um título ao termo (aparece em negrito na tela de entrada).";
        }
        if (title.Length > MaxTitle)
        {
            return $"O título pode ter até {MaxTitle} caracteres.";
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            return "Escreva o texto do termo.";
        }
        if (text.Length > MaxText)
        {
            return $"O texto pode ter até {MaxText} caracteres ({text.Length} agora).";
        }
        return null;
    }

    /// <summary>Quebras de linha no formato do Windows e sem espaços sobrando.</summary>
    public static string NormalizeText(string? text) =>
        string.Join("\r\n", (text ?? string.Empty).Replace("\r\n", "\n").Split('\n').Select(x => x.TrimEnd())).Trim();

    /// <summary>
    /// Sessões novas desde a última conferência. Atualiza <paramref name="known"/> com as atuais
    /// (sessões que terminaram saem, para que uma nova entrada no mesmo número de sessão conte de novo).
    /// </summary>
    public static List<string> NewSessions(List<string> known, IEnumerable<string> current)
    {
        var now = current.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var added = now.Where(x => !known.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList();
        known.Clear();
        known.AddRange(now);
        return added;
    }

    public static string SessionKey(int sessionId, string? domain, string userName) =>
        $"{sessionId}|{UserLabel(domain, userName)}";

    public static string UserLabel(string? domain, string userName) =>
        string.IsNullOrWhiteSpace(domain) || domain.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)
            ? userName
            : $"{domain}\\{userName}";

    public static string UserFromKey(string key) => key[(key.IndexOf('|') + 1)..];
}
