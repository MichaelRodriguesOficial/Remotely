using Monitaris.Server.Enums;
using Monitaris.Server.Services;
using Monitaris.Shared.Helpers;

namespace Monitaris.Server.Models;

/// <summary>
/// Contains data related to a remote control session.  Consuming projects
/// are expected to derive a class from this and add project-specific properties.
/// They should add these derived classes to<see cref="IRemoteControlSessionCache"/>
/// when sessions are created.
/// </summary>
public class RemoteControlSession : IDisposable
{
    private ManualResetEventSlim _sessionReadySignal = new(false);
    private bool _disposedValue;
    private StreamerState _streamerState;

    public RemoteControlSession()
    {
        Created = DateTimeOffset.Now;
    }
    public string AccessKey { get; internal set; } = string.Empty;
    public string AgentConnectionId { get; set; } = string.Empty;
    public string AttendedSessionId { get; set; } = string.Empty;
    public DateTimeOffset Created { get; internal set; }
    public string DesktopConnectionId { get; internal set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public DateTimeOffset LastStateChange { get; private set; } = DateTimeOffset.Now;
    public string MachineName { get; internal set; } = string.Empty;
    public RemoteControlMode Mode { get; internal set; }
    /// <summary>
    /// Whether to notify the user via system notification when a remote
    /// control session has started.
    /// </summary>
    public bool NotifyUserOnStart { get; set; } = true;

    public string OrganizationId { get; set; } = string.Empty;
    public string OrganizationName { get; internal set; } = string.Empty;
    public string RequesterName { get; set; } = string.Empty;

    /// <summary>Login de quem está no computador, informado pelo app no suporte instantâneo.</summary>
    public string? LoggedOnUserLogin { get; set; }

    /// <summary>Nome completo de quem está no computador, informado pelo app no suporte instantâneo.</summary>
    public string? LoggedOnUserName { get; set; }

    /// <summary>
    /// Sessão assistida num computador com o agente instalado: o ID dele no painel, a sessão do Windows e o
    /// processo do app (informados pelo próprio app; o servidor e o agente conferem antes de usar).
    /// </summary>
    public string? AttendedDeviceId { get; set; }

    public int AttendedProcessId { get; set; }

    /// <summary>
    /// Sessão criada ao elevar uma assistida: a sessão assistida de origem (o técnico sai dela e a janela
    /// do usuário fecha quando o app do agente estiver pronto).
    /// </summary>
    public RemoteControlSession? ElevatedFrom { get; set; }
    public string RequesterUserName { get; internal set; } = string.Empty;
    /// <summary>
    /// Whether the remote control session requires the end user's consent
    /// before the view can connect.
    /// </summary>
    public bool RequireConsent { get; set; }

    /// <summary>Com aceite pedido: segundos até aceitar sozinho se o usuário não responder (0 = exige resposta).</summary>
    public int ConsentAutoAcceptSeconds { get; set; }

    /// <summary>O que o técnico pode fazer na sessão (perfil de acesso de quem abriu).</summary>
    public RemoteControlPermissions Permissions { get; set; } = RemoteControlPermissions.Full;

    /// <summary>Grupo do computador (para avisos de sessão).</summary>
    public string? DeviceGroupId { get; set; }

    /// <summary>Tela preta pelo grupo: um de <see cref="PrivacyScreenModes"/>.</summary>
    public string PrivacyScreen { get; set; } = PrivacyScreenModes.Allow;

    /// <summary>Gravar esta sessão no servidor (configuração geral ou do grupo).</summary>
    public bool RecordSession { get; set; }

    public DateTimeOffset StartTime { get; internal set; }

    /// <summary>
    /// Current state of the streamer (desktop process) that's associated
    /// with this session.
    /// </summary>
    public StreamerState StreamerState
    {
        get => _streamerState;
        set
        {
            _streamerState = value;
            LastStateChange = DateTimeOffset.Now;
        }
    }

    public Guid StreamId { get; internal set; }
    public Guid UnattendedSessionId { get; set; }
    public string UserConnectionId { get; set; } = string.Empty;

    /// <summary>
    /// Contains a collection of viewer SignalR connection IDs.
    /// </summary>
    public HashSet<string> ViewerList { get; private set; } = new();

    /// <summary>
    /// Visualizadores que vão reconectar quando o app reabrir (troca de sessão do Windows, elevação).
    /// O app reaberto só avisa estes e os da <see cref="ViewerList"/>.
    /// </summary>
    public HashSet<string> PendingViewerIds { get; private set; } = new();

    public bool ViewOnly { get; set; }
    /// <summary>
    /// Creates a new session based off this existing one, but with
    /// a new UnattendedSessionId and AccessKey.
    /// </summary>
    /// <returns></returns>
    public RemoteControlSession CreateNew()
    {
        if (Mode != RemoteControlMode.Unattended)
        {
            throw new InvalidOperationException("Only available in unattended mode.");
        }

        var clone = (RemoteControlSession)MemberwiseClone();
        clone._sessionReadySignal = new(false);
        clone._disposedValue = false;
        clone.Created = DateTimeOffset.Now;
        clone.UnattendedSessionId = Guid.NewGuid();
        clone.AccessKey = RandomGenerator.GenerateAccessKey();
        clone.ViewerList = new();
        clone.PendingViewerIds = new();
        return clone;
    }

    public void Dispose()
    {
        // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    public Task<bool> WaitForSessionReady(TimeSpan waitTime)
    {
        return Task.Run(() => _sessionReadySignal.Wait(waitTime));
    }

    public Task<bool> WaitForSessionReady(CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            try
            {
                _sessionReadySignal.Wait(cancellationToken);
                return true;
            }
            catch
            {
                return false;
            }
        });
    }

    /// <summary>O app de controle remoto do computador está conectado a esta sessão.</summary>
    public bool IsSessionReady => !_disposedValue && _sessionReadySignal.IsSet;

    internal void SetSessionReadyState(bool isReady)
    {
        // A sessão pode já ter saído do cache (e sido descartada) quando o app antigo desconecta,
        // por exemplo depois de trocar a sessão do Windows: não há mais o que sinalizar.
        if (_disposedValue)
        {
            return;
        }
        try
        {
            if (isReady)
            {
                _sessionReadySignal.Set();
            }
            else
            {
                _sessionReadySignal.Reset();
            }
        }
        catch (ObjectDisposedException)
        {
            // Descartada entre a conferência e a chamada.
        }
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposedValue)
        {
            if (disposing)
            {
                _sessionReadySignal.Dispose();
            }
            _disposedValue = true;
        }
    }
}
