using System;
using System.Collections.Generic;
using System.Linq;

namespace Monitaris.Shared.Models;

/// <summary>
/// O que cada chave de API pode fazer. Chave sem permissões gravadas (as criadas antes da v1.43) pode tudo,
/// para integrações antigas continuarem funcionando.
/// </summary>
public static class ApiScopes
{
    public const string DevicesRead = "devices.read";
    public const string DevicesWrite = "devices.write";
    public const string ScriptsRun = "scripts.run";
    public const string RemoteControl = "remote.control";
    public const string OrganizationManage = "organization.manage";
    public const string ReportsRead = "reports.read";
    public const string AlertsManage = "alerts.manage";

    public static readonly (string Key, string Label, string Description)[] All =
    [
        (DevicesRead, "Ler computadores", "Lista, inventário, diagnóstico, conformidade e incidentes do monitoramento."),
        (DevicesWrite, "Alterar computadores", "Nome de exibição, etiquetas, grupo, notas; reconhecer incidentes."),
        (ScriptsRun, "Executar e distribuir", "Rodar comandos e mandar pacotes e scripts do Deploy."),
        (RemoteControl, "Acesso remoto", "Gerar link de acesso remoto para um computador."),
        (OrganizationManage, "Gerenciar a organização", "Usuários, convites e grupos."),
        (ReportsRead, "Relatórios e atividade", "Relatórios, histórico de scripts e a atividade da organização."),
        (AlertsManage, "Alertas", "Criar e apagar alertas no painel.")
    ];

    /// <summary>Converte a lista gravada ("a,b"). Null = chave antiga, pode tudo.</summary>
    public static HashSet<string>? Parse(string? scopes) =>
        scopes is null
            ? null
            : scopes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(x => All.Any(s => s.Key == x))
                .ToHashSet(StringComparer.Ordinal);

    public static string Format(IEnumerable<string> scopes) =>
        string.Join(',', scopes.Where(x => All.Any(s => s.Key == x)).Distinct().OrderBy(x => x, StringComparer.Ordinal));

    /// <summary>A chave pode chamar um endpoint que pede <paramref name="required"/> (basta uma delas).</summary>
    public static bool Allows(string? grantedScopes, IReadOnlyCollection<string> required)
    {
        if (required.Count == 0)
        {
            return true;
        }
        var granted = Parse(grantedScopes);
        return granted is null || required.Any(granted.Contains);
    }

    public static string Label(string scope) => All.FirstOrDefault(x => x.Key == scope).Label ?? scope;
}
