namespace Monitaris.Server.API;

/// <summary>Nome e ordem das seções da documentação da API (Swagger).</summary>
public static class ApiDocTags
{
    private static readonly (string Controller, string Tag)[] Tags =
    [
        ("Devices", "Computadores"),
        ("Inventory", "Inventário"),
        ("Compliance", "Conformidade"),
        ("Monitoring", "Monitoramento"),
        ("Deploy", "Deploy"),
        ("Scripting", "Comandos"),
        ("ScriptResults", "Comandos"),
        ("RemoteControl", "Acesso remoto"),
        ("Reports", "Relatórios e atividade"),
        ("OrganizationManagement", "Organização"),
        ("Alerts", "Alertas"),
        ("ClientDownloads", "Instaladores"),
        ("Login", "Login"),
        ("ServerLogs", "Servidor")
    ];

    public static string For(string? controller) =>
        Tags.FirstOrDefault(x => x.Controller == controller).Tag ?? controller ?? "Outros";

    public static int Order(string? controller)
    {
        var index = Array.FindIndex(Tags, x => x.Controller == controller);
        return index < 0 ? 99 : index;
    }
}
