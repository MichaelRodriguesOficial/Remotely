using Remotely.Server.Enums;
using Remotely.Server.Filters;
using Remotely.Server.Models;
using Remotely.Server.Services;
using Remotely.Shared.Interfaces;
using Remotely.Shared.Models;
using Remotely.Shared.Models.Dtos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Memory;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Remotely.Server.Hubs;

[ServiceFilter(typeof(ViewerAuthorizationFilter))]
public class ViewerHub : Hub<IViewerHubClient>
{
    private readonly IHubContext<DesktopHub, IDesktopHubClient> _desktopHub;
    private readonly IHubContext<AgentHub, IAgentHubClient> _agentHub;
    private readonly IDataService _dataService;
    private readonly ISessionRecordingSink _sessionRecordingSink;
    private readonly IRemoteControlSessionCache _desktopSessionCache;
    private readonly ILogger<ViewerHub> _logger;
    private readonly IDesktopStreamCache _streamCache;
    private readonly IRemoteControlAuditService _audit;
    private readonly IAccessProfileService _accessProfiles;
    private readonly IRemoteSessionNotifier _notifier;
    private readonly IAgentHubSessionCache _agentCache;
    private readonly IGlpiClient _glpi;

    public ViewerHub(
        IRemoteControlSessionCache desktopSessionCache,
        IDesktopStreamCache streamCache,
        IHubContext<AgentHub, IAgentHubClient> agentHub,
        IHubContext<DesktopHub, IDesktopHubClient> desktopHub,
        ISessionRecordingSink sessionRecordingSink,
        IDataService dataService,
        IRemoteControlAuditService audit,
        IAccessProfileService accessProfiles,
        IRemoteSessionNotifier notifier,
        IAgentHubSessionCache agentCache,
        IGlpiClient glpi,
        ILogger<ViewerHub> logger)
    {
        _glpi = glpi;
        _agentCache = agentCache;
        _notifier = notifier;
        _audit = audit;
        _accessProfiles = accessProfiles;
        _desktopSessionCache = desktopSessionCache;
        _streamCache = streamCache;
        _desktopHub = desktopHub;
        _agentHub = agentHub;
        _dataService = dataService;
        _sessionRecordingSink = sessionRecordingSink;
        _logger = logger;
    }

    private string RequesterDisplayName
    {
        get
        {
            if (Context.Items.TryGetValue(nameof(RequesterDisplayName), out var result) &&
                result is string requesterName)
            {
                return requesterName;
            }
            return string.Empty;
        }
        set
        {
            Context.Items[nameof(RequesterDisplayName)] = value;
        }
    }

    // Failed session ID/access key attempts are tracked per client IP, since an
    // attacker can simply open new hub connections to reset per-connection state.
    private const int MaxFailedSessionAttempts = 20;
    private static readonly TimeSpan _failedAttemptsWindow = TimeSpan.FromMinutes(10);
    private static readonly MemoryCache _failedAttemptsByIp = new(new MemoryCacheOptions());

    private string ClientIp => $"{Context.GetHttpContext()?.Connection?.RemoteIpAddress}";

    private int GetFailedSessionAttempts()
    {
        return _failedAttemptsByIp.TryGetValue(ClientIp, out int count) ? count : 0;
    }

    private void RegisterFailedSessionAttempt()
    {
        var count = GetFailedSessionAttempts() + 1;
        _failedAttemptsByIp.Set(ClientIp, count, _failedAttemptsWindow);
    }

    private const string ControlTakenKey = "ControlTaken";

    /// <summary>O técnico abriu em "Somente visualizar" e depois assumiu o controle (só nesta conexão).</summary>
    private static bool ControlTaken(HubCallerContext context) =>
        context.Items.TryGetValue(ControlTakenKey, out var value) && value is true;

    /// <summary>Sessão só de visualização agora (aberta assim e ainda sem assumir o controle).</summary>
    private bool ViewOnlyNow => SessionInfo.ViewOnly && !ControlTaken(Context);

    /// <summary>Conexão direta (beta): servidores STUN/TURN e se está ligada (JSON). Só para a sessão já aceita.</summary>
    public async Task<string> GetRtcConfig()
    {
        if (!SessionInfo.ViewerList.Contains(Context.ConnectionId) || !IsSessionActive)
        {
            return "{\"Enabled\":false,\"IceServers\":[]}";
        }
        var settings = await _dataService.GetSettings();
        return RtcIceConfig.Build(settings, Context.ConnectionId);
    }

    /// <summary>
    /// Conexão direta (beta): oferta e candidatos do navegador para o computador desta sessão.
    /// O certificado da conexão direta vai dentro da oferta, por este canal já autenticado: só este
    /// visualizador consegue abrir a conexão direta com o computador.
    /// </summary>
    public async Task SendRtcSignal(string kind, string payload)
    {
        if (kind is not ("offer" or "candidate") || payload is null || payload.Length > 64_000)
        {
            return;
        }
        if (!SessionInfo.ViewerList.Contains(Context.ConnectionId) || !IsSessionActive ||
            string.IsNullOrWhiteSpace(SessionInfo.DesktopConnectionId))
        {
            return;
        }
        var settings = await _dataService.GetSettings();
        if (!settings.RemoteControlDirectConnection)
        {
            return;
        }
        // Os servidores STUN/TURN vão junto com a oferta: o computador não pede nada ao servidor.
        var iceConfig = kind == "offer" ? RtcIceConfig.Build(settings, Context.ConnectionId) : string.Empty;
        await _desktopHub.Clients
            .Client(SessionInfo.DesktopConnectionId)
            .ReceiveRtcSignal(Context.ConnectionId, kind, payload, iceConfig);
    }

