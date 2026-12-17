using Remotely.Server.Enums;
using Remotely.Server.Models;
using Remotely.Server.Services;
using Remotely.Shared.Enums;
using Remotely.Shared.Interfaces;
using Microsoft.AspNetCore.SignalR;
using System.Security.Cryptography;
using System.Text;

namespace Remotely.Server.Hubs;

public class DesktopHub : Hub<IDesktopHubClient>
{
    private readonly IAgentHubSessionCache _agentCache;
    private readonly ILogger<DesktopHub> _logger;
    private readonly IRemoteControlAuditService _audit;
    private readonly IRemoteControlSessionCache _sessionCache;
    private readonly IDesktopStreamCache _streamCache;
    private readonly IHubContext<ViewerHub, IViewerHubClient> _viewerHub;
    private readonly IHubContext<AgentHub, IAgentHubClient> _agentHub;

    public DesktopHub(
        IRemoteControlSessionCache sessionCache,
        IDesktopStreamCache streamCache,
        IAgentHubSessionCache agentCache,
        IHubContext<AgentHub, IAgentHubClient> agentHub,
        IHubContext<ViewerHub, IViewerHubClient> viewerHub,
        IRemoteControlAuditService audit,
        ILogger<DesktopHub> logger)
    {
        _audit = audit;
        _sessionCache = sessionCache;
        _agentCache = agentCache;
        _streamCache = streamCache;
        _viewerHub = viewerHub;
        _agentHub = agentHub;
        _logger = logger;
    }

    private RemoteControlSession SessionInfo
    {
        get
        {
            if (Context.Items.TryGetValue(nameof(SessionInfo), out var result) &&
                result is RemoteControlSession session)
            {
                return session;
            }

            var newSession = new RemoteControlSession();
            Context.Items[nameof(SessionInfo)] = newSession;
            return newSession;
        }
        set
        {
            Context.Items[nameof(SessionInfo)] = value;
        }
    }

    private HashSet<string> ViewerList => SessionInfo.ViewerList;

    /// <summary>
    /// O hub do app não exige login: o app só fala com os visualizadores da própria sessão. Sem isso,
    /// qualquer um conectado aqui mandaria tela, área de transferência ou avisos para o técnico de outra sessão.
    /// </summary>
    private bool IsMyViewer(string? viewerId) =>
        IsCurrentDesktop && !string.IsNullOrWhiteSpace(viewerId) && ViewerList.Contains(viewerId);

    /// <summary>
    /// A sessão do servidor passa para uma cópia nova do app quando o Windows troca de sessão ou o app é
    /// reaberto. A cópia antiga não fala mais pela sessão: antes ela continuava respondendo ao "ping" (e nunca
    /// fechava, aparecendo como técnico fantasma), pedia outro reinício a cada troca de sessão e, ao fechar,
    /// derrubava a sessão da cópia nova ("Tempo esgotado" depois do login).
    /// </summary>
    private bool IsCurrentDesktop =>
        !string.IsNullOrWhiteSpace(SessionInfo.DesktopConnectionId) &&
        SessionInfo.DesktopConnectionId == Context.ConnectionId;

    public async Task DisconnectViewer(string viewerID, bool notifyViewer)
    {
        if (!IsCurrentDesktop)
        {
            return;
        }
        var wasViewer = ViewerList.Remove(viewerID);

        if (notifyViewer && wasViewer)
        {
            // O computador encerrou (usuário clicou em "Encerrar acesso" ou o app fechou).
            if (wasViewer)
            {
                await _audit.SessionEnded(viewerID, RemoteControlAuditService.EndedOnComputer);
            }
            await _viewerHub.Clients.Client(viewerID).ViewerRemoved();
        }
    }

    public async Task<string> GetSessionID()
    {
        using var scope = _logger.BeginScope(nameof(GetSessionID));

        SessionInfo.Mode = RemoteControlMode.Attended;

        var sessionId = string.Empty;

        while (true)
        {
            // Use a cryptographically secure RNG so session IDs can't be predicted.
            // (System.Random is not suitable for security-sensitive values.)
            sessionId = RandomNumberGenerator.GetInt32(0, 1_000_000_000).ToString("D9");

            SessionInfo.AttendedSessionId = sessionId;
            if (_sessionCache.TryAdd(sessionId, SessionInfo))
            {
                break;
            }
            await Task.Yield();
        }

        SessionInfo.SetSessionReadyState(true);
        return sessionId;
    }

