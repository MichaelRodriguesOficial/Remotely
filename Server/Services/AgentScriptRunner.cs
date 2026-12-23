using Microsoft.AspNetCore.SignalR;
using Monitaris.Server.Hubs;
using Monitaris.Shared;
using Monitaris.Shared.Enums;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Utilities;

namespace Monitaris.Server.Services;

/// <summary>
/// Envia um script salvo aos agentes online, sem depender de uma aba aberta no painel.
/// Quem chama já conferiu permissão e acesso aos dispositivos.
/// </summary>
public interface IAgentScriptRunner
{
    Task Send(IEnumerable<string> deviceIds, Guid savedScriptId, int scriptRunId, ScriptInputType inputType, string initiator);
}

public class AgentScriptRunner(
    IAgentHubSessionCache _agentSessionCache,
    IExpiringTokenService _expiringTokenService,
    IHubContext<AgentHub, IAgentHubClient> _agentHub) : IAgentScriptRunner
{
    public async Task Send(IEnumerable<string> deviceIds, Guid savedScriptId, int scriptRunId, ScriptInputType inputType, string initiator)
    {
        var connectionIds = _agentSessionCache.GetConnectionIdsByDeviceIds(deviceIds).ToArray();
        if (connectionIds.Length == 0)
        {
            return;
        }

        var authToken = _expiringTokenService.GetToken(Time.Now.AddMinutes(AppConstants.ScriptRunExpirationMinutes), deviceIds);
        await _agentHub.Clients.Clients(connectionIds).RunScript(savedScriptId, scriptRunId, initiator, inputType, authToken);
    }
}
