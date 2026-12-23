using Monitaris.Server.Services;
using Monitaris.Shared.Helpers;
using Bitbound.SimpleMessenger;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.SignalR;
using Monitaris.Server.Models;
using Monitaris.Server.Enums;
using Monitaris.Server.Models.Messages;
using Monitaris.Shared.Models;
using Monitaris.Shared.Models.Dtos;
using Monitaris.Server.Services.Stores;
using Monitaris.Shared;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Enums;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Utilities;
using System.Collections.Concurrent;

namespace Monitaris.Server.Hubs;

public interface ICircuitConnection
{
    string ConnectionId { get; }

    MonitarisUser User { get; }

    Task DeleteRemoteLogs(string deviceId);

    Task ExecuteCommandOnAgent(ScriptingShell shell, string command, string[] deviceIDs);

    Task GetPowerShellCompletions(string inputText, int currentIndex, CompletionIntent intent, bool? forward);

    Task GetRemoteLogs(string deviceId);

    /// <summary>Manda os agentes se reinstalarem agora com a versão deste servidor. Devolve quantos estavam online.</summary>
    Task<int> UpdateAgents(string[] deviceIDs);

    Task<Result<RemoteControlSession>> RemoteControl(string deviceID, bool viewOnly);

    Task RemoveDevices(string[] deviceIDs);

    Task RunScript(IEnumerable<string> deviceIds, Guid savedScriptId, int scriptRunId, ScriptInputType scriptInputType);

    Task SendChat(string message, string deviceId, bool isDisconnecting = false);

    /// <summary>Chat avulso completo: anexos já guardados no servidor (FileId), "typing" e "read".</summary>
    Task<bool> SendChat(string deviceId, string message, IReadOnlyList<ChatAttachmentDto> attachments, string kind = ChatKinds.Message, string? messageId = null);

    /// <summary>
    /// Manda o agente baixar arquivos já enviados ao servidor e salvar no destino escolhido.
    /// O agente responde com <see cref="FileTransferResultMessage"/>.
    /// </summary>
    Task<Result> SendFilesToDevice(string deviceId, string transferId, string[] fileIds, string destination);

    Task TriggerHeartbeat(string deviceId);

    /// <summary>Pede ao agente uma nova coleta de inventário.</summary>
    Task<bool> RequestInventory(string deviceId);

    /// <summary>Inicia os testes da aba Diagnóstico. Retorna o ID da execução.</summary>
    Task<Result<string>> RunDiagnostics(string deviceId, IReadOnlyCollection<string> tests);

    /// <summary>Executa um reparo da lista fechada <c>DiagnosticRepairs</c> no dispositivo.</summary>
    Task<Result<string>> RunRepair(string deviceId, string repairId, string? target);

    /// <summary>Cancela o diagnóstico ou reparo em andamento no dispositivo.</summary>
    Task<Result> CancelDiagnostics(string deviceId);

    /// <summary>Reinicia ou desliga os dispositivos online (<see cref="PowerActionNames.Restart"/> ou <see cref="PowerActionNames.Shutdown"/>). Devolve quantos receberam o comando.</summary>
    Task<Result<int>> PowerAction(string[] deviceIds, string action, int delaySeconds);

    /// <summary>Eventos do Windows (ou journal do Linux) de um dispositivo online, para a aba Eventos.</summary>
    Task<Result<DeviceEventResult>> GetEventLog(string deviceId, DeviceEventQuery query);

    Task<Result<DeviceProcessList>> GetProcesses(string deviceId);
    Task<Result<DeviceCommandResult>> KillProcess(string deviceId, int processId, string expectedName, bool entireTree);
    Task<Result<DeviceServiceList>> GetServices(string deviceId);
    Task<Result<DeviceCommandResult>> ControlService(string deviceId, string serviceName, string action);
    Task<Result<DeviceCommandResult>> SetServiceStartup(string deviceId, string serviceName, string startupType);

    /// <summary>Aba Arquivos: conteúdo de uma pasta (vazio = só os locais).</summary>
    Task<Result<Monitaris.Server.Services.Location.LocationOutcome>> LocateDevice(string deviceId, bool enableService);
    Task<Result<DeviceCommandResult>> LockDevice(string deviceId);
    Task<Result<DeviceCommandResult>> SetLostMode(string deviceId, LostModeRequest request);
    Task<Result<DeviceAccountsInfo>> GetAccounts(string deviceId);
    Task<Result<DeviceCommandResult>> EditAccount(string deviceId, DeviceAccountEdit edit);
    Task<Result<DeviceRegistryListing>> GetRegistryKey(string deviceId, string path);
    Task<Result<DeviceRegistrySearchResult>> SearchRegistry(string deviceId, string path, string text, bool searchData);
    Task<Result<DeviceCommandResult>> EditRegistry(string deviceId, DeviceRegistryEdit edit);
    Task<Result<DeviceRegistryExport>> ExportRegistry(string deviceId, string path);
    Task<Result<DeviceDirectoryListing>> ListDirectory(string deviceId, string path);
    Task<Result<DeviceCommandResult>> CreateFolder(string deviceId, string parentPath, string name);
    Task<Result<DeviceCommandResult>> RenamePath(string deviceId, string path, string newName);
    Task<Result<DeviceCommandResult>> DeletePaths(string deviceId, IReadOnlyCollection<string> paths);

    /// <summary>O agente envia o arquivo (ou a pasta em .zip) ao servidor; devolve o ID para baixar.</summary>
    Task<Result<DeviceFileDownload>> PrepareDownload(string deviceId, string path);

    Task UninstallAgents(string[] deviceIDs);
    Task UpdateTags(string deviceID, string tags);

    /// <summary>
    /// Sends a Wake-On-LAN request for the specified device to its peer devices.
    /// Peer devices are those in the same group or the same public IP.
    /// </summary>
    /// <param name="device"></param>
    Task<Result> WakeDevice(Device device);

    /// <summary>
    /// Sends a Wake-On-LAN request for the specified device to its peer devices.
    /// Peer devices are those in the same group or the same public IP.
    /// </summary>
    /// <param name="devices"></param>
    Task<Result> WakeDevices(Device[] devices);
}

