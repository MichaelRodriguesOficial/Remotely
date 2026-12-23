using Microsoft.AspNetCore.SignalR;
using Monitaris.Server.Hubs;
using Monitaris.Server.Models;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Helpers;

namespace Monitaris.Server.Services;

/// <summary>
/// Abre uma sessão de controle remoto autônoma: confere o acesso ao computador, aplica o aceite,
/// a tela preta e a gravação do grupo e as permissões do perfil, e pede ao agente para abrir o app.
/// Único caminho de início: botão do painel, "Reconectar" do visualizador e API.
/// </summary>
public interface IRemoteControlLauncher
{
    Task<Result<RemoteControlSession>> Launch(MonitarisUser user, string deviceId, bool viewOnly, string requesterConnectionId);

    /// <summary>Início por chave de API: sem usuário, vale a organização da chave e o acesso completo.</summary>
    Task<Result<RemoteControlSession>> LaunchForOrganization(string organizationId, string deviceId, string requesterConnectionId);
}

public class RemoteControlLauncher(
    IDataService _dataService,
    IAgentHubSessionCache _agentSessionCache,
    IRemoteControlSessionCache _sessionCache,
    IHubContext<AgentHub, IAgentHubClient> _agentHubContext,
    IAccessProfileService _accessProfiles,
    ILogger<RemoteControlLauncher> _logger) : IRemoteControlLauncher
{
    public async Task<Result<RemoteControlSession>> Launch(MonitarisUser user, string deviceId, bool viewOnly, string requesterConnectionId)
    {
        if (!_accessProfiles.GetPermissions(user).RemoteControl)
        {
            return Result.Fail<RemoteControlSession>("Seu perfil não permite acesso remoto.");
        }

        if (!_dataService.DoesUserHaveAccessToDevice(deviceId, user))
        {
            _logger.LogWarning(
                "Remote control attempted by unauthorized user.  Device ID: {deviceId}.  User Name: {userName}.",
                deviceId,
                user.UserName);
            return Result.Fail<RemoteControlSession>("Não autorizado.");
        }

        return await Start(
            user.OrganizationID,
            deviceId,
            $"{user.UserOptions?.DisplayName}",
            _accessProfiles.GetRemoteControlPermissions(user),
            viewOnly,
            requesterConnectionId);
    }

    public Task<Result<RemoteControlSession>> LaunchForOrganization(string organizationId, string deviceId, string requesterConnectionId)
    {
        // Sem usuário: o aviso e o pedido de aceite no computador mostram "API" como solicitante.
        return Start(organizationId, deviceId, "API", RemoteControlPermissions.Full, false, requesterConnectionId);
    }

    private async Task<Result<RemoteControlSession>> Start(
        string organizationId,
        string deviceId,
        string requesterName,
        RemoteControlPermissions permissions,
        bool viewOnly,
        string requesterConnectionId)
    {
        if (!_agentSessionCache.TryGetByDeviceId(deviceId, out var targetDevice) ||
            !_agentSessionCache.TryGetConnectionId(deviceId, out var agentConnectionId))
        {
            return Result.Fail<RemoteControlSession>("O dispositivo não está online.");
        }

        if (targetDevice.OrganizationID != organizationId)
        {
            return Result.Fail<RemoteControlSession>("Não autorizado.");
        }

        var orgResult = await _dataService.GetOrganizationNameById(organizationId);
        if (!orgResult.IsSuccess)
        {
            return Result.Fail<RemoteControlSession>(orgResult.Reason);
        }

        var settings = await _dataService.GetSettings();

        DeviceGroup? deviceGroup = null;
        if (!string.IsNullOrWhiteSpace(targetDevice.DeviceGroupID))
        {
            var groupResult = await _dataService.GetDeviceGroup(targetDevice.DeviceGroupID);
            deviceGroup = groupResult.IsSuccess ? groupResult.Value : null;
        }
        var consent = RemoteControlPolicy.Resolve(settings, deviceGroup);

        var session = new RemoteControlSession()
        {
            UnattendedSessionId = Guid.NewGuid(),
            AccessKey = RandomGenerator.GenerateAccessKey(),
            UserConnectionId = requesterConnectionId,
            AgentConnectionId = agentConnectionId,
            DeviceId = deviceId,
            DeviceGroupId = deviceGroup?.ID,
            OrganizationId = organizationId,
            OrganizationName = orgResult.Value,
            RequesterName = requesterName,
            ViewOnly = viewOnly || !permissions.Input,
            Permissions = permissions,
            RequireConsent = consent.RequireConsent,
            ConsentAutoAcceptSeconds = consent.AutoAcceptSeconds,
            NotifyUserOnStart = settings.RemoteControlNotifyUser,
            PrivacyScreen = RemoteControlPolicy.NormalizePrivacy(deviceGroup?.PrivacyScreen),
            RecordSession = settings.EnableRemoteControlRecording || deviceGroup?.RecordSessions == true
        };

        _sessionCache.AddOrUpdate($"{session.UnattendedSessionId}", session);

        await _agentHubContext.Clients.Client(agentConnectionId).RemoteControl(
            session.UnattendedSessionId,
            session.AccessKey,
            requesterConnectionId,
            requesterName,
            session.OrganizationName,
            organizationId);

        return Result.Ok(session);
    }
}

/// <summary>Pede ao agente para reabrir o app de uma sessão existente, com os dados da própria sessão.</summary>
public static class ScreenCasterRestart
{
    public static Task RestartScreenCaster(this IAgentHubClient agent, RemoteControlSession session)
    {
        return agent.RestartScreenCaster(
            [.. session.ViewerList],
            $"{session.UnattendedSessionId}",
            session.AccessKey,
            session.UserConnectionId,
            session.RequesterName,
            session.OrganizationName,
            session.OrganizationId);
    }
}
