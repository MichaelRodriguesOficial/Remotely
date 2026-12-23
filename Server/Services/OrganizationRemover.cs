using Microsoft.AspNetCore.SignalR;
using Monitaris.Server.Hubs;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Primitives;

namespace Monitaris.Server.Services;

/// <summary>
/// Exclusão de uma organização inteira (só SuperAdmin): manda os agentes se desinstalarem (os desligados
/// recebem a ordem quando voltarem a conectar) e apaga todos os dados dela.
/// </summary>
public interface IOrganizationRemover
{
    Task<Result<int>> Remove(string organizationId, MonitarisUser actor);
}

public class OrganizationRemover(
    IDataService dataService,
    IUninstallQueue uninstallQueue,
    IAgentHubSessionCache agentSessions,
    IHubContext<AgentHub, IAgentHubClient> agentHub,
    Monitaris.Server.Services.Audit.IAuditLog auditLog,
    ILogger<OrganizationRemover> logger) : IOrganizationRemover
{
    public async Task<Result<int>> Remove(string organizationId, MonitarisUser actor)
    {
        if (!actor.IsServerAdmin)
        {
            return Result.Fail<int>("Só um SuperAdmin exclui uma organização.");
        }

        if (string.Equals(actor.OrganizationID, organizationId, StringComparison.OrdinalIgnoreCase))
        {
            return Result.Fail<int>("Você não pode excluir a sua própria organização (sua conta seria apagada junto).");
        }

        var org = await dataService.GetOrganizationById(organizationId);
        if (!org.IsSuccess)
        {
            return Result.Fail<int>("Organização não encontrada.");
        }

        var deviceIds = dataService.GetAllDevices(organizationId).Select(x => x.ID).ToArray();

        // Primeiro a fila (vale para quem está desligado), depois a ordem para quem está online.
        await uninstallQueue.AddOrganization(organizationId);
        await uninstallQueue.AddDevices(deviceIds);

        var online = 0;
        foreach (var deviceId in deviceIds)
        {
            if (agentSessions.TryGetConnectionId(deviceId, out var connectionId))
            {
                try
                {
                    await agentHub.Clients.Client(connectionId).UninstallAgent();
                    online++;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not send the uninstall command to device {deviceId}.", deviceId);
                }
            }
        }

        var result = await dataService.DeleteOrganization(organizationId);
        await auditLog.Record(null, actor.UserName, Monitaris.Shared.Models.AuditAreas.Server,
            result.IsSuccess ? "Excluiu a organização" : "Falhou ao excluir a organização",
            org.Value.OrganizationName,
            $"{deviceIds.Length} computador(es); {online} online desinstalaram na hora, os demais desinstalam ao conectar",
            result.IsSuccess);

        logger.LogWarning("Organization {name} ({id}) deleted by {user}. Devices: {count}. Online: {online}.",
            org.Value.OrganizationName, organizationId, actor.UserName, deviceIds.Length, online);

        return result;
    }
}