    /// <summary>
    /// Em "Somente visualizar", passa a controlar o computador (se o perfil permitir teclado e mouse).
    /// Vale só para esta conexão: convidados que só veem continuam só vendo.
    /// </summary>
    public Task<Result> RequestControl()
    {
        if (!Permissions.Input)
        {
            return Task.FromResult(Result.Fail("Seu perfil de acesso só permite ver a tela."));
        }
        if (!SessionInfo.ViewerList.Contains(Context.ConnectionId) || !IsSessionActive)
        {
            return Task.FromResult(Result.Fail("A sessão ainda não foi iniciada."));
        }
        if (ViewOnlyNow)
        {
            Context.Items[ControlTakenKey] = true;
            _logger.LogInformation(
                "Viewer {name} ({user}) took control of {machine} (session opened as view only).",
                SessionInfo.RequesterName, Context.User?.Identity?.Name, SessionInfo.MachineName);
        }
        return Task.FromResult(Result.Ok());
    }

    /// <summary>A sessão desta conexão já foi aceita (consentimento dado, quando pedido).</summary>
    private bool IsSessionActive => _activeViewers.ContainsKey(Context.ConnectionId);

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
    public async Task<Result> ChangeWindowsSession(int targetWindowsSession)
    {
        try
        {
            if (!Permissions.SystemActions || !Permissions.Input || ViewOnlyNow)
            {
                return Result.Fail("Seu perfil não permite trocar a sessão do Windows.");
            }

            if (!IsSessionActive || string.IsNullOrWhiteSpace(SessionInfo.AgentConnectionId))
            {
                return Result.Fail("A sessão ainda não foi iniciada.");
            }

            if (SessionInfo.Mode != RemoteControlMode.Unattended)
            {
                return Result.Fail("Disponível apenas no modo autônomo.");
            }

            SessionInfo.ViewerList.Remove(Context.ConnectionId);
            await _desktopHub.Clients
                .Client(SessionInfo.DesktopConnectionId)
                .ViewerDisconnected(Context.ConnectionId);

            SessionInfo = SessionInfo.CreateNew();
            SessionInfo.PendingViewerIds.Add(Context.ConnectionId);
            _desktopSessionCache.AddOrUpdate($"{SessionInfo.UnattendedSessionId}", SessionInfo);

            await _agentHub.Clients
                .Client(SessionInfo.AgentConnectionId)
                .ChangeWindowsSession(
                    Context.ConnectionId,
                    $"{SessionInfo.UnattendedSessionId}",
                    SessionInfo.AccessKey,
                    SessionInfo.UserConnectionId,
                    SessionInfo.RequesterName,
                    SessionInfo.OrganizationName,
                    SessionInfo.OrganizationId,
                    targetWindowsSession);

            return Result.Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while changing Windows session.");
            return Result.Fail("Erro ao trocar a sessão do Windows.");
        }
    }

    /// <summary>
    /// O que falta para a sessão assistida poder ser elevada (null = pode). Usado no botão e no pedido.
    /// </summary>
    private async Task<(string? Problem, Remotely.Shared.Entities.RemotelyUser? User, Remotely.Shared.Entities.Device? Device)> CheckElevation()
    {
        var session = SessionInfo;
        if (session.Mode != RemoteControlMode.Attended)
        {
            return ("Disponível só na sessão assistida (aberta pelo atalho ou pelo código).", null, null);
        }
        if (!session.ViewerList.Contains(Context.ConnectionId))
        {
            return ("A sessão ainda não foi iniciada.", null, null);
        }
        if (!Permissions.SystemActions || !Permissions.Input || ViewOnlyNow)
        {
            return ("Seu perfil não permite pedir permissão de administrador.", null, null);
        }
        if (Context.User?.Identity?.IsAuthenticated != true ||
            await _dataService.GetUserByName($"{Context.User.Identity.Name}") is not { IsSuccess: true } userResult)
        {
            return ("Entre no painel para pedir permissão de administrador.", null, null);
        }
        var user = userResult.Value;
        if (string.IsNullOrWhiteSpace(session.AttendedDeviceId) || session.AttendedProcessId <= 0)
        {
            return ("Este computador não tem o agente instalado: peça ao usuário para abrir o suporte com \"Executar como administrador\".", null, null);
        }
        if (!_accessProfiles.GetPermissions(user).RemoteControl ||
            !_dataService.DoesUserHaveAccessToDevice(session.AttendedDeviceId, user))
        {
            return ("Você não tem acesso a este computador no painel.", null, null);
        }
        if (!_agentCache.TryGetByDeviceId(session.AttendedDeviceId, out var device) ||
            !_agentCache.TryGetConnectionId(session.AttendedDeviceId, out _))
        {
            return ("O agente do computador não está conectado.", null, null);
        }
        // O app informou o ID do computador: confere com o que o agente diz (mesmo computador e organização).
        if (device.OrganizationID != user.OrganizationID ||
            !string.Equals(device.DeviceName, session.MachineName, StringComparison.OrdinalIgnoreCase))
        {
            return ("Não foi possível confirmar que esta sessão é do computador do painel.", null, null);
        }
        if (device.Platform?.Contains("Windows", StringComparison.OrdinalIgnoreCase) != true)
        {
            return ("Disponível só no Windows.", null, null);
        }
        return (null, user, device);
    }

