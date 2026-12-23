using Monitaris.Shared.Enums;

namespace Monitaris.Server.Components;

/// <summary>
/// Rótulos em português para enums exibidos na interface.
/// O valor do enum (usado no binding) não muda; só o texto exibido.
/// </summary>
public static class EnumLabels
{
    public static string Get(object? value)
    {
        return value switch
        {
            Theme.Dark => "Escuro",
            Theme.Light => "Claro",
            Theme.System => "Padrão do sistema",
            RepeatInterval.Hourly => "A cada hora",
            RepeatInterval.Daily => "Diariamente",
            RepeatInterval.Weekly => "Semanalmente",
            RepeatInterval.Monthly => "Mensalmente",
            ScriptingShell.PSCore => "PowerShell 7",
            ScriptingShell.WinPS => "Windows PowerShell",
            ScriptingShell.Bash => "Bash",
            ScriptingShell.CMD => "CMD",
            _ => $"{value}"
        };
    }

}