    public Task NotifyRequesterUnattendedReady()
    {
        using var scope = _logger.BeginScope(nameof(NotifyRequesterUnattendedReady));

        if (!_sessionCache.TryGetValue($"{SessionInfo.UnattendedSessionId}", out var session))
        {
            _logger.LogError("Connection not found in cache.");
            return Task.CompletedTask;
        }

        session.SetSessionReadyState(true);
        return Task.CompletedTask;
    }

    public async Task NotifySessionChanged(SessionSwitchReasonEx reason, int currentSessionId)
    {
        // Sem técnico nesta sessão (ex.: ele já foi para outra sessão do Windows): não reabre o app.
        if (!IsCurrentDesktop || ViewerList.Count == 0)
        {
            return;
        }

        SessionInfo.StreamerState = StreamerState.ChangingSessions | StreamerState.DisconnectExpected;
        await _viewerHub.Clients.Clients(ViewerList).ShowMessage("Trocando de sessão");
        await NotifySessionChangedImpl(reason, currentSessionId);
    }

    public async Task NotifySessionEnding(SessionEndReasonsEx reason)
    {
        if (!IsCurrentDesktop)
        {
            return;
        }

        switch (reason)
        {
            case SessionEndReasonsEx.Logoff:
                SessionInfo.StreamerState = StreamerState.WindowsLoggingOff | StreamerState.DisconnectExpected;
                await _viewerHub.Clients.Clients(ViewerList).ShowMessage("Sessão do Windows encerrando");
                await NotifySessionChangedImpl(SessionSwitchReasonEx.SessionLogoff, -1);
                break;
            case SessionEndReasonsEx.SystemShutdown:
                SessionInfo.StreamerState = StreamerState.WindowsShuttingDown | StreamerState.DisconnectExpected;
                await _viewerHub.Clients.Clients(ViewerList).ShowMessage("Aguardando o dispositivo reiniciar");
                break;
            default:
                break;
        }
    }

    public async Task NotifyViewersRelaunchedScreenCasterReady(string[] viewerIDs)
    {
        // Só depois de entrar na sessão com a chave (ReceiveUnattendedSessionInfo), e só para os visualizadores dela.
        if (SessionInfo.Mode != RemoteControlMode.Unattended || string.IsNullOrEmpty(SessionInfo.AccessKey))
        {
            return;
        }
        viewerIDs = (viewerIDs ?? [])
            .Where(x => IsMyViewer(x) || SessionInfo.PendingViewerIds.Contains(x))
            .ToArray();

        SessionInfo.DesktopConnectionId = Context.ConnectionId;
        await _viewerHub.Clients
            .Clients(viewerIDs)
            .RelaunchedScreenCasterReady(
                SessionInfo.UnattendedSessionId,
                SessionInfo.AccessKey);

        // Sessão assistida elevada pelo técnico: o app do agente está pronto, então o técnico sai da sessão
        // assistida e a janela do usuário fecha (senão ficariam duas sessões abertas no computador).
        if (SessionInfo.ElevatedFrom is { } attended)
        {
            SessionInfo.ElevatedFrom = null;
            foreach (var viewerId in viewerIDs)
            {
                attended.ViewerList.Remove(viewerId);
            }
            if (!string.IsNullOrWhiteSpace(attended.DesktopConnectionId))
            {
                try
                {
                    foreach (var viewerId in viewerIDs)
                    {
                        await Clients.Client(attended.DesktopConnectionId).ViewerDisconnected(viewerId);
                    }
                    await Clients.Client(attended.DesktopConnectionId).CloseAfterElevation();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not close the attended window after elevation.");
                }
            }
        }
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        _logger.LogDebug("Desktop app disconnected. Streamer State: {state}.  Viewer Count: {count}",
            SessionInfo.StreamerState,
            ViewerList.Count);

        // Cópia antiga (a sessão já passou para outra): só sai, sem mexer na sessão.
        if (!string.IsNullOrWhiteSpace(SessionInfo.DesktopConnectionId) && !IsCurrentDesktop)
        {
            _logger.LogInformation("Old desktop app instance disconnected; the session belongs to a newer instance.");
            await base.OnDisconnectedAsync(exception);
            return;
        }

        SessionInfo.SetSessionReadyState(false);

        if (SessionInfo.Mode == RemoteControlMode.Attended)
        {
            SessionInfo.StreamerState = StreamerState.Disconnected;
            _ = _sessionCache.TryRemove(SessionInfo.AttendedSessionId, out _);
            await _viewerHub.Clients.Clients(ViewerList).ScreenCasterDisconnected();
        }
        else if (
            SessionInfo.Mode == RemoteControlMode.Unattended &&
            !SessionInfo.StreamerState.HasFlag(StreamerState.DisconnectExpected))
        {
            // Don't restart if consent wasn't granted on the first request.
            // (RequireConsent is cleared once the user grants access.)
            if (ViewerList.Count > 0 && !SessionInfo.RequireConsent)
            {
                await RestartScreenCaster();
            }
            else
            {
                _ = _sessionCache.TryRemove($"{SessionInfo.UnattendedSessionId}", out _);
            }
        }

        await base.OnDisconnectedAsync(exception);
    }