    /// <summary>
    /// Sessão assistida (o usuário abriu o atalho ou o ícone, sem ser administrador): o técnico pede permissão
    /// de administrador, como no AnyDesk. O agente do computador reabre a sessão como SYSTEM na mesma sessão
    /// do Windows e o visualizador reconecta sozinho. A partir daí o técnico vê os pedidos do UAC e pode
    /// digitar a senha de administrador neles; o usuário não precisa saber senha nenhuma.
    /// </summary>
    public async Task<Result> ElevateAttendedSession()
    {
        try
        {
            var (problem, user, device) = await CheckElevation();
            if (problem is not null || user is null || device is null)
            {
                return Result.Fail(problem ?? "Não foi possível elevar a sessão.");
            }
            if (!_agentCache.TryGetConnectionId(device.ID, out var agentConnectionId))
            {
                return Result.Fail("O agente do computador não está conectado.");
            }

            var attended = SessionInfo;
            var orgName = await _dataService.GetOrganizationNameById(device.OrganizationID);
            var settings = await _dataService.GetSettings();
            Remotely.Shared.Entities.DeviceGroup? group = null;
            if (!string.IsNullOrWhiteSpace(device.DeviceGroupID) &&
                await _dataService.GetDeviceGroup(device.DeviceGroupID) is { IsSuccess: true } groupResult)
            {
                group = groupResult.Value;
            }

            var permissions = Permissions;
            var elevated = new RemoteControlSession
            {
                UnattendedSessionId = Guid.NewGuid(),
                AccessKey = Remotely.Shared.Helpers.RandomGenerator.GenerateAccessKey(),
                UserConnectionId = Context.ConnectionId,
                AgentConnectionId = agentConnectionId,
                DeviceId = device.ID,
                DeviceGroupId = group?.ID,
                OrganizationId = device.OrganizationID,
                OrganizationName = orgName.IsSuccess ? orgName.Value : string.Empty,
                RequesterName = string.IsNullOrWhiteSpace(RequesterDisplayName) ? $"{user.UserOptions?.DisplayName}" : RequesterDisplayName,
                Permissions = permissions,
                ViewOnly = false,
                // O usuário já aceitou ao passar o código: não pergunta de novo.
                RequireConsent = false,
                NotifyUserOnStart = true,
                PrivacyScreen = RemoteControlPolicy.NormalizePrivacy(group?.PrivacyScreen),
                RecordSession = attended.RecordSession || settings.EnableRemoteControlRecording || group?.RecordSessions == true,
                ElevatedFrom = attended
            };
            elevated.Mode = RemoteControlMode.Unattended;
            elevated.PendingViewerIds.Add(Context.ConnectionId);
            elevated.RequesterUserName = user.UserName ?? string.Empty;
            _desktopSessionCache.AddOrUpdate($"{elevated.UnattendedSessionId}", elevated);

            _logger.LogWarning(
                "Attended session on {machine} elevated through the agent by {user}. Device: {deviceId}. Viewer: {connectionId}.",
                attended.MachineName, user.UserName, device.ID, Context.ConnectionId);

            await _agentHub.Clients.Client(agentConnectionId).ElevateAttendedSession(
                Context.ConnectionId,
                $"{elevated.UnattendedSessionId}",
                elevated.AccessKey,
                elevated.UserConnectionId,
                elevated.RequesterName,
                elevated.OrganizationName,
                elevated.OrganizationId,
                attended.AttendedProcessId);

            return Result.Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while elevating an attended session.");
            return Result.Fail("Erro ao pedir permissão de administrador.");
        }
    }

    public async IAsyncEnumerable<byte[]> GetDesktopStream()
    {
        // Só quem já está numa sessão aceita recebe a imagem.
        if (!IsSessionActive || !SessionInfo.ViewerList.Contains(Context.ConnectionId))
        {
            yield break;
        }

        var streamId = SessionInfo.StreamId;
        var sessionResult = await _streamCache.WaitForStreamSession(
            streamId,
            Context.ConnectionId,
            TimeSpan.FromSeconds(30));

        if (!sessionResult.IsSuccess)
        {
            _logger.LogError("Timed out while waiting for desktop stream.");
            // Já há um pedido mais novo (o app foi reaberto de novo): não assusta o técnico.
            if (SessionInfo.StreamId == streamId)
            {
                await Clients.Caller.ShowMessage("Tempo esgotado");
            }
            yield break;
        }

        var signaler = sessionResult.Value;

        if (signaler.Stream is null)
        {
            _logger.LogError("Stream was null.");
            yield break;
        }

        SessionInfo.StreamerState = StreamerState.Connected;

        try
        {
            await foreach (var chunk in signaler.Stream)
            {
                yield return chunk;
            }
        }
        finally
        {
            signaler.EndSignal.Release();
            _logger.LogInformation("Streaming session ended for {sessionId}.", SessionInfo.StreamId);
        }
    }

    private const string PermissionsKey = "RemoteControlPermissions";
    internal const string LastInputKey = "RemoteControlLastInput";

    internal static bool IsInputDto(DtoType dtoType) => dtoType is
        DtoType.MouseMove or DtoType.MouseDown or DtoType.MouseUp or DtoType.Tap or
        DtoType.MouseWheel or DtoType.KeyDown or DtoType.KeyUp or DtoType.KeyPress;

    /// <summary>Permissões desta conexão (definidas quando a sessão é aceita).</summary>
    private RemoteControlPermissions Permissions =>
        Context.Items.TryGetValue(PermissionsKey, out var value) && value is RemoteControlPermissions permissions
            ? permissions
            : RemoteControlPermissions.Full;

