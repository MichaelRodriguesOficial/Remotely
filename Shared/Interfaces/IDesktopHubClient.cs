using Remotely.Shared.Enums;
using Remotely.Shared.Models;

namespace Remotely.Shared.Interfaces;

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
}