    public async Task<Result<string>> PingViewer(string viewerConnectionId)
    {
        if (!IsMyViewer(viewerConnectionId))
        {
            return Result.Fail<string>("Viewer not in this session.");
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var response = await _viewerHub.Clients.Client(viewerConnectionId).PingViewer(cts.Token);
            return Result.Ok(response);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to ping viewer with connection ID {connectionId}.", viewerConnectionId);
            return Result.Fail<string>("Failed to ping viewer.");
        }
    }

    /// <summary>
    /// Suporte instantâneo: o app informa quem está logado no computador (só para exibir ao técnico).
    /// </summary>
    public Task ReceiveLoggedOnUser(string? login, string? displayName)
    {
        if (!IsCurrentDesktop)
        {
            return Task.CompletedTask;
        }
        static string? Clean(string? value)
        {
            value = value?.Trim();
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }
            value = new string(value.Where(c => !char.IsControl(c)).ToArray());
            return value.Length > 100 ? value[..100] : value;
        }

        SessionInfo.LoggedOnUserLogin = Clean(login);
        SessionInfo.LoggedOnUserName = Clean(displayName);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Sessão assistida aberta num computador com o agente: guarda o ID do computador e o processo do app,
    /// para o técnico poder pedir permissão de administrador (ViewerHub.ElevateAttendedSession).
    /// Nada aqui dá acesso: o servidor confere o perfil e o acesso do técnico ao computador, e o agente confere o processo.
    /// </summary>
    public Task ReceiveAttendedDeviceInfo(string? deviceId, int windowsSessionId, int processId)
    {
        if (SessionInfo.Mode == RemoteControlMode.Attended &&
            Guid.TryParse(deviceId, out _) &&
            processId > 0)
        {
            SessionInfo.AttendedDeviceId = deviceId!.Trim();
            SessionInfo.AttendedProcessId = processId;
        }
        return Task.CompletedTask;
    }