    /// <summary>
    /// Anotação do que foi feito na sessão (fica no histórico) e, se pedido, acompanhamento num chamado
    /// do GLPI ou um chamado novo. glpiMode: um de <see cref="GlpiModes"/>.
    /// </summary>
    public async Task<Result<string>> SaveSessionNote(string? note, string? glpiMode, string? ticketId)
    {
        var logId = _audit.GetOpenLogId(Context.ConnectionId);
        if (logId is null || Context.User?.Identity?.IsAuthenticated != true)
        {
            return Result.Fail<string>("Esta sessão não tem registro no histórico.");
        }

        note = note?.Trim() ?? string.Empty;
        if (note.Length > TextLimits.SessionNote)
        {
            note = note[..TextLimits.SessionNote];
        }

        var mode = (glpiMode ?? GlpiModes.None).Trim().ToLowerInvariant();
        if (mode == GlpiModes.None || string.IsNullOrWhiteSpace(note))
        {
            if (!string.IsNullOrWhiteSpace(note))
            {
                await _audit.Update(logId, note: note);
            }
            return Result.Ok(string.Empty);
        }

        var settings = await _dataService.GetSettings();
        if (!_glpi.IsConfigured(settings))
        {
            await _audit.Update(logId, note: note);
            return Result.Fail<string>("Anotação salva, mas o GLPI não está configurado.");
        }

        var session = await _audit.GetSession(logId);
        var machine = session?.DeviceName ?? SessionInfo.MachineName;
        var content =
            $"Acesso remoto pelo Remotely\n" +
            $"Computador: {machine}\n" +
            $"Técnico: {RequesterDisplayName}\n" +
            $"Início: {session?.StartedAt.ToLocalTime():dd/MM/yyyy HH:mm}\n\n" +
            note;

        Result<string> result = mode switch
        {
            GlpiModes.Followup => await _glpi.AddFollowup(settings, ticketId ?? string.Empty, content),
            GlpiModes.Ticket => await _glpi.CreateTicket(settings, $"Acesso remoto - {machine}", content, machine),
            _ => Result.Fail<string>("Opção do GLPI inválida.")
        };

        if (!result.IsSuccess)
        {
            await _audit.Update(logId, note: note);
            return Result.Fail<string>($"Anotação salva no histórico. {result.Reason}");
        }

        await _audit.Update(logId, note: note, ticketId: result.Value);
        _logger.LogInformation(
            "Session note sent to GLPI ({mode}) ticket {ticket}. User: {user}.",
            mode, result.Value, Context.User?.Identity?.Name);
        return Result.Ok(result.Value);
    }

    /// <summary>Pelo último inventário: rede só por Wi-Fi, sem cabo ligado.</summary>
    internal static bool IsOnlyOnWifi(Remotely.Shared.Models.Inventory.DeviceInventory? inventory)
    {
        var ports = inventory?.NetworkPorts?
            .Where(x => x.Connected == true && x.Virtual != true)
            .ToList() ?? [];
        return ports.Any(x => x.Type == "Wi-Fi") && !ports.Any(x => x.Type == "Ethernet");
    }

    /// <summary>
    /// Boas-vindas do chat (Personalização), só quando o usuário sabe da sessão (assistida, ou sem acompanhamento
    /// com aviso ligado): numa sessão silenciosa, o chat abriria na tela dele. O visualizador manda depois do aceite.
    /// </summary>
    private async Task<string?> GetWelcomeMessage()
    {
        var session = SessionInfo;
        if (string.IsNullOrWhiteSpace(session.OrganizationId) ||
            (session.Mode == RemoteControlMode.Unattended && !session.NotifyUserOnStart))
        {
            return null;
        }
        var branding = await _dataService.GetBrandingInfo(session.OrganizationId);
        if (!branding.IsSuccess)
        {
            return null;
        }
        return Remotely.Shared.Models.BrandingTexts.ChatWelcome(
            branding.Value,
            string.IsNullOrWhiteSpace(session.RequesterName) ? "Suporte de TI" : session.RequesterName,
            string.IsNullOrWhiteSpace(session.OrganizationName) ? "a empresa" : session.OrganizationName,
            string.IsNullOrWhiteSpace(session.MachineName) ? "este computador" : session.MachineName);
    }

    public async Task<RemoteControlViewerOptions> GetViewerOptions()
    {
        var settings = await _dataService.GetSettings();
        var onWifi = false;
        if (!string.IsNullOrWhiteSpace(SessionInfo.DeviceId))
        {
            var record = await _dataService.GetDeviceInventory(SessionInfo.DeviceId);
            onWifi = IsOnlyOnWifi(Remotely.Shared.Models.Inventory.InventorySerializer.FromJson(record?.Data));
        }
        var permissions = Permissions;
        var canElevate = SessionInfo.Mode == RemoteControlMode.Attended &&
            !string.IsNullOrWhiteSpace(SessionInfo.AttendedDeviceId) &&
            (await CheckElevation()).Problem is null;
        var welcome = await GetWelcomeMessage();
        var (remoteUserLogin, remoteUserName) = await GetRemoteUser(settings);
        return new RemoteControlViewerOptions()
        {
            WelcomeMessage = welcome,
            ShouldRecordSession = settings.EnableRemoteControlRecording || SessionInfo.RecordSession,
            PrivacyScreen = RemoteControlPolicy.NormalizePrivacy(SessionInfo.PrivacyScreen),
            DeviceOnWifi = onWifi,
            AllowNote = Context.User?.Identity?.IsAuthenticated == true &&
                _audit.GetOpenLogId(Context.ConnectionId) is not null,
            GlpiEnabled = Context.User?.Identity?.IsAuthenticated == true &&
                _audit.GetOpenLogId(Context.ConnectionId) is not null &&
                _glpi.IsConfigured(settings),
            AllowInput = permissions.Input && !ViewOnlyNow,
            CanTakeControl = permissions.Input && ViewOnlyNow,
            AllowFiles = permissions.Files,
            AllowClipboard = permissions.Clipboard,
            AllowSystemActions = permissions.SystemActions,
            CanElevate = canElevate,
            IdleTimeoutMinutes = Math.Max(0, settings.RemoteControlIdleMinutes),
            // O painel lateral só existe em sessão aberta pelo painel, com técnico logado.
            // A página do painel confere de novo o acesso ao computador.
            DeviceId = SessionInfo.Mode == RemoteControlMode.Unattended &&
                Context.User?.Identity?.IsAuthenticated == true &&
                !string.IsNullOrWhiteSpace(SessionInfo.DeviceId)
                    ? SessionInfo.DeviceId
                    : null,
            DeviceName = string.IsNullOrWhiteSpace(SessionInfo.MachineName) ? null : SessionInfo.MachineName,
            RemoteUserName = remoteUserName,
            RemoteUserLogin = remoteUserLogin,
            DevicePlatform = !string.IsNullOrWhiteSpace(SessionInfo.DeviceId) &&
                _agentCache.TryGetByDeviceId(SessionInfo.DeviceId, out var sessionDevice)
                    ? sessionDevice.Platform
                    : null
        };
    }

