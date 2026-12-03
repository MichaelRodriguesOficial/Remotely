using Remotely.Shared.Models.Inventory;
using Remotely.Shared.Models.Diagnostics;
using Remotely.Server.Services;
using Bitbound.SimpleMessenger;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Memory;
using Remotely.Server.Models.Messages;
using Remotely.Shared;
using Remotely.Shared.Dtos;
using Remotely.Shared.Entities;
using Remotely.Shared.Enums;
using Remotely.Shared.Interfaces;
using Remotely.Shared.Models;
using Remotely.Shared.Models.Dtos;
using Remotely.Shared.Utilities;

namespace Remotely.Server.Hubs;

public class AgentHub : Hub<IAgentHubClient>
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> _lastInventoryReport = new();
    private readonly IDataService _dataService;
    private readonly IPciIdsDatabase? _pciIds;
    private readonly ICircuitManager _circuitManager;
    private readonly IExpiringTokenService _expiringTokenService;
    private readonly ILogger<AgentHub> _logger;
    private readonly IMessenger _messenger;
    private readonly IAgentUpdater _agentUpdater;
    private readonly IRemoteControlSessionCache _remoteControlSessions;
    private readonly IAgentHubSessionCache _serviceSessionCache;
    private readonly IHubContext<ViewerHub> _viewerHubContext;

    public AgentHub(
        IDataService dataService,
        IAgentHubSessionCache serviceSessionCache,
        IHubContext<ViewerHub> viewerHubContext,
        ICircuitManager circuitManager,
        IExpiringTokenService expiringTokenService,
        IRemoteControlSessionCache remoteControlSessionCache,
        IMessenger messenger,
        IAgentUpdater agentUpdater,
        ILogger<AgentHub> logger,
        IPciIdsDatabase? pciIds = null)
    {
        _pciIds = pciIds;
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

    public async Task Chat(string messageText, bool disconnected, string browserConnectionId)
    {
        if (Device is null)
        {
            return;
        }

        if (_circuitManager.TryGetConnection(browserConnectionId, out _))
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

        if (!_circuitManager.TryGetConnection(browserConnectionId, out _))
        {
            await Clients.Caller.SendChatMessage(string.Empty, string.Empty, string.Empty, string.Empty, true, browserConnectionId);
            return;
        }

        var kind = message.Kind is "typing" or "read" ? message.Kind : "message";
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
                await Clients.Caller.RestartScreenCaster(
                    session.ViewerList.ToArray(),
                    $"{session.UnattendedSessionId}",
                    session.AccessKey,
                    session.UserConnectionId,
                    session.RequesterName,
                    session.OrganizationName,
                    session.OrganizationId);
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

        var authToken = _expiringTokenService.GetToken(Time.Now.AddMinutes(AppConstants.ScriptRunExpirationMinutes));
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

    public async Task<bool> DeviceCameOnline(DeviceClientDto device)
    {
        try
        {
            if (await CheckForDeviceBan(device.ID, device.DeviceName))
            {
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
            AgentFeatures.Set(Device.ID, device.Features);

            _serviceSessionCache.AddOrUpdateByConnectionId(Context.ConnectionId, Device);
            _agentUpdater.AgentCameOnline(Device.ID);

            var userIDs = _circuitManager.Connections.Select(x => x.User.Id);

            var filteredUserIDs = _dataService.FilterUsersByDevicePermission(userIDs, Device.ID);

            var connections = _circuitManager.Connections
                .Where(x => x.User.OrganizationID == Device.OrganizationID &&
                    filteredUserIDs.Contains(x.User.Id));

            foreach (var connection in connections)
            {
                var message = new DeviceStateChangedMessage(Device);
                await _messenger.Send(message, connection.ConnectionId);
            }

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

        var userIDs = _circuitManager.Connections.Select(x => x.User.Id);

        var filteredUserIDs = _dataService.FilterUsersByDevicePermission(userIDs, Device.ID);

        var connections = _circuitManager.Connections
            .Where(x => x.User.OrganizationID == Device.OrganizationID &&
                filteredUserIDs.Contains(x.User.Id));

        foreach (var connection in connections)
        {
            var message = new DeviceStateChangedMessage(Device);
            await _messenger.Send(message, connection.ConnectionId);
        }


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

        var userIDs = _circuitManager.Connections.Select(x => x.User.Id);
        var filteredUserIDs = _dataService.FilterUsersByDevicePermission(userIDs, device.ID);
        var connections = _circuitManager.Connections
            .Where(x => x.User.OrganizationID == device.OrganizationID &&
                filteredUserIDs.Contains(x.User.Id));

        foreach (var connection in connections)
        {
            await _messenger.Send(new DiagnosticsUpdatedMessage(device.ID, report.RunId), connection.ConnectionId);
        }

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

            foreach (var connection in connections)
            {
                await _messenger.Send(new DiagnosticsUpdatedMessage(device.ID, retest.ID), connection.ConnectionId);
            }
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

        var userIDs = _circuitManager.Connections.Select(x => x.User.Id);
        var filteredUserIDs = _dataService.FilterUsersByDevicePermission(userIDs, device.ID);
        var connections = _circuitManager.Connections
            .Where(x => x.User.OrganizationID == device.OrganizationID &&
                filteredUserIDs.Contains(x.User.Id));

        foreach (var connection in connections)
        {
            await _messenger.Send(new DeviceStateChangedMessage(device), connection.ConnectionId);
            await _messenger.Send(new InventoryUpdatedMessage(device.ID), connection.ConnectionId);
        }
    }

    public Task DisplayMessage(string consoleMessage, string popupMessage, string className, string requesterId)
    {
        if (Device is null)
        {
            return Task.CompletedTask;
        }

        var message = new DisplayNotificationMessage(consoleMessage, popupMessage, className);
        return _messenger.Send(message, requesterId);
    }

    public Task DownloadFile(string fileID, string requesterId)
    {
        if (Device is null)
        {
            return Task.CompletedTask;
        }

        var message = new DownloadFileMessage(fileID);
        return _messenger.Send(message, requesterId);
    }

    public Task DownloadFileProgress(int progressPercent, string requesterId)
    {
        if (Device is null)
        {
            return Task.CompletedTask;
        }

        var message = new DownloadFileProgressMessage(progressPercent);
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

                var userIDs = _circuitManager.Connections.Select(x => x.User.Id);

                var filteredUserIDs = _dataService.FilterUsersByDevicePermission(userIDs, Device.ID);

                var connections = _circuitManager.Connections
                    .Where(x => x.User.OrganizationID == Device.OrganizationID &&
                        filteredUserIDs.Contains(x.User.Id));

                foreach (var connection in connections)
                {
                    var message = new DeviceStateChangedMessage(Device);
                    await _messenger.Send(message, connection.ConnectionId);
                }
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
        if (Device is null)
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
        if (Device is null)
        {
            return Task.CompletedTask;
        }

        return _viewerHubContext.Clients.Clients(viewerIDs).SendAsync("ConnectionFailed");
    }

    public Task SendLogs(string logChunk, string requesterConnectionId)
    {
        if (Device is null)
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

    public Task TransferCompleted(string transferId, string requesterId)
    {
        if (Device is null)
        {
            return Task.CompletedTask;
        }

        var message = new TransferCompleteMessage(transferId);
        return _messenger.Send(message, requesterId);
    }

    /// <summary>Resposta do agente ao "Enviar arquivo": onde salvou ou por que falhou.</summary>
    public Task FileTransferResult(string transferId, string requesterId, bool success, string detail)
    {
        if (Device is null)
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
}
