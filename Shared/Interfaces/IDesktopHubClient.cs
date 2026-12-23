using Monitaris.Shared.Enums;
using Monitaris.Shared.Models;

namespace Monitaris.Shared.Interfaces;

public interface IDesktopHubClient
{
    Task Disconnect(string reason);

    Task GetScreenCast(
        string viewerId,
        string requesterName,
        bool notifyUser,
        Guid streamId);

    /// <summary>
    /// Pede o aceite ao usuário. O token (não vai pela rede) para de esperar quando o técnico fecha a janela.
    /// </summary>
    Task<PromptForAccessResult> PromptForAccess(RemoteControlAccessRequest accessRequest, CancellationToken cancellationToken);

    Task RequestScreenCast(
        string viewerId,
        string requesterName,
        bool notifyUser,
        Guid streamId);

    Task SendDtoToClient(byte[] dtoWrapper, string viewerConnectionId);

    Task ViewerDisconnected(string viewerId);

    /// <summary>
    /// Sessão assistida: o técnico pediu permissão de administrador e o agente já abriu a sessão como
    /// SYSTEM. Esta janela (do usuário) fecha, para não ficarem duas.
    /// </summary>
    Task CloseAfterElevation();
}
