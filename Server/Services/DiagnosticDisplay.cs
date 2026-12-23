using Monitaris.Shared.Models.Diagnostics;

namespace Monitaris.Server.Services;

/// <summary>Textos e ícones de status do diagnóstico, iguais na tela, na aba do dispositivo e nos relatórios.</summary>
public static class DiagnosticDisplay
{
    public static string StatusText(DiagnosticStatus status) => status switch
    {
        DiagnosticStatus.Pending => "Na fila",
        DiagnosticStatus.Running => "Executando",
        DiagnosticStatus.Ok => "Ok",
        DiagnosticStatus.Warning => "Atenção",
        DiagnosticStatus.Error => "Problema",
        DiagnosticStatus.Skipped => "Não se aplica",
        DiagnosticStatus.Canceled => "Cancelado",
        _ => "Informação"
    };

    public static string StatusIcon(DiagnosticStatus status, bool colored = true) => status switch
    {
        DiagnosticStatus.Pending => "fa-regular fa-clock" + (colored ? " text-muted" : ""),
        DiagnosticStatus.Running => "fa-solid fa-circle-notch fa-spin" + (colored ? " text-info" : ""),
        DiagnosticStatus.Ok => "fa-solid fa-circle-check" + (colored ? " text-success" : ""),
        DiagnosticStatus.Warning => "fa-solid fa-triangle-exclamation" + (colored ? " text-warning" : ""),
        DiagnosticStatus.Error => "fa-solid fa-circle-xmark" + (colored ? " text-danger" : ""),
        DiagnosticStatus.Skipped => "fa-solid fa-circle-minus" + (colored ? " text-muted" : ""),
        DiagnosticStatus.Canceled => "fa-solid fa-ban" + (colored ? " text-muted" : ""),
        _ => "fa-solid fa-circle-info" + (colored ? " text-muted" : "")
    };

    /// <summary>Ícone de um teste ou de um reparo (os reparos aparecem como "testes" nos resultados).</summary>
    public static string TestIcon(string id) =>
        DiagnosticTests.Get(id)?.Icon ?? DiagnosticRepairs.FromTestId(id)?.Icon ?? "fa-solid fa-vial";
}
