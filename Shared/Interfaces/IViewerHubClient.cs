namespace Remotely.Shared.Interfaces;

public interface IViewerHubClient
{
    Task ConnectionFailed();

    Task ConnectionRequestDenied();

    Task<string> PingViewer(CancellationToken cancellationToken);

    Task ReconnectFailed();

    Task Reconnecting();

    Task RelaunchedScreenCasterReady(Guid newSessionId, string newAccessKey);

    Task ScreenCasterDisconnected();

    Task SendDtoToViewer(byte[] dtoWrapper);

    /// <summary>O app do computador está pedindo o aceite do usuário (0 = sem aceite automático).</summary>
    Task ConsentRequested(int autoAcceptSeconds);

    Task ShowMessage(string message);

    Task ViewerRemoved();

    /// <summary>Conexão direta (beta): resposta e candidatos do computador (kind: "answer" ou "candidate").</summary>
    Task ReceiveRtcSignal(string kind, string payload);
}