public class CircuitConnection : CircuitHandler, ICircuitConnection
{
    private readonly IHubContext<AgentHub, IAgentHubClient> _agentHubContext;
    private readonly IDataService _dataService;
    private readonly ISelectedCardsStore _cardStore;
    private readonly IAuthService _authService;
    private readonly ICircuitManager _circuitManager;
    private readonly IExpiringTokenService _expiringTokenService;
    private readonly ILogger<CircuitConnection> _logger;
    private readonly IAgentHubSessionCache _agentSessionCache;
    private readonly IMessenger _messenger;
    private readonly IToastService _toastService;
    private readonly IAccessProfileService _accessProfiles;
    private readonly IRemoteControlLauncher _launcher;
    private readonly IAgentUpdater _agentUpdater;
    private readonly IAgentScriptRunner _scriptRunner;
    private MonitarisUser? _user;

    private readonly Monitaris.Server.Services.Location.ILocationService? _locationService;
    private readonly Monitaris.Server.Services.Audit.IAuditLog? _auditLog;

    private readonly IUninstallQueue? _uninstallQueue;

    public CircuitConnection(
        IAuthService authService,
        IDataService dataService,
        ISelectedCardsStore cardStore,
        IHubContext<AgentHub, IAgentHubClient> agentHubContext,
        ICircuitManager circuitManager,
        IToastService toastService,
        IExpiringTokenService expiringTokenService,
        IAgentHubSessionCache agentSessionCache,
        IMessenger messenger,
        IAccessProfileService accessProfiles,
        IRemoteControlLauncher launcher,
        IAgentUpdater agentUpdater,
        IAgentScriptRunner scriptRunner,
        ILogger<CircuitConnection> logger,
        Monitaris.Server.Services.Location.ILocationService? locationService = null,
        Monitaris.Server.Services.Audit.IAuditLog? auditLog = null,
        IUninstallQueue? uninstallQueue = null)
    {
        _uninstallQueue = uninstallQueue;
        _locationService = locationService;
        _auditLog = auditLog;
        _scriptRunner = scriptRunner;
        _launcher = launcher;
        _agentUpdater = agentUpdater;
        _accessProfiles = accessProfiles;
        _dataService = dataService;
        _agentHubContext = agentHubContext;
        _cardStore = cardStore;
        _authService = authService;
        _circuitManager = circuitManager;
        _toastService = toastService;
        _expiringTokenService = expiringTokenService;
        _agentSessionCache = agentSessionCache;
        _messenger = messenger;
        _logger = logger;
    }

    public string ConnectionId { get; } = Guid.NewGuid().ToString();

    public MonitarisUser User
    {
        get => _user ?? throw new InvalidOperationException("User is not set.");
        internal set => _user = value;
    }

    /// <summary>
    /// Gerenciar dispositivos ou reparos (abas Eventos, Processos e Serviços). Confere as duas de uma vez:
    /// HasPermission avisaria "sem permissão" pela primeira mesmo quando a segunda libera.
    /// </summary>
    private bool CanManageOrRepair()
    {
        var permissions = _accessProfiles.GetPermissions(_user);
        return permissions.ManageDevices || permissions.Repairs;
    }

    private bool HasPermission(AccessPermission permission)
    {
        var permissions = _accessProfiles.GetPermissions(_user);
        var (allowed, label) = permission switch
        {
            AccessPermission.RemoteControl => (permissions.RemoteControl, "acesso remoto e chat"),
            AccessPermission.Scripts => (permissions.Scripts, "executar scripts e comandos"),
            AccessPermission.ManageDevices => (permissions.ManageDevices, "gerenciar dispositivos"),
            AccessPermission.Repairs => (permissions.Repairs, "executar reparos"),
            _ => (false, "esta ação")
        };

        if (!allowed)
        {
            _logger.LogWarning(
                "Action blocked by access profile. User: {userName}. Profile: {profile}. Permission: {permission}.",
                _user?.UserName,
                permissions.ProfileName,
                permission);

            _toastService.ShowToast2(
                $"Seu perfil{(string.IsNullOrWhiteSpace(permissions.ProfileName) ? "" : $" ({permissions.ProfileName})")} não permite {label}.",
                ToastType.Warning);
        }

        return allowed;
    }

