using Microsoft.AspNetCore.SignalR;
using Monitaris.Server.Hubs;
using Monitaris.Shared.Interfaces;

namespace Monitaris.Server.Services;

/// <summary>
/// Avisa os agentes online da organização que a Personalização mudou, para eles trocarem na hora
/// o nome e o logo dos atalhos, de Programas e Recursos e do ícone da bandeja. Quem está offline
/// pega o novo ao ligar (o agente confere na abertura).
/// </summary>
public interface IAgentBrandingNotifier
{
    Task NotifyOrganization(string organizationId);
}

public class AgentBrandingNotifier(
    IHubContext<AgentHub, IAgentHubClient> agentHub,
    IAgentHubSessionCache sessionCache,
    ILogger<AgentBrandingNotifier> logger) : IAgentBrandingNotifier
{
    public async Task NotifyOrganization(string organizationId)
    {
        try
        {
            var deviceIds = sessionCache.GetAllDevices()
                .Where(x => x.OrganizationID == organizationId)
                .Select(x => x.ID)
                .ToArray();
            var connectionIds = sessionCache.GetConnectionIdsByDeviceIds(deviceIds).ToList();
            if (connectionIds.Count == 0)
            {
                return;
            }
            await agentHub.Clients.Clients(connectionIds).BrandingChanged();
            logger.LogInformation("Branding changed for organization {orgId}; notified {count} agent(s).", organizationId, connectionIds.Count);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not notify agents about the branding change.");
        }
    }
}