    /// <summary>
    /// Quem está logado no computador agora, no mesmo formato dos cartões de dispositivo
    /// (Configuração › formato do nome). Só para técnico logado em sessão de um computador do painel.
    /// </summary>
    private async Task<(string? Login, string? Name)> GetRemoteUser(SettingsModel settings)
    {
        if (Context.User?.Identity?.IsAuthenticated != true)
        {
            return (null, null);
        }

        if (string.IsNullOrWhiteSpace(SessionInfo.DeviceId))
        {
            // Suporte instantâneo: o computador não está no painel; vale o que o próprio app informou.
            var sessionLogin = SessionInfo.LoggedOnUserLogin;
            var sessionName = SessionInfo.LoggedOnUserName;
            return (sessionLogin, string.IsNullOrWhiteSpace(sessionName) ? sessionLogin : sessionName);
        }

        Remotely.Shared.Entities.Device? device = null;
        if (_agentCache.TryGetByDeviceId(SessionInfo.DeviceId, out var cached))
        {
            device = cached;
        }
        else if (!string.IsNullOrWhiteSpace(SessionInfo.OrganizationId) &&
            await _dataService.GetDevice(SessionInfo.OrganizationId, SessionInfo.DeviceId) is { IsSuccess: true } stored)
        {
            device = stored.Value;
        }

        // O app da sessão informa quem está logado agora (troca de usuário): vale mais que o último inventário.
        var sessionUser = SessionInfo.LoggedOnUserLogin;
        static string Bare(string? value) => (value ?? string.Empty).Split('\\').Last().Trim();

        if (device is null || string.IsNullOrWhiteSpace(device.CurrentUser))
        {
            return string.IsNullOrWhiteSpace(sessionUser) ? (null, null) : (sessionUser, sessionUser);
        }

        var (login, fullName) = Remotely.Server.Components.Devices.DeviceDisplay.GetUser(device, settings.UserNameDisplayFormat);
        login = string.IsNullOrWhiteSpace(login) ? null : login;
        if (!string.IsNullOrWhiteSpace(sessionUser) &&
            !string.Equals(Bare(sessionUser), Bare(login), StringComparison.OrdinalIgnoreCase))
        {
            return (sessionUser, sessionUser);
        }
        return (login, string.IsNullOrWhiteSpace(fullName) ? login : fullName);
    }

    /// <summary>
    /// "Reiniciar e voltar": reinicia o computador sem encerrar a sessão. Quando o agente volta,
    /// o servidor reabre a tela remota (AgentHub.CheckForPendingRemoteControlSessions) e o visualizador reconecta.
    /// </summary>
    public async Task<Result> RestartDevice(string? mode)
    {
        var safeMode = string.Equals(mode, "safe", StringComparison.OrdinalIgnoreCase);
        var session = SessionInfo;
        if (session.Mode != RemoteControlMode.Unattended || string.IsNullOrWhiteSpace(session.DeviceId))
        {
            return Result.Fail("Disponível só no acesso aberto pelo painel.");
        }

        if (!session.ViewerList.Contains(Context.ConnectionId) || !IsSessionActive)
        {
            return Result.Fail("A sessão ainda não foi iniciada.");
        }

        if (!Permissions.SystemActions || !Permissions.Input || (session.ViewOnly && !ControlTaken(Context)))
        {
            return Result.Fail("Seu perfil não permite reiniciar o computador.");
        }

        if (!_agentCache.TryGetConnectionId(session.DeviceId, out var agentConnectionId))
        {
            return Result.Fail("O agente do computador não está conectado.");
        }

        if (safeMode &&
            (!_agentCache.TryGetByDeviceId(session.DeviceId, out var device) ||
             device.Platform?.Contains("Windows", StringComparison.OrdinalIgnoreCase) != true))
        {
            return Result.Fail("O modo de segurança só existe no Windows.");
        }

        // Desconexão esperada: a sessão fica guardada até o agente voltar, sem tentar reabrir antes.
        session.StreamerState = StreamerState.WindowsShuttingDown | StreamerState.DisconnectExpected;
        session.AgentConnectionId = agentConnectionId;
        Context.Items[LastInputKey] = DateTimeOffset.Now;
        Context.Items.Remove(IdleWarnedKey);

        _logger.LogInformation(
            "Restart ({mode}) requested from remote control. Device: {deviceId}. User: {user}. Viewer: {connectionId}.",
            safeMode ? "safe mode" : "normal",
            session.DeviceId,
            Context.User?.Identity?.Name,
            Context.ConnectionId);

        await _agentHub.Clients.Client(agentConnectionId).PowerAction(safeMode ? PowerActionNames.RestartSafeMode : PowerActionNames.Restart, 0);

        var others = session.ViewerList.Where(x => x != Context.ConnectionId).ToList();
        if (others.Count > 0)
        {
            await Clients.Clients(others).ShowMessage("O computador está reiniciando. O acesso volta quando ele ligar.");
        }

        return Result.Ok();
    }