    /// <summary>Nome do computador como o app informou: sem caracteres de controle e com no máximo 64 letras.</summary>
    private static string CleanMachineName(string? machineName)
    {
        var value = new string((machineName ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
        return value.Length > 64 ? value[..64] : value;
    }

    public Task ReceiveAttendedSessionInfo(string machineName)
    {
        SessionInfo.DesktopConnectionId = Context.ConnectionId;
        SessionInfo.StartTime = DateTimeOffset.Now;
        SessionInfo.MachineName = CleanMachineName(machineName);

        return Task.CompletedTask;
    }

    public Task<Result> ReceiveUnattendedSessionInfo(Guid unattendedSessionId, string accessKey, string machineName, string requesterName, string organizationName)
    {
        // Sessões autônomas são criadas pelo servidor (RemoteControlLauncher) antes de o app abrir,
        // já com a chave de acesso. O app só entra numa sessão existente e com a mesma chave.
        if (!_sessionCache.TryGetValue($"{unattendedSessionId}", out var serverSession))
        {
            _logger.LogWarning(
                "Desktop app tried to join unattended session {sessionId}, which doesn't exist on the server.",
                unattendedSessionId);
            return Task.FromResult(Result.Fail("Sessão não encontrada no servidor."));
        }

        if (string.IsNullOrEmpty(serverSession.AccessKey) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes($"{accessKey}"), Encoding.UTF8.GetBytes(serverSession.AccessKey)))
        {
            _logger.LogWarning("Desktop app tried to join unattended session {sessionId} with the wrong access key.", unattendedSessionId);
            return Task.FromResult(Result.Fail("Chave de acesso inválida."));
        }

        // A cópia anterior do app (outra sessão do Windows ou antes do reinício) solta os técnicos e fecha.
        var previousDesktop = serverSession.DesktopConnectionId;
        if (!string.IsNullOrWhiteSpace(previousDesktop) && previousDesktop != Context.ConnectionId)
        {
            foreach (var viewerId in serverSession.ViewerList.ToArray())
            {
                _ = Clients.Client(previousDesktop).ViewerDisconnected(viewerId);
            }
        }

        SessionInfo = serverSession;
        SessionInfo.Mode = RemoteControlMode.Unattended;
        SessionInfo.DesktopConnectionId = Context.ConnectionId;
        SessionInfo.StartTime = DateTimeOffset.Now;
        SessionInfo.MachineName = CleanMachineName(machineName);

        return Task.FromResult(Result.Ok());
    }

    public async Task SendConnectionRequestDenied(string viewerID)
    {
        if (!IsMyViewer(viewerID))
        {
            return;
        }
        await _audit.SessionEnded(viewerID, RemoteControlAuditService.DeniedByUser);
        await _viewerHub.Clients.Client(viewerID).ConnectionRequestDenied();
    }

    public async Task SendDesktopStream(IAsyncEnumerable<byte[]> stream, Guid streamId)
    {
        using var signaler = _streamCache.GetOrAdd(streamId, key => new StreamSignaler(streamId));
        signaler.DesktopConnectionId = Context.ConnectionId;

        try
        {
            signaler.Stream = stream;
            signaler.ReadySignal.Release();

            // TODO: We can remove the timeout once we implement add a
            // timeout for viewer idle (i.e. no input).
            await signaler.EndSignal.WaitAsync(TimeSpan.FromHours(8));
        }
        finally
        {
            _ = _streamCache.TryRemove(signaler.StreamId, out _);
        }
    }

    public Task SendDtoToViewer(byte[] dto, string viewerId)
    {
        if (!IsMyViewer(viewerId))
        {
            return Task.CompletedTask;
        }
        return _viewerHub.Clients.Client(viewerId).SendDtoToViewer(dto);
    }


    /// <summary>Conexão direta (beta): resposta e candidatos do computador para um visualizador desta sessão.</summary>
    public Task SendRtcSignalToViewer(string viewerId, string kind, string payload)
    {
        if (!IsMyViewer(viewerId) || kind is not ("answer" or "candidate") || payload is null || payload.Length > 64_000)
        {
            return Task.CompletedTask;
        }
        return _viewerHub.Clients.Client(viewerId).ReceiveRtcSignal(kind, payload);
    }



    public Task SendMessageToViewer(string viewerId, string message)
    {
        if (!IsMyViewer(viewerId))
        {
            return Task.CompletedTask;
        }
        message ??= string.Empty;
        return _viewerHub.Clients.Client(viewerId).ShowMessage(message.Length > 500 ? message[..500] : message);
    }


    public Task SendConsentRequestToViewer(string viewerId, int autoAcceptSeconds)
    {
        if (!IsMyViewer(viewerId))
        {
            return Task.CompletedTask;
        }
        return _viewerHub.Clients.Client(viewerId).ConsentRequested(Math.Clamp(autoAcceptSeconds, 0, 600));
    }


    private async Task RestartScreenCaster()
    {
        SessionInfo.StreamerState = StreamerState.Reconnecting;
        await _viewerHub.Clients.Clients(ViewerList).Reconnecting();

        if (!_agentCache.TryGetConnectionId(SessionInfo.DeviceId, out var agentConnectionId))
        {
            await _viewerHub.Clients
                .Clients(SessionInfo.ViewerList)
                .ShowMessage("Aguardando o agente ficar online");

            return;
        }

        SessionInfo.AgentConnectionId = agentConnectionId;

        await _agentHub.Clients.Client(agentConnectionId).RestartScreenCaster(SessionInfo);
    }
    private async Task NotifySessionChangedImpl(SessionSwitchReasonEx reason, int currentSessionId)
    {
        if (SessionInfo.RequireConsent || string.IsNullOrWhiteSpace(SessionInfo.AgentConnectionId))
        {
            // Don't restart if consent wasn't granted on the first request.
            return;
        }

        _logger.LogDebug(
            "Windows session changed during remote control.  Reason: {reason}.  Current Session ID: {windowsSessionId}.  Session: {sessionId}.",
            reason,
            currentSessionId,
            SessionInfo.UnattendedSessionId);

        await _agentHub.Clients.Client(SessionInfo.AgentConnectionId).RestartScreenCaster(SessionInfo);
    }
}
