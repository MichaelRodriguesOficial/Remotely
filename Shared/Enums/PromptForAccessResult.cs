namespace Monitaris.Shared.Enums;

public enum PromptForAccessResult
{
    None,
    Accepted,
    Denied,
    Error,
    TimedOut,

    /// <summary>O técnico fechou a conexão antes da resposta.</summary>
    Canceled,
}