    /// <summary>Esperando o computador reiniciar ou reabrir a tela remota (não conta como sessão parada).</summary>
    internal static bool IsWaitingForDevice(HubCallerContext context) =>
        context.Items.TryGetValue(nameof(SessionInfo), out var value) &&
        value is RemoteControlSession session &&
        (session.StreamerState.HasFlag(StreamerState.DisconnectExpected) ||
         session.StreamerState.HasFlag(StreamerState.Reconnecting));

    /// <summary>
    /// Confere no servidor se o tipo de mensagem é permitido para esta conexão. O visualizador esconde
    /// os botões, mas a regra vale aqui: um visualizador alterado não passa por cima do perfil.
    /// </summary>
    public static bool IsDtoAllowed(DtoType dtoType, RemoteControlPermissions permissions, bool viewOnly)
    {
        return dtoType switch
        {
            DtoType.MouseMove or DtoType.MouseDown or DtoType.MouseUp or DtoType.Tap or
            DtoType.MouseWheel or DtoType.KeyDown or DtoType.KeyUp or DtoType.KeyPress or
            DtoType.SetKeyStatesUp => permissions.Input && !viewOnly,
            DtoType.ClipboardText or DtoType.TextTransfer => permissions.Clipboard && permissions.Input && !viewOnly,
            DtoType.File or DtoType.OpenFileTransferWindow or DtoType.FolderListRequest or
            DtoType.DownloadFilesRequest => permissions.Files,
            DtoType.CtrlAltDel or DtoType.ToggleBlockInput or
            DtoType.TogglePrivacyScreen => permissions.SystemActions && permissions.Input && !viewOnly,
            _ => true
        };
    }

    public async Task InvokeCtrlAltDel()
    {
        // Antes do usuário aceitar (ou de entrar na sessão) não manda nada para o computador.
        if (!IsSessionActive || string.IsNullOrWhiteSpace(SessionInfo.AgentConnectionId) ||
            !IsDtoAllowed(DtoType.CtrlAltDel, Permissions, ViewOnlyNow))
        {
            return;
        }

        try
        {
            await _agentHub.Clients.Client(SessionInfo.AgentConnectionId).InvokeCtrlAltDel();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while invoking Ctrl+Alt+Del.");
        }
    }

    // Fechar a aba ou o navegador sem clicar no X: o viewer avisa no "pagehide" pelo hub
    // (ViewerClosing) e por navigator.sendBeacon com um token secreto (POST /api/viewer/closed),
    // para o computador do usuário encerrar a sessão na hora em vez de esperar o timeout da conexão.
    private const string CloseTokenKey = "ViewerCloseToken";
    private const string CloseNotifiedKey = "ViewerCloseNotified";
    private static readonly ConcurrentDictionary<string, HubCallerContext> _closeTokens = new();

    // Conexões com sessão aceita, para o monitor de sessão parada.
    private static readonly ConcurrentDictionary<string, HubCallerContext> _activeViewers = new();
    internal const string IdleWarnedKey = "RemoteControlIdleWarned";

    /// <summary>Conexões com sessão ativa (usado pelo <see cref="RemoteControlIdleMonitor"/>).</summary>
    internal static IReadOnlyCollection<HubCallerContext> ActiveViewers => _activeViewers.Values.ToList();

    /// <summary>Sessão só de visualização (não conta para o encerramento por inatividade).</summary>
    internal static bool IsViewOnly(HubCallerContext context)
    {
        var viewOnly = context.Items.TryGetValue(nameof(SessionInfo), out var value) &&
            value is RemoteControlSession { ViewOnly: true } &&
            !ControlTaken(context);
        var noInput = context.Items.TryGetValue(PermissionsKey, out var perms) &&
            perms is RemoteControlPermissions { Input: false };
        return viewOnly || noInput;
    }

    /// <summary>Encerra a conexão do servidor (ex.: inatividade), avisando o computador e o histórico.</summary>
    internal static Task EndFromServer(HubCallerContext context, IHubContext<DesktopHub, IDesktopHubClient> desktopHub, IRemoteControlAuditService audit, string reason) =>
        EndViewerConnection(context, desktopHub, audit, reason);

