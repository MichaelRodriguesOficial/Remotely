using Monitaris.Shared.Models.Inventory;
using Monitaris.Shared.Models.Diagnostics;
using Monitaris.Server.Services;
using Bitbound.SimpleMessenger;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Memory;
using Monitaris.Server.Models.Messages;
using Monitaris.Shared;
using Monitaris.Shared.Dtos;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Enums;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Models;
using Monitaris.Shared.Models.Dtos;
using Monitaris.Shared.Utilities;

namespace Monitaris.Server.Hubs;

public class AgentHub : Hub<IAgentHubClient>
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> _lastInventoryReport = new();
    private readonly IDataService _dataService;
    private readonly IPciIdsDatabase? _pciIds;
    private readonly Monitaris.Server.Services.Deploy.IDeployService? _deployService;
    private readonly Monitaris.Server.Services.Deploy.IDeployDispatcher? _deployDispatcher;
    private readonly IEmailSenderEx? _emailSender;
    private readonly ICircuitManager _circuitManager;
    private readonly IExpiringTokenService _expiringTokenService;
    private readonly ILogger<AgentHub> _logger;
    private readonly IMessenger _messenger;
    private readonly IAgentUpdater _agentUpdater;
    private readonly IRemoteControlSessionCache _remoteControlSessions;
    private readonly IAgentHubSessionCache _serviceSessionCache;
    private readonly IHubContext<ViewerHub, IViewerHubClient> _viewerHubContext;

    private readonly IUninstallQueue? _uninstallQueue;

    public AgentHub(
        IDataService dataService,
        IAgentHubSessionCache serviceSessionCache,
        IHubContext<ViewerHub, IViewerHubClient> viewerHubContext,
        ICircuitManager circuitManager,
        IExpiringTokenService expiringTokenService,
        IRemoteControlSessionCache remoteControlSessionCache,
        IMessenger messenger,
        IAgentUpdater agentUpdater,
        ILogger<AgentHub> logger,
        IPciIdsDatabase? pciIds = null,
        Monitaris.Server.Services.Deploy.IDeployService? deployService = null,
        Monitaris.Server.Services.Deploy.IDeployDispatcher? deployDispatcher = null,
        IEmailSenderEx? emailSender = null,
        IUninstallQueue? uninstallQueue = null)
    {
        _uninstallQueue = uninstallQueue;
        _emailSender = emailSender;
        _pciIds = pciIds;
        _deployService = deployService;
        _deployDispatcher = deployDispatcher;
        _dataService = dataService;
        _serviceSessionCache = serviceSessionCache;
        _viewerHubContext = viewerHubContext;
        _circuitManager = circuitManager;
        _expiringTokenService = expiringTokenService;
        _remoteControlSessions = remoteControlSessionCache;
        _messenger = messenger;
        _agentUpdater = agentUpdater;
        _logger = logger;
    }

    // TODO: Replace with new invoke capability in .NET 7 in ScriptingController.
    public static IMemoryCache ApiScriptResults { get; } = new MemoryCache(new MemoryCacheOptions());

    private Device? Device
    {
        get
        {
            if (Context.Items["Device"] is Device device)
            {
                return device;
            }
            _logger.LogWarning("Device has not been set in the context items.");
            return null;
        }
        set
        {
            Context.Items["Device"] = value;
        }
    }

    /// <summary>
    /// O agente só fala com uma aba do painel de quem enxerga este computador (mesma organização e grupo).
    /// Sem isso, um agente qualquer mandaria chat, logs e avisos para a tela de outra organização.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(Device))]
    private bool CanReachPanel(string? connectionId)
    {
        if (Device is null || string.IsNullOrWhiteSpace(connectionId) ||
            !_circuitManager.TryGetConnection(connectionId, out var circuit) ||
            circuit.User is null ||
            circuit.User.OrganizationID != Device.OrganizationID)
        {
            return false;
        }
        return _dataService.DoesUserHaveAccessToDevice(Device.ID, circuit.User);
    }

    public async Task Chat(string messageText, bool disconnected, string browserConnectionId)
    {
        if (Device is null)
        {
            return;
        }

        if (CanReachPanel(browserConnectionId))
        {
            var message = new ChatReceivedMessage(Device.ID, $"{Device.DeviceName}", messageText, disconnected);
            await _messenger.Send(message, browserConnectionId);
        }
        else
        {
            await Clients.Caller.SendChatMessage(
                senderName: string.Empty,
                message: string.Empty,
                orgName: string.Empty,
                orgId: string.Empty,
                disconnected: true,
                senderConnectionId: browserConnectionId);
        }
    }

    /// <summary>Chat avulso do app do usuário: mensagem com anexos, "digitando" ou "lida".</summary>
    public async Task ChatV2(ChatMessage message, string browserConnectionId)
    {
        if (Device is null || message is null)
        {
            return;
        }

        if (!CanReachPanel(browserConnectionId))
        {
            await Clients.Caller.SendChatMessage(string.Empty, string.Empty, string.Empty, string.Empty, true, browserConnectionId);
            return;
        }

        var kind = ChatKinds.Normalize(message.Kind);
        var attachments = (message.Attachments ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x.FileId))
            .Take(ChatLimits.MaxAttachmentsPerMessage)
            .Select(x => new ChatAttachmentDto
            {
                Id = x.Id,
                FileId = x.FileId,
                FileName = Path.GetFileName(x.FileName ?? "arquivo"),
                ContentType = ChatLimits.ContentTypeFor(x.FileName ?? string.Empty),
                Size = x.Size
            })
            .ToList();

        // Os arquivos enviados pelo app do usuário passam a ser da organização do computador.
        if (attachments.Count > 0)
        {
            await _dataService.ClaimSharedFiles(attachments.Select(x => x.FileId!), Device.OrganizationID);
        }

        var text = message.Message ?? string.Empty;
        if (text.Length > ChatLimits.MaxTextLength)
        {
            text = text[..ChatLimits.MaxTextLength];
        }

        var received = new ChatReceivedMessage(
            Device.ID,
            $"{Device.DeviceName}",
            text,
            message.Disconnected,
            kind,
            message.Id,
            attachments,
            message.SenderName);
        await _messenger.Send(received, browserConnectionId);
    }

    public async Task CheckForPendingRemoteControlSessions()
    {
        try
        {
            if (Device is null)
            {
                return;
            }

            _logger.LogDebug(
                "Checking for pending remote control sessions for device {deviceId}.",
                Device.ID);

            var waitingSessions = _remoteControlSessions
                .Sessions
                .Where(x => x.DeviceId == Device.ID);

            foreach (var session in waitingSessions)
            {
                _logger.LogDebug(
                    "Restarting remote control session {sessionId}.",
                    session.UnattendedSessionId);

                session.AgentConnectionId = Context.ConnectionId;
                await Clients.Caller.RestartScreenCaster(session);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while checking for pending remote control sessions.");
        }
    }

    public async Task CheckForPendingScriptRuns()
    {
        if (Device is null)
        {
            return;
        }

        var authToken = _expiringTokenService.GetToken(Time.Now.AddMinutes(AppConstants.ScriptRunExpirationMinutes), [Device.ID]);
        var scriptRuns = await _dataService.GetPendingScriptRuns(Device.ID);

        foreach (var run in scriptRuns)
        {
            if (run.SavedScriptId is null)
            {
                continue;
            }
            await Clients.Caller.RunScript(
                run.SavedScriptId.Value,
                run.Id,
                run.Initiator ?? "Unknown Initiator",
                run.InputType,
                authToken);
        }
    }

    /// <summary>Andamento de um pacote (baixando, verificando, executando).</summary>
    public async Task DeployProgress(Monitaris.Shared.Models.Deploy.DeployProgress progress)
    {
        if (Device is null || _deployService is null || progress is null)
        {
            return;
        }
        await _deployService.ApplyProgress(Device.ID, progress);
    }

    /// <summary>Resultado final de um pacote. Verdadeiro = o agente pode apagar a cópia local.</summary>
    public async Task<bool> DeployReport(Monitaris.Shared.Models.Deploy.DeployReport report)
    {
        if (Device is null || _deployService is null || report is null)
        {
            return false;
        }

        // O alvo precisa ser deste computador (conferido no serviço).
        var saved = await _deployService.ApplyReport(Device.ID, report);
        if (saved && report.Status == Monitaris.Shared.Models.Deploy.DeployTargetStatuses.Failed)
        {
            // Pode haver nova tentativa já vencida (ex.: tentativas a cada 1 minuto).
            _deployDispatcher?.Kick();
            await NotifyScriptFailure(report);
        }
        return saved;
    }

    /// <summary>
    /// Script da biblioteca que falhou de vez (sem mais tentativas): alerta e e-mail, se o script pedir.
    /// </summary>
    private async Task NotifyScriptFailure(Monitaris.Shared.Models.Deploy.DeployReport report)
    {
        try
        {
            if (_deployService is null || Device is null ||
                await _deployService.GetTargetWithJob(report.TargetId) is not { } item ||
                item.Target.Status != Monitaris.Shared.Models.Deploy.DeployTargetStatuses.Failed ||
                item.Job.Kind != Monitaris.Shared.Models.Deploy.DeployJobKinds.Script ||
                !Guid.TryParse(item.Job.SourceId, out var scriptId))
            {
                return;
            }

            var scriptResult = await _dataService.GetSavedScript(scriptId);
            if (!scriptResult.IsSuccess)
            {
                return;
            }

            var script = scriptResult.Value;
            var output = string.Join("\n", report.Log
                .Where(x => x.Level != Monitaris.Shared.Models.Deploy.DeployLogLevels.Info || x.Text.StartsWith("Saída"))
                .Select(x => x.Text)
                .TakeLast(20));

            if (script.GenerateAlertOnError)
            {
                await _dataService.AddAlert(Device.ID, script.OrganizationID,
                    $"O script \"{script.Name}\" falhou em {Device.DeviceName}.", output);
            }

            if (script.SendEmailOnError && !string.IsNullOrWhiteSpace(script.SendErrorEmailTo) && _emailSender is not null)
            {
                await _emailSender.SendTemplateAsync(script.SendErrorEmailTo,
                    Monitaris.Server.Services.Email.EmailTemplateCatalog.ScriptError,
                    new Dictionary<string, string?>
                    {
                        ["script"] = script.Name,
                        ["computador"] = Device.DeviceName,
                        ["computador_id"] = Device.ID,
                        ["grupo"] = Device.DeviceGroup?.Name ?? "sem grupo",
                        ["mensagem"] = report.Message,
                        ["saida"] = output,
                    },
                    script.OrganizationID);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not send script failure alert for {targetId}.", report.TargetId);
        }
    }

    public async Task<bool> DeviceCameOnline(DeviceClientDto device)
    {
        try
        {
            if (await CheckForDeviceBan(device.ID, device.DeviceName))
            {
                return false;
            }

            // Desinstalação pedida no painel (o computador ou a organização inteira) enquanto ele estava desligado.
            if (_uninstallQueue is not null && await _uninstallQueue.ShouldUninstall(device.ID, device.OrganizationID))
            {
                _logger.LogInformation("Device {name} ({id}) has a pending uninstall. Sending the uninstall command.", device.DeviceName, device.ID);
                await Clients.Caller.UninstallAgent();
                // A ordem foi entregue: o computador sai da fila. Se alguém instalar de novo depois
                // (o instalador reaproveita o ID), o agente não se desinstala outra vez.
                await _uninstallQueue.RemoveDevice(device.ID);
                return false;
            }

            var ip = Context.GetHttpContext()?.Connection?.RemoteIpAddress;
            if (ip != null && ip.IsIPv4MappedToIPv6)
            {
                ip = ip.MapToIPv4();
            }
            device.PublicIP = $"{ip}";

            if (await CheckForDeviceBan(device.PublicIP))
            {
                return false;
            }

            // Uma conexão é um computador: não troca de identidade no meio.
            if (Context.Items.TryGetValue("Device", out var current) && current is Device existing && existing.ID != device.ID)
            {
                _logger.LogWarning("Agent connection {connectionId} tried to switch from {old} to {new}.", Context.ConnectionId, existing.ID, device.ID);
                Context.Abort();
                return false;
            }

            var result = await _dataService.AddOrUpdateDevice(device);
            if (!result.IsSuccess)
            {
                // Organization wasn't found.
                return false;
            }

            Device = result.Value;

            _serviceSessionCache.AddOrUpdateByConnectionId(Context.ConnectionId, Device);
            _serviceSessionCache.SetCapabilities(Device.ID, device.Features);
            _agentUpdater.AgentCameOnline(Device.ID);

            await NotifyPanels(Device, new DeviceStateChangedMessage(Device));

            // Pacotes esperando este computador saem já, sem esperar a próxima rodada.
            _deployDispatcher?.Kick();

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while setting device to online status.");
        }

        Context.Abort();
        return false;
    }

    public async Task DeviceHeartbeat(DeviceClientDto device)
    {
        // Só depois de DeviceCameOnline, e sempre do mesmo computador.
        if (Device is null || Device.ID != device.ID)
        {
            return;
        }

        if (await CheckForDeviceBan(device.ID, device.DeviceName))
        {
            return;
        }

        var ip = Context.GetHttpContext()?.Connection?.RemoteIpAddress;
        if (ip != null && ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }
        device.PublicIP = $"{ip}";

        if (await CheckForDeviceBan(device.PublicIP))
        {
            return;
        }

        var result = await _dataService.AddOrUpdateDevice(device);

        if (!result.IsSuccess)
        {
            return;
        }

        Device = result.Value;

        _serviceSessionCache.AddOrUpdateByConnectionId(Context.ConnectionId, Device);

        await NotifyPanels(Device, new DeviceStateChangedMessage(Device));

        await CheckForPendingScriptRuns();
    }

    /// <summary>
    /// Recebe o resultado (parcial ou final) de um diagnóstico pedido pelo painel.
    /// </summary>
    public async Task ReportDiagnostics(byte[] compressedReport)
    {
        var device = Device;
        if (device is null)
        {
            return;
        }

        if (!DiagnosticSerializer.TryDecompress(compressedReport, out var report) || report is null)
        {
            _logger.LogWarning("Invalid diagnostic report received from device {deviceId}.", device.ID);
            return;
        }

        // Só atualiza execuções que o painel criou para este dispositivo.
        var result = await _dataService.UpdateDiagnosticRun(device.ID, report);
        if (!result.IsSuccess)
        {
            _logger.LogWarning("Diagnostic report ignored for device {deviceId}: {reason}", device.ID, result.Reason);
            return;
        }

        await NotifyPanels(device, new DiagnosticsUpdatedMessage(device.ID, report.RunId));

        // Reparo concluído: refaz os testes ligados a ele para mostrar se resolveu.
        var run = result.Value;
        var repair = DiagnosticRepairs.FromTestId(run.Tests);
        if (report.Completed &&
            repair is { Reboots: false, NeedsRebootAfter: false } &&
            repair.RetestTests.Length > 0 &&
            run.Status is nameof(DiagnosticStatus.Ok) or nameof(DiagnosticStatus.Warning))
        {
            var retest = await _dataService.CreateDiagnosticRun(
                device.ID,
                $"{run.RequestedBy} (re-teste após {repair.Name.ToLowerInvariant()})",
                repair.RetestTests);
            await Clients.Caller.RunDiagnostics(retest.ID, repair.RetestTests);
            await NotifyPanels(device, new DiagnosticsUpdatedMessage(device.ID, retest.ID));
        }
    }

    /// <summary>
    /// Recebe o inventário de hardware e software (JSON compactado com gzip).
    /// </summary>
    public async Task ReportInventory(byte[] compressedInventory)
    {
        var device = Device;
        if (device is null)
        {
            return;
        }

        // Evita que um agente com defeito (ou malicioso) inunde o banco.
        var now = DateTimeOffset.Now;
        if (_lastInventoryReport.TryGetValue(device.ID, out var last) &&
            now - last < TimeSpan.FromSeconds(20))
        {
            _logger.LogWarning("Inventory from device {deviceId} ignored (rate limited).", device.ID);
            return;
        }
        _lastInventoryReport[device.ID] = now;

        if (!InventorySerializer.TryDecompress(compressedInventory, out var inventory, out var json) ||
            inventory is null)
        {
            _logger.LogWarning("Invalid inventory received from device {deviceId}.", device.ID);
            return;
        }

        if (_pciIds is not null)
        {
            // Nomes dos dispositivos PCI pela base pci.ids, como no GLPI.
            _pciIds.Apply(inventory);
            json = InventorySerializer.ToJson(inventory);
        }

        var result = await _dataService.SaveDeviceInventory(device.ID, inventory, json);
        if (!result.IsSuccess)
        {
            _logger.LogWarning("Unable to save inventory for device {deviceId}: {reason}", device.ID, result.Reason);
            return;
        }

        var updated = result.Value;
        device.DeviceType = updated.DeviceType;
        device.Manufacturer = updated.Manufacturer;
        device.Model = updated.Model;
        device.SerialNumber = updated.SerialNumber;
        device.ProcessorName = updated.ProcessorName;
        device.InventoryUpdatedAt = updated.InventoryUpdatedAt;

        await NotifyPanels(device, new DeviceStateChangedMessage(device));
        await NotifyPanels(device, new InventoryUpdatedMessage(device.ID));
    }

    public Task DisplayMessage(string consoleMessage, string popupMessage, string className, string requesterId)
    {
        if (!CanReachPanel(requesterId))
        {
            return Task.CompletedTask;
        }

        var message = new DisplayNotificationMessage(consoleMessage, popupMessage, className);
        return _messenger.Send(message, requesterId);
    }

    public async Task<string> GetServerUrl()
    {
        var settings = await _dataService.GetSettings();
        return settings.ServerUrl;
    }

    public string GetServerVerificationToken()
    {
        return $"{Device?.ServerVerificationToken}";
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        try
        {
            if (Device != null)
            {
                _dataService.DeviceDisconnected(Device.ID);

                Device.IsOnline = false;

                await NotifyPanels(Device, new DeviceStateChangedMessage(Device));
            }
            await base.OnDisconnectedAsync(exception);
        }
        finally
        {
            _serviceSessionCache.TryRemoveByConnectionId(Context.ConnectionId, out _);
        }
    }

    public Task ReturnPowerShellCompletions(PwshCommandCompletion completion, CompletionIntent intent, string senderConnectionId)
    {
        if (!CanReachPanel(senderConnectionId))
        {
            return Task.CompletedTask;
        }

        var message = new PowerShellCompletionsMessage(completion, intent);
        return _messenger.Send(message, senderConnectionId);
    }

    public async Task ScriptResult(string scriptResultId)
    {
        if (Device is null)
        {
            return;
        }

        var result = await _dataService.GetScriptResult(scriptResultId);
        if (!result.IsSuccess)
        {
            return;
        }

        // Only the device that produced the result may announce it.
        if (result.Value.DeviceID != Device.ID)
        {
            _logger.LogWarning(
                "Device {deviceId} tried to send script result {resultId} that belongs to another device.",
                Device.ID,
                scriptResultId);
            return;
        }

        // O ID da aba vem do próprio agente: só entrega para quem enxerga este computador.
        if (!CanReachPanel(result.Value.SenderConnectionID))
        {
            return;
        }

        var message = new ScriptResultMessage(result.Value);
        await _messenger.Send(message, $"{result.Value.SenderConnectionID}");
    }

    public void ScriptResultViaApi(string commandID, string requestID)
    {
        if (Device is null)
        {
            return;
        }

        ApiScriptResults.Set(requestID, commandID, DateTimeOffset.Now.AddHours(1));
    }

    public Task SendConnectionFailedToViewers(List<string> viewerIDs)
    {
        if (Device is null || viewerIDs is null)
        {
            return Task.CompletedTask;
        }

        // Só os visualizadores das sessões deste computador.
        var allowed = _remoteControlSessions.Sessions
            .Where(x => x.DeviceId == Device.ID)
            .SelectMany(x => x.ViewerList)
            .ToHashSet();
        var targets = viewerIDs.Where(allowed.Contains).ToList();
        if (targets.Count == 0)
        {
            return Task.CompletedTask;
        }
        return _viewerHubContext.Clients.Clients(targets).ConnectionFailed();
    }

    public Task SendLogs(string logChunk, string requesterConnectionId)
    {
        if (!CanReachPanel(requesterConnectionId))
        {
            return Task.CompletedTask;
        }

        var message = new ReceiveLogsMessage(logChunk);
        return _messenger.Send(message, requesterConnectionId);
    }

    public void SetServerVerificationToken(string verificationToken)
    {
        if (Device is null)
        {
            return;
        }
        Device.ServerVerificationToken = verificationToken;
        _dataService.SetServerVerificationToken(Device.ID, verificationToken);
    }

    /// <summary>Resposta do agente ao "Enviar arquivo": onde salvou ou por que falhou.</summary>
    public Task FileTransferResult(string transferId, string requesterId, bool success, string detail)
    {
        if (!CanReachPanel(requesterId))
        {
            return Task.CompletedTask;
        }

        var safeDetail = (detail ?? string.Empty).Length > 4000 ? detail![..4000] : detail ?? string.Empty;
        var message = new FileTransferResultMessage(Device.ID, transferId, success, safeDetail);
        return _messenger.Send(message, requesterId);
    }

    private async Task<bool> CheckForDeviceBan(params string[] deviceIdNameOrIPs)
    {
        var settings = await _dataService.GetSettings();
        foreach (var device in deviceIdNameOrIPs)
        {
            if (string.IsNullOrWhiteSpace(device))
            {
                continue;
            }

            if (settings.BannedDevices.Any(x => !string.IsNullOrWhiteSpace(x) &&
                x.Equals(device, StringComparison.OrdinalIgnoreCase)))
            {
                _logger.LogWarning("Device ID/name/IP ({device}) is banned.  Sending uninstall command.", device);

                await Clients.Caller.UninstallAgent();
                return true;
            }
        }

        return false;
    }

    /// <summary>Avisa os painéis abertos de quem vê este computador (<see cref="DeviceAccess"/>).</summary>
    private async Task NotifyPanels<TMessage>(Device device, TMessage message) where TMessage : class
    {
        var panels = _circuitManager.Connections.ToArray();
        var allowed = _dataService.FilterUsersByDevicePermission(panels.Select(x => x.User.Id).Distinct(), device.ID);
        foreach (var panel in panels.Where(x => allowed.Contains(x.User.Id)))
        {
            await _messenger.Send(message, panel.ConnectionId);
        }
    }
}
