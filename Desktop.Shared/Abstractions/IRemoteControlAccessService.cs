using Monitaris.Shared.Enums;

namespace Monitaris.Desktop.Shared.Abstractions;

public interface IRemoteControlAccessService
{
    bool IsPromptOpen { get; }

    /// <param name="autoAcceptSeconds">Se maior que zero, aceita sozinho quando o usuário não responde nesse tempo.</param>
    /// <param name="cancellationToken">Cancelado quando o técnico desiste: a janela fecha sozinha.</param>
    Task<PromptForAccessResult> PromptForAccess(
        string requesterName,
        string organizationName,
        int autoAcceptSeconds = 0,
        CancellationToken cancellationToken = default);
}