    public Task DeleteRemoteLogs(string deviceId)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return Task.CompletedTask;
        }

        var (canAccess, key) = CanAccessDevice(deviceId);
        if (!canAccess)
        {
            _toastService.ShowToast("Acesso negado.", classString: "bg-warning");
            return Task.CompletedTask;
        }

        _logger.LogInformation("Delete logs command sent.  Device: {deviceId}.  User: {username}",
            deviceId,
            User?.UserName);

        return _agentHubContext.Clients.Client(key).DeleteLogs();
    }

    public async Task ExecuteCommandOnAgent(ScriptingShell shell, string command, string[] deviceIDs)
    {
        if (!HasPermission(AccessPermission.Scripts))
        {
            return;
        }

        deviceIDs = _dataService.FilterDeviceIdsByUserPermission(deviceIDs, User);
        var connections = GetActiveConnectionsForUserOrg(deviceIDs);

        _logger.LogInformation("Command executed by {username}.  Shell: {shell}.  Command: {command}.  Devices: {deviceIds}",
              User.UserName,
              shell,
              command,
              string.Join(", ", deviceIDs));

        var authTokenForUploadingResults = _expiringTokenService.GetToken(Time.Now.AddMinutes(5), deviceIDs);

        await _agentHubContext.Clients.Clients(connections).ExecuteCommand(
            shell,
            command,
            authTokenForUploadingResults,
            $"{User.UserName}",
            ConnectionId);
    }

    public Task GetPowerShellCompletions(string inputText, int currentIndex, CompletionIntent intent, bool? forward)
    {
        if (!HasPermission(AccessPermission.Scripts))
        {
            return Task.CompletedTask;
        }

        var device = _cardStore.SelectedDevices.FirstOrDefault();
        if (device is null)
        {
            return Task.CompletedTask;
        }

        var (canAccess, key) = CanAccessDevice(device);
        if (!canAccess)
        {
            return Task.CompletedTask;
        }

        return _agentHubContext.Clients.Client(key).GetPowerShellCompletions(
            inputText,
            currentIndex,
            intent,
            forward,
            ConnectionId);
    }

    public Task GetRemoteLogs(string deviceId)
    {
        var (canAccess, key) = CanAccessDevice(deviceId);
        if (!canAccess)
        {
            _toastService.ShowToast("Acesso negado.", classString: "bg-warning");
            return Task.CompletedTask;
        }

        return _agentHubContext.Clients.Client(key).GetLogs(ConnectionId);
    }

    public override async Task OnCircuitClosedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(ConnectionId))
        {
            _circuitManager.TryRemoveConnection(ConnectionId, out _);
        }
        await base.OnCircuitClosedAsync(circuit, cancellationToken);
    }

    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        if (await _authService.IsAuthenticated())
        {
            var userResult = await _authService.GetUser();
            if (!userResult.IsSuccess)
            {
                _toastService.ShowToast2("Falha de autorização.", Enums.ToastType.Error);
                return;
            }
            User = userResult.Value;
            _circuitManager.TryAddConnection(ConnectionId, this);
        }
        await base.OnCircuitOpenedAsync(circuit, cancellationToken);
    }

    public async Task<int> UpdateAgents(string[] deviceIDs)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return 0;
        }

        deviceIDs = _dataService.FilterDeviceIdsByUserPermission(deviceIDs, User);
        var sameOrg = deviceIDs
            .Where(id => _agentSessionCache.TryGetByDeviceId(id, out var device) && device.OrganizationID == User.OrganizationID);
        return await _agentUpdater.UpdateNow(sameOrg);
    }

    public async Task<Result<RemoteControlSession>> RemoteControl(string deviceId, bool viewOnly)
    {
        var result = await _launcher.Launch(User, deviceId, viewOnly, ConnectionId);
        if (!result.IsSuccess)
        {
            await _messenger.Send(
                new DisplayNotificationMessage(result.Reason, result.Reason, "bg-warning"),
                ConnectionId);
        }
        return result;
    }

    public Task RemoveDevices(string[] deviceIDs)
    {
        if (!HasPermission(AccessPermission.ManageDevices) || User?.IsAdministrator != true)
        {
            return Task.CompletedTask;
        }

        if (User is not null)
        {
            var filterDevices = _dataService.FilterDeviceIdsByUserPermission(deviceIDs, User);
            _dataService.RemoveDevices(filterDevices);
        }

        return Task.CompletedTask;
    }

    public async Task RunScript(
        IEnumerable<string> deviceIds,
        Guid savedScriptId,
        int scriptRunId,
        ScriptInputType scriptInputType)
    {
        if (!HasPermission(AccessPermission.Scripts))
        {
            return;
        }

        // Script de outra organização não sai daqui (o agente também não conseguiria baixá-lo).
        if (await _dataService.GetSavedScript(savedScriptId) is not { IsSuccess: true } script ||
            script.Value.OrganizationID != User.OrganizationID)
        {
            return;
        }

        var allowed = _dataService.FilterDeviceIdsByUserPermission(deviceIds.ToArray(), User);
        await _scriptRunner.Send(allowed, savedScriptId, scriptRunId, scriptInputType, $"{User.UserName}");
    }

    public async Task<bool> SendChat(string deviceId, string message, IReadOnlyList<ChatAttachmentDto> attachments, string kind = ChatKinds.Message, string? messageId = null)
    {
        if (!HasPermission(AccessPermission.RemoteControl) ||
            !_dataService.DoesUserHaveAccessToDevice(deviceId, User) ||
            !_agentSessionCache.TryGetByDeviceId(deviceId, out var device) ||
            !_agentSessionCache.TryGetConnectionId(deviceId, out var connectionId) ||
            device.OrganizationID != User.OrganizationID)
        {
            return false;
        }

        if (!_agentSessionCache.HasCapability(deviceId, AgentCapabilities.Chat2))
        {
            // Agente antigo: só texto (os anexos viram uma linha com o nome).
            if (kind != ChatKinds.Message)
            {
                return true;
            }
            var names = attachments.Count > 0 ? $"\n[anexos: {string.Join(", ", attachments.Select(x => x.FileName))} - atualize o agente para receber]" : string.Empty;
            await SendChat($"{message}{names}".Trim(), deviceId);
            return true;
        }

        var orgResult = await _dataService.GetOrganizationNameByUserName($"{User.UserName}");
        var chat = new ChatMessage(User.UserOptions?.DisplayName ?? $"{User.UserName}", message)
        {
            Kind = kind,
            Attachments = attachments.ToList(),
            // Para o app do usuário baixar os anexos e enviar os dele pelo servidor.
            FileToken = _expiringTokenService.GetToken(Time.Now.AddHours(12), [deviceId])
        };
        if (messageId is not null)
        {
            if (kind == ChatKinds.Read)
            {
                chat.Message = messageId;
            }
            else
            {
                chat.Id = messageId;
            }
        }

        await _agentHubContext.Clients.Client(connectionId).SendChatMessageV2(
            chat,
            orgResult.IsSuccess ? orgResult.Value : string.Empty,
            User.OrganizationID,
            ConnectionId);
        return true;
    }

    public async Task SendChat(string message, string deviceId, bool isDisconnecting = false)
    {
        if (!HasPermission(AccessPermission.RemoteControl))
        {
            return;
        }

        if (!_dataService.DoesUserHaveAccessToDevice(deviceId, User))
        {
            return;
        }

        if (!_agentSessionCache.TryGetByDeviceId(deviceId, out var device) ||
            !_agentSessionCache.TryGetConnectionId(deviceId, out var connectionId))
        {
            _toastService.ShowToast("Dispositivo não encontrado.");
            return;
        }

        if (device.OrganizationID != User.OrganizationID)
        {
            _toastService.ShowToast("Não autorizado.");
            return;
        }

        var orgResult = await _dataService.GetOrganizationNameByUserName($"{User.UserName}");
        if (!orgResult.IsSuccess)
        {
            _toastService.ShowToast2("Organização não encontrada.", Enums.ToastType.Warning);
            return;
        }

        await _agentHubContext.Clients.Client(connectionId).SendChatMessage(
            User.UserOptions?.DisplayName ?? $"{User.UserName}",
            message,
            orgResult.Value,
            User.OrganizationID,
            isDisconnecting,
            ConnectionId);
    }

    public async Task<Result> SendFilesToDevice(string deviceId, string transferId, string[] fileIds, string destination)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return Result.Fail("Você não tem permissão para enviar arquivos.");
        }

        if (fileIds.Length == 0 || fileIds.Length > 20)
        {
            return Result.Fail("Envie de 1 a 20 arquivos por vez.");
        }

        if (!_dataService.DoesUserHaveAccessToDevice(deviceId, User))
        {
            _logger.LogWarning("User {username} does not have access to device ID {deviceId} and attempted file upload.",
                User.UserName,
                deviceId);
            return Result.Fail("Dispositivo não encontrado.");
        }

        var deviceResult = await _dataService.GetDevice(deviceId);
        if (!deviceResult.IsSuccess)
        {
            return Result.Fail("Dispositivo não encontrado.");
        }

        var isWindows = deviceResult.Value.Platform?.Contains("Windows", StringComparison.OrdinalIgnoreCase) == true;
        if (!FileTransferDestinations.TryParse(destination, isWindows, out _, out _, out var error))
        {
            return Result.Fail(error);
        }

        if (!_agentSessionCache.TryGetConnectionId(deviceId, out var connectionId))
        {
            return Result.Fail("O dispositivo está offline.");
        }

        var authToken = _expiringTokenService.GetToken(Time.Now.AddMinutes(5), [deviceId]);

        _logger.LogInformation(
            "User {username} sent {count} file(s) to device {deviceId} ({destination}).",
            User.UserName,
            fileIds.Length,
            deviceId,
            destination);

        await _agentHubContext.Clients
            .Client(connectionId)
            .ReceiveFiles(
                transferId,
                fileIds,
                ConnectionId,
                authToken,
                destination);

        return Result.Ok();
    }

    public async Task TriggerHeartbeat(string deviceId)
    {
        var (canAccess, connectionId) = CanAccessDevice(deviceId);

        if (!canAccess)
        {
            return;
        }

        await _agentHubContext.Clients.Client(connectionId).TriggerHeartbeat();
    }

    public async Task<bool> RequestInventory(string deviceId)
    {
        var (canAccess, connectionId) = CanAccessDevice(deviceId);

        if (!canAccess)
        {
            return false;
        }

        await _agentHubContext.Clients.Client(connectionId).RequestInventory();
        return true;
    }

    public async Task<Result<string>> RunDiagnostics(string deviceId, IReadOnlyCollection<string> tests)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return Result.Fail<string>("Seu perfil não permite executar diagnósticos.");
        }

        var validTests = tests
            .Where(x => Monitaris.Shared.Models.Diagnostics.DiagnosticTests.Get(x) is not null)
            .Distinct()
            .ToArray();
        if (validTests.Length == 0)
        {
            return Result.Fail<string>("Escolha ao menos um teste.");
        }

        var (canAccess, connectionId) = CanAccessDevice(deviceId);
        if (!canAccess)
        {
            return Result.Fail<string>("Dispositivo offline ou sem acesso.");
        }

        if (await _dataService.GetActiveDiagnosticRun(deviceId) is { } active)
        {
            return Result.Fail<string>(ActiveRunMessage(active));
        }

        var run = await _dataService.CreateDiagnosticRun(deviceId, User?.UserName, validTests);

        _logger.LogInformation(
            "Diagnostics requested. Device: {deviceId}. Tests: {tests}. User: {username}",
            deviceId,
            string.Join(',', validTests),
            User?.UserName);

        await _agentHubContext.Clients.Client(connectionId).RunDiagnostics(run.ID, validTests);
        return Result.Ok(run.ID);
    }

    public async Task<Result<string>> RunRepair(string deviceId, string repairId, string? target)
    {
        if (!HasPermission(AccessPermission.Repairs))
        {
            return Result.Fail<string>("Seu perfil não permite executar reparos.");
        }

        var repair = Monitaris.Shared.Models.Diagnostics.DiagnosticRepairs.Get(repairId);
        if (repair is null)
        {
            return Result.Fail<string>("Reparo desconhecido.");
        }

        var normalizedTarget = Monitaris.Shared.Models.Diagnostics.DiagnosticRepairs.NormalizeTarget(repair, target);
        if (normalizedTarget is null)
        {
            return Result.Fail<string>("Alvo do reparo inválido.");
        }

        var (canAccess, connectionId) = CanAccessDevice(deviceId);
        if (!canAccess || !_agentSessionCache.TryGetByDeviceId(deviceId, out var device))
        {
            return Result.Fail<string>("Dispositivo offline ou sem acesso.");
        }

        if (!Monitaris.Shared.Models.Diagnostics.DiagnosticRepairs.IsAvailable(repair, device.Platform))
        {
            return Result.Fail<string>("Este reparo não está disponível para o sistema do dispositivo.");
        }

        if (await _dataService.GetActiveDiagnosticRun(deviceId) is { } active)
        {
            return Result.Fail<string>(ActiveRunMessage(active));
        }

        var run = await _dataService.CreateDiagnosticRun(
            deviceId,
            User?.UserName,
            [Monitaris.Shared.Models.Diagnostics.DiagnosticRepairs.ToTestId(repair.Id)]);

        _logger.LogInformation(
            "Repair requested. Device: {deviceId} ({deviceName}). Repair: {repair}. Target: {target}. User: {username}",
            deviceId,
            device.DeviceName,
            repair.Id,
            normalizedTarget,
            User?.UserName);

        await _agentHubContext.Clients.Client(connectionId).RunRepair(run.ID, repair.Id, normalizedTarget);
        return Result.Ok(run.ID);
    }

    public async Task<Result<int>> PowerAction(string[] deviceIds, string action, int delaySeconds)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return Result.Fail<int>("Seu perfil não permite reiniciar ou desligar computadores.");
        }

        if (action is not (PowerActionNames.Restart or PowerActionNames.Shutdown))
        {
            return Result.Fail<int>("Ação inválida.");
        }

        delaySeconds = Math.Clamp(delaySeconds, 0, 3600);
        var allowed = _dataService.FilterDeviceIdsByUserPermission(deviceIds, User);
        var sent = new List<string>();
        foreach (var deviceId in allowed)
        {
            if (_agentSessionCache.TryGetConnectionId(deviceId, out var connectionId))
            {
                await _agentHubContext.Clients.Client(connectionId).PowerAction(action, delaySeconds);
                sent.Add(deviceId);
            }
        }

        _logger.LogInformation(
            "Power action {action} (delay {delay}s) sent to {count} device(s): {devices}. User: {username}",
            action,
            delaySeconds,
            sent.Count,
            string.Join(", ", sent),
            User?.UserName);

        return Result.Ok(sent.Count);
    }

    public async Task<Result<DeviceEventResult>> GetEventLog(string deviceId, DeviceEventQuery query)
    {
        if (!CanManageOrRepair())
        {
            return Result.Fail<DeviceEventResult>("Seu perfil não permite ver os eventos do computador.");
        }

        var (canAccess, connectionId) = CanAccessDevice(deviceId);
        if (!canAccess)
        {
            return Result.Fail<DeviceEventResult>("Dispositivo offline ou sem acesso.");
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var result = await _agentHubContext.Clients.Client(connectionId).GetEventLog(query.Normalize(), cts.Token);
            return Result.Ok(result ?? new DeviceEventResult { Error = "O agente não respondeu." });
        }
        catch (OperationCanceledException)
        {
            return Result.Fail<DeviceEventResult>("O computador demorou demais para responder. Diminua o período ou use a busca.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while reading the event log of device {deviceId}.", deviceId);
            return Result.Fail<DeviceEventResult>("Não foi possível ler os eventos. O agente pode estar numa versão antiga: atualize-o.");
        }
    }

    public Task<Result<DeviceProcessList>> GetProcesses(string deviceId) =>
        CallSystemTool(deviceId, TimeSpan.FromSeconds(60), (agent, ct) => agent.GetProcesses(1000, ct));

    public async Task<Result<DeviceCommandResult>> KillProcess(string deviceId, int processId, string expectedName, bool entireTree)
    {
        var result = await CallSystemTool(deviceId, TimeSpan.FromSeconds(30),
            (agent, ct) => agent.KillProcess(processId, expectedName, entireTree, ct));
        LogSystemToolAction(deviceId, $"kill process {expectedName} ({processId}){(entireTree ? " and children" : "")}", result);
        return result;
    }

    public Task<Result<DeviceServiceList>> GetServices(string deviceId) =>
        CallSystemTool(deviceId, TimeSpan.FromSeconds(60), (agent, ct) => agent.GetServices(ct));

    public async Task<Result<DeviceCommandResult>> ControlService(string deviceId, string serviceName, string action)
    {
        if (!ServiceActions.IsKnown(action))
        {
            return Result.Fail<DeviceCommandResult>("Ação desconhecida.");
        }

        var result = await CallSystemTool(deviceId, TimeSpan.FromSeconds(90),
            (agent, ct) => agent.ControlService(serviceName, action, ct));
        LogSystemToolAction(deviceId, $"{action} service {serviceName}", result);
        return result;
    }

    public async Task<Result<DeviceCommandResult>> SetServiceStartup(string deviceId, string serviceName, string startupType)
    {
        var result = await CallSystemTool(deviceId, TimeSpan.FromSeconds(60),
            (agent, ct) => agent.SetServiceStartup(serviceName, startupType, ct));
        LogSystemToolAction(deviceId, $"set service {serviceName} startup to {startupType}", result);
        return result;
    }

    public const int MaxDeleteItems = 200;

    public Task<Result<DeviceDirectoryListing>> ListDirectory(string deviceId, string path) =>
        CallFileTool(deviceId, TimeSpan.FromSeconds(60), (agent, ct) => agent.ListDirectory(path ?? string.Empty, ct));

    public async Task<Result<DeviceCommandResult>> CreateFolder(string deviceId, string parentPath, string name)
    {
        if (!FileManagerLimits.IsValidName(name, out var error))
        {
            return Result.Fail<DeviceCommandResult>(error);
        }
        if (string.IsNullOrWhiteSpace(parentPath))
        {
            return Result.Fail<DeviceCommandResult>("Abra uma pasta antes.");
        }

        var result = await CallFileTool(deviceId, TimeSpan.FromSeconds(30),
            (agent, ct) => agent.CreateFolder(parentPath, name.Trim(), ct));
        LogSystemToolAction(deviceId, $"create folder {name} in {parentPath}", result);
        return result;
    }

    public async Task<Result<DeviceCommandResult>> RenamePath(string deviceId, string path, string newName)
    {
        if (!FileManagerLimits.IsValidName(newName, out var error))
        {
            return Result.Fail<DeviceCommandResult>(error);
        }
        if (string.IsNullOrWhiteSpace(path))
        {
            return Result.Fail<DeviceCommandResult>("Nada selecionado.");
        }

        var result = await CallFileTool(deviceId, TimeSpan.FromSeconds(60),
            (agent, ct) => agent.RenamePath(path, newName.Trim(), ct));
        LogSystemToolAction(deviceId, $"rename {path} to {newName}", result);
        return result;
    }

    public async Task<Result<DeviceCommandResult>> DeletePaths(string deviceId, IReadOnlyCollection<string> paths)
    {
        var list = paths.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray();
        if (list.Length == 0)
        {
            return Result.Fail<DeviceCommandResult>("Nada selecionado.");
        }
        if (list.Length > MaxDeleteItems)
        {
            return Result.Fail<DeviceCommandResult>($"Exclua no máximo {MaxDeleteItems} itens por vez.");
        }

        var result = await CallFileTool(deviceId, TimeSpan.FromMinutes(5),
            (agent, ct) => agent.DeletePaths(list, ct));
        LogSystemToolAction(deviceId, $"delete {string.Join(", ", list)}", result);
        return result;
    }

    public async Task<Result<DeviceFileDownload>> PrepareDownload(string deviceId, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Result.Fail<DeviceFileDownload>("Nada selecionado.");
        }

        var token = _expiringTokenService.GetToken(Time.Now.AddMinutes(15), [deviceId]);
        var result = await CallFileTool(deviceId, TimeSpan.FromMinutes(12),
            (agent, ct) => agent.UploadPathToServer(path, token, ct));

        if (result.IsSuccess && result.Value.Success && !string.IsNullOrWhiteSpace(result.Value.FileId))
        {
            // O agente envia só com o token; o arquivo passa a ser da organização de quem pediu,
            // assim ninguém de outra organização consegue baixá-lo.
            await _dataService.ClaimSharedFiles([result.Value.FileId], User.OrganizationID);
        }

        _agentSessionCache.TryGetByDeviceId(deviceId, out var device);
        _logger.LogInformation(
            "User {userName} downloaded {path} from device {deviceName} ({deviceId}). Success: {success}. {message}",
            User.UserName,
            path,
            device?.DeviceName,
            deviceId,
            result.IsSuccess && result.Value.Success,
            result.IsSuccess ? result.Value.Message : result.Reason);
        return result;
    }

    /// <summary>
    /// Aba Arquivos: mesma permissão do "Enviar arquivo" (gerenciar dispositivos), acesso ao computador
    /// e agente com a capacidade <see cref="AgentCapabilities.Files"/>.
    /// </summary>
    public async Task<Result<Monitaris.Server.Services.Location.LocationOutcome>> LocateDevice(string deviceId, bool enableService)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return Result.Fail<Monitaris.Server.Services.Location.LocationOutcome>("Seu perfil não permite localizar computadores (precisa de \"gerenciar dispositivos\").");
        }
        var (canAccess, _) = CanAccessDevice(deviceId);
        if (!canAccess || !_agentSessionCache.TryGetByDeviceId(deviceId, out var device))
        {
            return Result.Fail<Monitaris.Server.Services.Location.LocationOutcome>("O computador está offline. A última posição conhecida continua no mapa.");
        }

        DeviceLocationReading? reading = null;
        if (_agentSessionCache.HasCapability(deviceId, AgentCapabilities.Mdm))
        {
            var result = await CallAgentTool(deviceId, TimeSpan.FromSeconds(90), AgentCapabilities.Mdm, (agent, ct) => agent.GetLocation(enableService, ct));
            reading = result.IsSuccess ? result.Value : new DeviceLocationReading { Error = result.Reason };
        }

        if (_locationService is null)
        {
            return Result.Fail<Monitaris.Server.Services.Location.LocationOutcome>("Localização indisponível neste servidor.");
        }
        var outcome = await _locationService.Record(device, reading, User.UserName);
        _logger.LogInformation("User {userName} located device {deviceName} ({deviceId}). Success: {success}. {message}",
            User.UserName, device.DeviceName, deviceId, outcome.IsSuccess, outcome.IsSuccess ? outcome.Value.Location.Source : outcome.Reason);
        return outcome;
    }

    public async Task<Result<DeviceCommandResult>> LockDevice(string deviceId)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return Result.Fail<DeviceCommandResult>("Seu perfil não permite bloquear computadores (precisa de \"gerenciar dispositivos\").");
        }
        var result = await CallAgentTool(deviceId, TimeSpan.FromSeconds(30), AgentCapabilities.Mdm, (agent, ct) => agent.LockDevice(ct));
        LogSystemToolAction(deviceId, "lock", result);
        return result;
    }

    public async Task<Result<DeviceCommandResult>> SetLostMode(string deviceId, LostModeRequest request)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return Result.Fail<DeviceCommandResult>("Seu perfil não permite o modo perdido (precisa de \"gerenciar dispositivos\").");
        }
        if ((request.Message?.Length ?? 0) > LocationRules.MaxMessageLength)
        {
            return Result.Fail<DeviceCommandResult>($"Mensagem grande demais (máximo {LocationRules.MaxMessageLength} caracteres).");
        }
        if (!_agentSessionCache.TryGetByDeviceId(deviceId, out var device))
        {
            return Result.Fail<DeviceCommandResult>("O computador está offline. O modo perdido é aplicado na hora, então ele precisa estar online.");
        }

        if (request.Enabled && (string.IsNullOrWhiteSpace(request.Message) || string.IsNullOrWhiteSpace(request.Phone)))
        {
            // Campos em branco: usa a mensagem e o telefone padrão da Personalização.
            var branding = await _dataService.GetBrandingInfo(device.OrganizationID);
            if (branding.IsSuccess)
            {
                if (string.IsNullOrWhiteSpace(request.Message))
                {
                    request.Message = BrandingTexts.LostModeMessage(branding.Value);
                }
                if (string.IsNullOrWhiteSpace(request.Phone) && !string.IsNullOrWhiteSpace(branding.Value.LostModePhone))
                {
                    request.Phone = branding.Value.LostModePhone;
                }
            }
        }

        var result = await CallAgentTool(deviceId, TimeSpan.FromSeconds(60), AgentCapabilities.Mdm, (agent, ct) => agent.SetLostMode(request, ct));
        if (result.IsSuccess && result.Value.Success)
        {
            if (_locationService is not null)
            {
                await _locationService.SaveLostMode(device, request, User.UserName);
            }
        }
        LogSystemToolAction(deviceId, request.Enabled ? "lost-mode on" : "lost-mode off", result);
        return result;
    }

    public Task<Result<DeviceAccountsInfo>> GetAccounts(string deviceId)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return Task.FromResult(Result.Fail<DeviceAccountsInfo>("Seu perfil não permite ver as contas (precisa de \"gerenciar dispositivos\")."));
        }
        return CallAgentTool(deviceId, TimeSpan.FromSeconds(60), AgentCapabilities.Accounts, (agent, ct) => agent.GetAccounts(ct));
    }

    public async Task<Result<DeviceCommandResult>> EditAccount(string deviceId, DeviceAccountEdit edit)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return Result.Fail<DeviceCommandResult>("Seu perfil não permite mexer nas contas (precisa de \"gerenciar dispositivos\").");
        }
        if (!AccountOperations.IsKnown(edit.Operation))
        {
            return Result.Fail<DeviceCommandResult>("Operação desconhecida.");
        }
        if (edit.Operation != AccountOperations.Logoff && string.IsNullOrWhiteSpace(edit.UserName))
        {
            return Result.Fail<DeviceCommandResult>("Digite o nome de usuário.");
        }
        if ((edit.Operation is AccountOperations.Create or AccountOperations.SetPassword) &&
            !AccountRules.IsValidPassword(edit.Password, out var passwordError))
        {
            return Result.Fail<DeviceCommandResult>(passwordError);
        }
        if (edit.Operation is not (AccountOperations.Create or AccountOperations.SetPassword))
        {
            // Senha só vai quando é necessária.
            edit.Password = null;
        }

        var result = await CallAgentTool(deviceId, TimeSpan.FromSeconds(90), AgentCapabilities.Accounts, (agent, ct) => agent.EditAccount(edit, ct));
        LogSystemToolAction(deviceId, "account " + edit.Describe(), result);
        return result;
    }

    public Task<Result<DeviceRegistryListing>> GetRegistryKey(string deviceId, string path) =>
        CallRegistryTool(deviceId, TimeSpan.FromSeconds(60), (agent, ct) => agent.GetRegistryKey(path ?? string.Empty, ct));

    public Task<Result<DeviceRegistrySearchResult>> SearchRegistry(string deviceId, string path, string text, bool searchData)
    {
        if ((text ?? string.Empty).Trim().Length < 2)
        {
            return Task.FromResult(Result.Fail<DeviceRegistrySearchResult>("Digite ao menos 2 letras."));
        }
        return CallRegistryTool(deviceId, TimeSpan.FromSeconds(RegistryRules.SearchSeconds + 20),
            (agent, ct) => agent.SearchRegistry(path ?? string.Empty, text!.Trim(), searchData, ct));
    }

    public async Task<Result<DeviceCommandResult>> EditRegistry(string deviceId, DeviceRegistryEdit edit)
    {
        if (!RegistryOperations.IsKnown(edit.Operation))
        {
            return Result.Fail<DeviceCommandResult>("Operação desconhecida.");
        }
        if (!RegistryRules.TryNormalize(edit.KeyPath, out var keyPath, out var pathError))
        {
            return Result.Fail<DeviceCommandResult>(pathError);
        }
        if (keyPath.Length == 0)
        {
            return Result.Fail<DeviceCommandResult>("Abra uma chave antes.");
        }
        if (edit.Operation is RegistryOperations.DeleteKey or RegistryOperations.RenameKey && RegistryRules.IsProtectedKey(keyPath))
        {
            return Result.Fail<DeviceCommandResult>("Esta chave é essencial ao Windows e não pode ser alterada por aqui.");
        }
        if (edit.Operation == RegistryOperations.SetValue &&
            !RegistryRules.TryParseData(edit.Kind, edit.Data, out _, out var dataError))
        {
            return Result.Fail<DeviceCommandResult>(dataError);
        }
        var newKeyName = edit.Operation switch
        {
            RegistryOperations.CreateKey => edit.Name,
            RegistryOperations.RenameKey => edit.NewName,
            _ => "ok"
        };
        if (!RegistryRules.IsValidKeyName(newKeyName, out var nameError))
        {
            return Result.Fail<DeviceCommandResult>(nameError);
        }

        edit.KeyPath = keyPath;
        var result = await CallRegistryTool(deviceId, TimeSpan.FromSeconds(120), (agent, ct) => agent.EditRegistry(edit, ct));
        var target = edit.Operation is RegistryOperations.CreateKey or RegistryOperations.SetValue or
            RegistryOperations.RenameValue or RegistryOperations.DeleteValue
            ? $"{keyPath} [{edit.Name}]"
            : keyPath;
        LogSystemToolAction(deviceId, $"registry {edit.Operation} {target}{(edit.NewName is null ? "" : " -> " + edit.NewName)}", result);
        return result;
    }

    public Task<Result<DeviceRegistryExport>> ExportRegistry(string deviceId, string path) =>
        CallRegistryTool(deviceId, TimeSpan.FromMinutes(3), (agent, ct) => agent.ExportRegistry(path ?? string.Empty, ct));

    /// <summary>Aba Registro: precisa de "gerenciar dispositivos", como a aba Arquivos.</summary>
    private Task<Result<T>> CallRegistryTool<T>(
        string deviceId,
        TimeSpan timeout,
        Func<IAgentHubClient, CancellationToken, Task<T>> call)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return Task.FromResult(Result.Fail<T>("Seu perfil não permite ver nem mexer no registro (precisa de \"gerenciar dispositivos\")."));
        }

        return CallAgentTool(deviceId, timeout, AgentCapabilities.Registry, call);
    }

    private Task<Result<T>> CallFileTool<T>(
        string deviceId,
        TimeSpan timeout,
        Func<IAgentHubClient, CancellationToken, Task<T>> call)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return Task.FromResult(Result.Fail<T>("Seu perfil não permite mexer nos arquivos do computador."));
        }

        return CallAgentTool(deviceId, timeout, AgentCapabilities.Files, call);
    }

    /// <summary>
    /// Pedido das abas Processos e Serviços ao agente: mesma permissão das abas Eventos e Diagnóstico
    /// (gerenciar dispositivos ou reparos), acesso ao computador e agente novo o bastante.
    /// </summary>
    private async Task<Result<T>> CallSystemTool<T>(
        string deviceId,
        TimeSpan timeout,
        Func<IAgentHubClient, CancellationToken, Task<T>> call)
    {
        if (!CanManageOrRepair())
        {
            return Result.Fail<T>("Seu perfil não permite ver nem mexer em processos e serviços.");
        }

        return await CallAgentTool(deviceId, timeout, AgentCapabilities.SystemTools, call);
    }

    private async Task<Result<T>> CallAgentTool<T>(
        string deviceId,
        TimeSpan timeout,
        string capability,
        Func<IAgentHubClient, CancellationToken, Task<T>> call)
    {
        var (canAccess, connectionId) = CanAccessDevice(deviceId);
        if (!canAccess)
        {
            return Result.Fail<T>("Dispositivo offline ou sem acesso.");
        }

        if (!_agentSessionCache.HasCapability(deviceId, capability))
        {
            return Result.Fail<T>("O agente deste computador é de uma versão antiga. Use \"Atualizar agente\" e tente de novo.");
        }

        try
        {
            using var cts = new CancellationTokenSource(timeout);
            var result = await call(_agentHubContext.Clients.Client(connectionId), cts.Token);
            return result is null
                ? Result.Fail<T>("O agente não respondeu.")
                : Result.Ok(result);
        }
        catch (OperationCanceledException)
        {
            return Result.Fail<T>("O computador demorou demais para responder.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while calling a system tool on device {deviceId}.", deviceId);
            return Result.Fail<T>("O computador não conseguiu responder. Tente de novo.");
        }
    }

    private void LogSystemToolAction(string deviceId, string action, Result<DeviceCommandResult> result)
    {
        _agentSessionCache.TryGetByDeviceId(deviceId, out var device);
        if (_auditLog is not null && device is not null)
        {
            _ = _auditLog.Record(device.OrganizationID, User.UserName, AuditAreas.Devices, action, device.DeviceName,
                result.IsSuccess ? result.Value.Message : result.Reason, result.IsSuccess && result.Value.Success);
        }
        _logger.LogInformation(
            "User {userName} requested {action} on device {deviceName} ({deviceId}). Success: {success}. {message}",
            User.UserName,
            action,
            device?.DeviceName,
            deviceId,
            result.IsSuccess && result.Value.Success,
            result.IsSuccess ? result.Value.Message : result.Reason);
    }

    /// <summary>Trecho da recusa por já haver execução ativa; a tela de Diagnóstico conta essas recusas.</summary>
    public const string ActiveRunText = " em andamento neste computador";

    private static string ActiveRunMessage(DeviceDiagnosticRun active) =>
        (Monitaris.Shared.Models.Diagnostics.DiagnosticRepairs.IsRepairRun(active.Tests) ? "Já há um reparo" : "Já há um diagnóstico") +
        $"{ActiveRunText} (desde {active.StartedAt.ToLocalTime():HH:mm}). Aguarde terminar ou cancele.";

    public async Task<Result> CancelDiagnostics(string deviceId)
    {
        if (!HasPermission(AccessPermission.ManageDevices) && !HasPermission(AccessPermission.Repairs))
        {
            return Result.Fail("Seu perfil não permite cancelar diagnósticos.");
        }

        if (!_dataService.DoesUserHaveAccessToDevice(deviceId, User))
        {
            return Result.Fail("Sem acesso a este dispositivo.");
        }

        var canceled = await _dataService.CancelDiagnosticRuns(deviceId, User?.UserName);

        // Se o agente estiver online, interrompe o que estiver rodando (e desfaz o teste de memória agendado).
        if (_agentSessionCache.TryGetConnectionId(deviceId, out var connectionId))
        {
            await _agentHubContext.Clients.Client(connectionId).CancelDiagnostics();
        }

        _logger.LogInformation(
            "Diagnostics canceled. Device: {deviceId}. Runs: {count}. User: {username}",
            deviceId,
            canceled,
            User?.UserName);

        await _messenger.Send(new DiagnosticsUpdatedMessage(deviceId, string.Empty), ConnectionId);
        return Result.Ok();
    }

    public async Task UninstallAgents(string[] deviceIDs)
    {
        // Desinstalar tira o computador do painel de vez: só administradores.
        if (!HasPermission(AccessPermission.ManageDevices) || User?.IsAdministrator != true)
        {
            return;
        }

        deviceIDs = _dataService.FilterDeviceIdsByUserPermission(deviceIDs, User);
        // Os desligados recebem a ordem quando voltarem a conectar (antes eles voltavam para a lista).
        if (_uninstallQueue is not null)
        {
            await _uninstallQueue.AddDevices(deviceIDs);
        }
        var connections = GetActiveConnectionsForUserOrg(deviceIDs);
        await _agentHubContext.Clients.Clients(connections).UninstallAgent();
        _dataService.RemoveDevices(deviceIDs);
    }

    public async Task UpdateTags(string deviceID, string tags)
    {
        // Tags: só administradores (por enquanto).
        if (!HasPermission(AccessPermission.ManageDevices) || User?.IsAdministrator != true)
        {
            return;
        }

        if (_dataService.DoesUserHaveAccessToDevice(deviceID, User))
        {
            if (tags.Length > 200)
            {
                var message = new DisplayNotificationMessage(
                     $"Tag must be 200 characters or less. Supplied length is {tags.Length}.",
                    "Tag must be under 200 characters.",
                    "bg-warning");

                await _messenger.Send(message, ConnectionId);
                return;
            }

            await _dataService.UpdateTags(deviceID, tags);

            var successMessage = new DisplayNotificationMessage(
                "Device updated successfully.",
                "Device updated.",
                "bg-success");

            await _messenger.Send(successMessage, ConnectionId);
        }
    }

    public async Task<Result> WakeDevice(Device device)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return Result.Fail("Seu perfil não permite gerenciar dispositivos.");
        }

        try
        {
            if (!_dataService.DoesUserHaveAccessToDevice(device.ID, User.Id))
            {
                return Result.Fail("Não autorizado.");
            }

            var availableDevices = _agentSessionCache
                .GetAllDevices()
                .Where(x =>
                     x.OrganizationID == User.OrganizationID &&
                    (x.DeviceGroupID == device.DeviceGroupID || x.PublicIP == device.PublicIP))
                .ToArray();

            await SendWakeCommand(device, availableDevices);

            return Result.Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error waking device {deviceId}.", device.ID);
            return Result.Fail(ex);
        }
    }

    public async Task<Result> WakeDevices(Device[] devices)
    {
        if (!HasPermission(AccessPermission.ManageDevices))
        {
            return Result.Fail("Seu perfil não permite gerenciar dispositivos.");
        }

        try
        {
            var deviceIds = devices.Select(x => x.ID).ToArray();
            var filteredIds = _dataService.FilterDeviceIdsByUserPermission(deviceIds, User);
            var filteredDevices = devices.Where(x => filteredIds.Contains(x.ID)).ToArray();

            var availableDevices = _agentSessionCache
                .GetAllDevices()
                .Where(x => x.OrganizationID == User.OrganizationID);

            var devicesByGroupId = new ConcurrentDictionary<string, List<Device>>();
            var devicesByPublicIp = new ConcurrentDictionary<string, List<Device>>();

            foreach (var device in availableDevices)
            {
                if (!string.IsNullOrWhiteSpace(device.DeviceGroupID))
                {
                    var group = devicesByGroupId.GetOrAdd(device.DeviceGroupID, key => new());
                    group.Add(device);
                    // We only need the device in one group.
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(device.PublicIP))
                {
                    var group = devicesByPublicIp.GetOrAdd(device.PublicIP, key => new());
                    group.Add(device);
                }
            }

            foreach (var deviceToWake in filteredDevices)
            {
                if (!string.IsNullOrWhiteSpace(deviceToWake.DeviceGroupID) &&
                    devicesByGroupId.TryGetValue(deviceToWake.DeviceGroupID, out var groupList))
                {
                    await SendWakeCommand(deviceToWake, groupList);
                }

                if (!string.IsNullOrWhiteSpace(deviceToWake.PublicIP) &&
                    devicesByPublicIp.TryGetValue(deviceToWake.PublicIP, out var ipList))
                {
                    await SendWakeCommand(deviceToWake, ipList);
                }

            }
            return Result.Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while waking devices.");
            return Result.Fail(ex);
        }
    }

    private (bool canAccess, string connectionId) CanAccessDevice(string deviceId)
    {
        // Sem usuário = página ainda no pré-render (antes do circuito abrir): nada vai ao agente.
        if (string.IsNullOrWhiteSpace(deviceId) || _user is null)
        {
            return (false, string.Empty);
        }

        if (!_agentSessionCache.TryGetByDeviceId(deviceId, out var device) ||
            !_dataService.DoesUserHaveAccessToDevice(device.ID, User) ||
            !_agentSessionCache.TryGetConnectionId(device.ID, out var connectionId))
        {
            return (false, string.Empty);
        }

        return (true, connectionId);
    }

    private IEnumerable<string> GetActiveConnectionsForUserOrg(IEnumerable<string> deviceIds)
    {

        foreach (var deviceId in deviceIds)
        {
            if (!_agentSessionCache.TryGetByDeviceId(deviceId, out var device))
            {
                continue;
            }

            if (device.OrganizationID != User.OrganizationID)
            {
                continue;
            }

            if (_agentSessionCache.TryGetConnectionId(device.ID, out var connectionId))
            {
                yield return connectionId;
            }
        }
    }

    private async Task SendWakeCommand(Device deviceToWake, IEnumerable<Device> peerDevices)
    {
        foreach (var peerDevice in peerDevices)
        {
            foreach (var mac in deviceToWake.MacAddresses ?? Array.Empty<string>())
            {
                if (_agentSessionCache.TryGetConnectionId(peerDevice.ID, out var connectionId))
                {
                    _logger.LogInformation(
                        "Sending wake command for device {deviceName} ({deviceId}) to " +
                        "peer device {peerDeviceName} ({peerDeviceId}).  " +
                        "Sender: {username}.",
                        deviceToWake.DeviceName,
                        deviceToWake.ID,
                        peerDevice.DeviceName,
                        peerDevice.ID,
                        User.UserName);
                    await _agentHubContext.Clients.Client(connectionId).WakeDevice(mac);
                }
            }
        }
    }
}