    /// <summary>Token de uso único que permite encerrar esta conexão por sendBeacon ao fechar a página.</summary>
    public string GetCloseToken()
    {
        if (Context.Items.TryGetValue(CloseTokenKey, out var existing) && existing is string current)
        {
            return current;
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        Context.Items[CloseTokenKey] = token;
        _closeTokens[token] = Context;
        return token;
    }

    /// <summary>O viewer está saindo (aba fechada, navegação ou navegador encerrado).</summary>
    public Task ViewerClosing()
    {
        return EndViewerConnection(Context, _desktopHub, _audit, RemoteControlAuditService.BrowserClosed);
    }

    /// <summary>Encerra a conexão do viewer dono do token. Usado pelo endpoint de sendBeacon.</summary>
    public static async Task<bool> CloseByToken(string token, IHubContext<DesktopHub, IDesktopHubClient> desktopHub, IRemoteControlAuditService audit)
    {
        if (string.IsNullOrWhiteSpace(token) || !_closeTokens.TryRemove(token, out var context))
        {
            return false;
        }

        await EndViewerConnection(context, desktopHub, audit, RemoteControlAuditService.BrowserClosed);
        return true;
    }

    private static async Task EndViewerConnection(HubCallerContext context, IHubContext<DesktopHub, IDesktopHubClient> desktopHub, IRemoteControlAuditService audit, string reason)
    {
        if (context.Items.ContainsKey(CloseNotifiedKey))
        {
            return;
        }
        context.Items[CloseNotifiedKey] = true;
        _activeViewers.TryRemove(context.ConnectionId, out _);
        await audit.SessionEnded(context.ConnectionId, reason);

        if (context.Items.TryGetValue(nameof(SessionInfo), out var value) &&
            value is RemoteControlSession session)
        {
            session.ViewerList.Remove(context.ConnectionId);
            if (!string.IsNullOrWhiteSpace(session.DesktopConnectionId))
            {
                await desktopHub.Clients
                    .Client(session.DesktopConnectionId)
                    .ViewerDisconnected(context.ConnectionId);
            }
        }

        context.Abort();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        _activeViewers.TryRemove(Context.ConnectionId, out _);
        await _audit.SessionEnded(
            Context.ConnectionId,
            exception is null ? RemoteControlAuditService.EndedByTechnician : RemoteControlAuditService.ConnectionLost);

        if (Context.Items.TryGetValue(CloseTokenKey, out var token) && token is string closeToken)
        {
            _closeTokens.TryRemove(closeToken, out _);
        }

        if (Context.Items.ContainsKey(CloseNotifiedKey))
        {
            await base.OnDisconnectedAsync(exception);
            return;
        }

        if (!string.IsNullOrWhiteSpace(SessionInfo.DesktopConnectionId))
        {
            await _desktopHub.Clients
                .Client(SessionInfo.DesktopConnectionId)
                .ViewerDisconnected(Context.ConnectionId);
        }

        SessionInfo.ViewerList.Remove(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    public Task SendDtoToClient(byte[] dtoWrapper)
    {
        // Só depois de a sessão ser aceita (pedido de acesso respondido) e para quem está nela.
        if (string.IsNullOrWhiteSpace(SessionInfo.DesktopConnectionId) ||
            !IsSessionActive ||
            !SessionInfo.ViewerList.Contains(Context.ConnectionId) ||
            dtoWrapper is null || dtoWrapper.Length > 1_000_000)
        {
            return Task.CompletedTask;
        }

        DtoType dtoType;
        try
        {
            dtoType = MessagePack.MessagePackSerializer.Deserialize<DtoWrapper>(dtoWrapper).DtoType;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Invalid DTO from viewer {connectionId}.", Context.ConnectionId);
            return Task.CompletedTask;
        }

        if (!IsDtoAllowed(dtoType, Permissions, ViewOnlyNow))
        {
            return Task.CompletedTask;
        }

        // Tela preta proibida pelo grupo do computador.
        if (dtoType == DtoType.TogglePrivacyScreen &&
            RemoteControlPolicy.NormalizePrivacy(SessionInfo.PrivacyScreen) == PrivacyScreenModes.Deny)
        {
            return Task.CompletedTask;
        }

        if (IsInputDto(dtoType))
        {
            Context.Items[LastInputKey] = DateTimeOffset.Now;
            Context.Items.Remove(IdleWarnedKey);
        }

        return _desktopHub.Clients
            .Client(SessionInfo.DesktopConnectionId)
            .SendDtoToClient(dtoWrapper, Context.ConnectionId);
    }
    public async Task<Result> SendScreenCastRequestToDevice(string sessionId, string accessKey, string requesterName)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return Result.Fail("Informe o ID da sessão.");
        }

        // Throttle session ID/access key guessing (tracked per client IP).
        if (GetFailedSessionAttempts() >= MaxFailedSessionAttempts)
        {
            _logger.LogWarning(
                "Too many failed remote control session attempts.  Connection: {connectionId}.  IP: {ip}",
                Context.ConnectionId,
                ClientIp);
            return Result.Fail("Muitas tentativas inválidas. Tente novamente mais tarde.");
        }

        if (!_desktopSessionCache.TryGetValue(sessionId, out var session))
        {
            RegisterFailedSessionAttempt();
            return Result.Fail("ID de sessão não encontrado.");
        }

        // Filtros MVC (como o ViewerAuthorizationFilter) não valem para hubs SignalR,
        // então a exigência de login do controle remoto é aplicada aqui também.
        // Sessões autônomas já são protegidas pela chave de acesso aleatória.
        if (session.Mode != RemoteControlMode.Unattended &&
            Context.User?.Identity?.IsAuthenticated != true)
        {
            return Result.Fail("Você precisa estar logado para conectar a uma sessão.");
        }

        if (session.Mode == RemoteControlMode.Unattended &&
            !FixedTimeEquals(accessKey, session.AccessKey))
        {
            RegisterFailedSessionAttempt();
            _logger.LogError("Access key does not match for unattended session.  " +
                "Session ID: {sessionId}.  " +
                "Requester Name: {requesterName}.  " +
                "Requester Connection ID: {connectionId}",
                sessionId,
                requesterName,
                Context.ConnectionId);
            return Result.Fail("Falha de autorização.");
        }

        SessionInfo = session;
        SessionInfo.ViewerList.Add(Context.ConnectionId);
        Context.Items[LastInputKey] = DateTimeOffset.Now;

        // Sessão aberta pelo painel: vale o perfil de quem abriu. Sessão assistida (ID de 9 dígitos):
        // vale o perfil de quem está conectando, se estiver logado.
        if (session.Mode == RemoteControlMode.Unattended)
        {
            Context.Items[PermissionsKey] = session.Permissions;
        }
        else if (Context.User?.Identity?.IsAuthenticated == true &&
                 await _dataService.GetUserByName($"{Context.User.Identity.Name}") is { IsSuccess: true } viewerUser)
        {
            Context.Items[PermissionsKey] = _accessProfiles.GetRemoteControlPermissions(viewerUser.Value);
        }
        SessionInfo.StreamId = Guid.NewGuid();
        RequesterDisplayName = requesterName;

        if (Context.User?.Identity?.IsAuthenticated == true)
        {
            SessionInfo.RequesterUserName = Context.User.Identity.Name ?? string.Empty;
        }

        var logMessage = $"Remote control session requested.  " +
                            $"Login ID (if logged in): {Context.User?.Identity?.Name}.  " +
                            $"Machine Name: {SessionInfo.MachineName}.  " +
                            $"Stream ID: {SessionInfo.StreamId}.  " +
                            $"Requester Name (if specified): {RequesterDisplayName}.  " +
                            $"Connection ID: {Context.ConnectionId}. User ID: {Context.UserIdentifier}.  " +
                            $"Screen Caster Connection ID: {SessionInfo.DesktopConnectionId}.  " +
                            $"Mode: {SessionInfo.Mode}.  " +
                            $"Requester IP Address: {Context.GetHttpContext()?.Connection?.RemoteIpAddress}";

        _logger.LogInformation("{msg}", logMessage);

        if (SessionInfo.Mode == RemoteControlMode.Unattended)
        {
            if (SessionInfo.RequireConsent)
            {
                var request = new RemoteControlAccessRequest(
                    Context.ConnectionId,
                    RequesterDisplayName,
                    SessionInfo.OrganizationName,
                    SessionInfo.ConsentAutoAcceptSeconds);

                Shared.Enums.PromptForAccessResult result;
                try
                {
                    result = await _desktopHub.Clients
                        .Client(SessionInfo.DesktopConnectionId)
                        .PromptForAccess(request, Context.ConnectionAborted);
                }
                catch (OperationCanceledException) when (Context.ConnectionAborted.IsCancellationRequested)
                {
                    result = Shared.Enums.PromptForAccessResult.Canceled;
                }

                // O técnico fechou a janela enquanto o usuário decidia: não abre a sessão para ninguém.
                if (Context.ConnectionAborted.IsCancellationRequested)
                {
                    SessionInfo.ViewerList.Remove(Context.ConnectionId);
                    _logger.LogInformation(
                        "Viewer {connectionId} left before the user answered the access prompt on {machineName}. Result: {result}.",
                        Context.ConnectionId,
                        SessionInfo.MachineName,
                        result);
                    await _desktopHub.Clients
                        .Client(SessionInfo.DesktopConnectionId)
                        .ViewerDisconnected(Context.ConnectionId);
                    return Result.Fail("A janela de conexão foi fechada.");
                }

                if (result != Shared.Enums.PromptForAccessResult.Accepted)
                {
                    SessionInfo.ViewerList.Remove(Context.ConnectionId);
                    return Result.Fail(result switch
                    {
                        Shared.Enums.PromptForAccessResult.Denied => "O usuário recusou o acesso.",
                        Shared.Enums.PromptForAccessResult.TimedOut => "O usuário não respondeu ao pedido de acesso.",
                        _ => "Não foi possível pedir o acesso ao usuário."
                    });
                }
            }

            SessionInfo.RequireConsent = false;

            // Reconexão (reinício, troca de sessão do Windows) não abre outro registro nem repete o aviso.
            if (await _audit.SessionStarted(Context.ConnectionId, SessionInfo, RequesterDisplayName, ClientIp))
            {
                _ = _notifier.NotifySessionStarted(SessionInfo, RequesterDisplayName, ClientIp);
            }
            _activeViewers[Context.ConnectionId] = Context;

            await _desktopHub.Clients
                .Client(SessionInfo.DesktopConnectionId)
                .GetScreenCast(
                    Context.ConnectionId,
                    RequesterDisplayName,
                    SessionInfo.NotifyUserOnStart,
                    SessionInfo.StreamId);
        }
        else
        {
            SessionInfo.Mode = RemoteControlMode.Attended;
            if (await _audit.SessionStarted(Context.ConnectionId, SessionInfo, RequesterDisplayName, ClientIp))
            {
                _ = _notifier.NotifySessionStarted(SessionInfo, RequesterDisplayName, ClientIp);
            }
            _activeViewers[Context.ConnectionId] = Context;
            await _desktopHub.Clients
                .Client(SessionInfo.DesktopConnectionId)
                .RequestScreenCast(
                    Context.ConnectionId,
                    RequesterDisplayName,
                    SessionInfo.NotifyUserOnStart,
                    SessionInfo.StreamId);
        }

        return Result.Ok();
    }

    private static bool FixedTimeEquals(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
        {
            return false;
        }
        return CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(a),
            System.Text.Encoding.UTF8.GetBytes(b));
    }

    public async Task StoreSessionRecording(IAsyncEnumerable<byte[]> webmStream)
    {
        // O hub aceita conexão sem login (sessão autônoma usa chave): só grava de quem está numa sessão aceita.
        if (!IsSessionActive)
        {
            _logger.LogWarning("Recording rejected: no active session. Viewer: {connectionId}.", Context.ConnectionId);
            return;
        }

        var settings = await _dataService.GetSettings();
        if (!settings.EnableRemoteControlRecording && !SessionInfo.RecordSession)
        {
            _logger.LogWarning("Recording rejected: not enabled for this session. Viewer: {connectionId}.", Context.ConnectionId);
            return;
        }

        var logId = _audit.GetOpenLogId(Context.ConnectionId);
        try
        {
            await _sessionRecordingSink.SinkWebmStream(
                webmStream,
                SessionInfo,
                logId is null ? null : file => _audit.Update(logId, recordingFile: file));
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Session recording stopped for stream {streamId}.", SessionInfo.StreamId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while storing session recording for stream {streamId}.", SessionInfo.StreamId);
        }
    }

}
