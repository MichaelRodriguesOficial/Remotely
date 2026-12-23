using Microsoft.Data.Sqlite;

namespace Monitaris.Server.Utilities;

/// <summary>
/// O projeto se chamava Remotely até a v1.73.1. Aqui fica o que o servidor ainda precisa reconhecer com o
/// nome antigo: variáveis do Docker, arquivo do banco e os endereços que os agentes já instalados usam
/// para se atualizar.
/// </summary>
public static class LegacyNames
{
    public const string EnvironmentPrefix = "Remotely_";

    private const string OldName = "Remotely";
    private const string NewName = "Monitaris";
    private const string ContentPath = "/Content";

    /// <summary>
    /// Banco SQLite: se o arquivo configurado (Monitaris.db) ainda não existe e na mesma pasta há o
    /// Remotely.db de antes, usa o antigo. Sem isso, atualizar abriria um banco vazio, e o primeiro
    /// cadastro viraria administrador do servidor.
    /// </summary>
    public static void UseExistingSqliteDatabase(IConfiguration configuration)
    {
        const string key = "ConnectionStrings:SQLite";
        var resolved = ResolveSqliteConnection(configuration[key], File.Exists);
        if (resolved is not null)
        {
            configuration[key] = resolved;
        }
    }

    /// <summary>A conexão com o banco antigo, ou nulo quando a configurada já serve. Pública para os testes.</summary>
    public static string? ResolveSqliteConnection(string? connectionString, Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        var builder = new SqliteConnectionStringBuilder(connectionString);
        var path = builder.DataSource;
        if (Path.GetFileName(path) != $"{NewName}.db" || fileExists(path))
        {
            return null;
        }

        var oldPath = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, $"{OldName}.db");
        if (!fileExists(oldPath))
        {
            return null;
        }

        builder.DataSource = oldPath;
        return builder.ConnectionString;
    }

    /// <summary>/Content/Install-Remotely.ps1 → /Content/Install-Monitaris.ps1. Nulo se não é nome antigo.</summary>
    public static string? TranslateContentPath(string? path)
    {
        if (path is null ||
            !path.StartsWith(ContentPath + "/", StringComparison.OrdinalIgnoreCase) ||
            !path.Contains(OldName, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return path.Replace(OldName, NewName, StringComparison.OrdinalIgnoreCase);
    }

    public static IApplicationBuilder UseLegacyContentNames(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            if (TranslateContentPath(context.Request.Path.Value) is { } translated)
            {
                context.Request.Path = translated;
            }
            return next(context);
        });
}
