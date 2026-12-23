using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Monitaris.Server.Hubs;
using Monitaris.Shared.Interfaces;

namespace Monitaris.Server.Services;

/// <summary>
/// Mantém os agentes na versão que este servidor distribui (wwwroot/Content/AgentVersion.txt).
/// O servidor decide: quando um agente conecta desatualizado, e de tempos em tempos, manda ele se reinstalar
/// com o pacote atual. Funciona também com agentes antigos, que já sabem obedecer ao comando.
/// </summary>
public interface IAgentUpdater
{
    /// <summary>Versão de agente abaixo da distribuída por este servidor.</summary>
    bool IsOutdated(string? agentVersion);

    /// <summary>Agentes online e desatualizados agora.</summary>
    IReadOnlyList<string> GetOutdatedOnlineDeviceIds();

    /// <summary>Agente acabou de conectar: se estiver desatualizado, já recebe o comando.</summary>
    void AgentCameOnline(string deviceId);

    /// <summary>
    /// Botão "Atualizar agente": manda reinstalar agora, sem esperar a próxima rodada e mesmo que a versão
    /// já seja a atual (serve para consertar uma instalação). Devolve quantos estavam online.
    /// </summary>
    Task<int> UpdateNow(IEnumerable<string> deviceIds);
}

public class AgentUpdater : BackgroundService, IAgentUpdater
{
    /// <summary>Entre duas tentativas no mesmo computador: se a anterior falhou, tenta de novo depois disso.</summary>
    private static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(10);

    private readonly IHubContext<AgentHub, IAgentHubClient> _agentHub;
    private readonly IAgentHubSessionCache _agents;
    private readonly IRemoteControlSessionCache _remoteSessions;
    private readonly IUpgradeService _upgradeService;
    private readonly IDataService _dataService;
    private readonly ILogger<AgentUpdater> _logger;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastAttempt = new();
    private readonly SemaphoreSlim _wake = new(0);

    public AgentUpdater(
        IHubContext<AgentHub, IAgentHubClient> agentHub,
        IAgentHubSessionCache agents,
        IRemoteControlSessionCache remoteSessions,
        IUpgradeService upgradeService,
        IDataService dataService,
        ILogger<AgentUpdater> logger)
    {
        _agentHub = agentHub;
        _agents = agents;
        _remoteSessions = remoteSessions;
        _upgradeService = upgradeService;
        _dataService = dataService;
        _logger = logger;
    }

    public bool IsOutdated(string? agentVersion) =>
        Version.TryParse(agentVersion, out var version) &&
        version < _upgradeService.GetCurrentVersion();

    public IReadOnlyList<string> GetOutdatedOnlineDeviceIds() =>
        _agents.GetAllDevices()
            .Where(x => IsOutdated(x.AgentVersion))
            .Select(x => x.ID)
            .ToList();

    public void AgentCameOnline(string deviceId)
    {
        if (_agents.TryGetByDeviceId(deviceId, out var device) && IsOutdated(device.AgentVersion))
        {
            _wake.Release();
        }
    }

    public async Task<int> UpdateNow(IEnumerable<string> deviceIds)
    {
        var sent = 0;
        foreach (var deviceId in deviceIds.Distinct())
        {
            if (await SendUpdate(deviceId, "pedido no painel"))
            {
                sent++;
            }
        }
        return sent;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await UpdateOutdatedAgents();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erro ao atualizar agentes desatualizados.");
            }

            try
            {
                await _wake.WaitAsync(SweepInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Uma rodada: manda atualizar quem está online, desatualizado e livre. Pública para os testes.</summary>
    public async Task UpdateOutdatedAgents()
    {
        var settings = await _dataService.GetSettings();
        if (!settings.AutoUpdateAgents)
        {
            return;
        }

        foreach (var deviceId in GetOutdatedOnlineDeviceIds())
        {
            if (_lastAttempt.TryGetValue(deviceId, out var last) && DateTimeOffset.Now - last < RetryAfter)
            {
                continue;
            }

            // Reinstalar fecha o app de acesso: espera a sessão acabar e tenta na próxima rodada.
            if (HasRemoteSession(deviceId))
            {
                continue;
            }

            await SendUpdate(deviceId, "automático");
        }
    }

    private bool HasRemoteSession(string deviceId) =>
        _remoteSessions.Sessions.Any(x => x.DeviceId == deviceId && x.ViewerList.Count > 0);

    private async Task<bool> SendUpdate(string deviceId, string reason)
    {
        if (!_agents.TryGetConnectionId(deviceId, out var connectionId))
        {
            return false;
        }

        _lastAttempt[deviceId] = DateTimeOffset.Now;
        _agents.TryGetByDeviceId(deviceId, out var device);
        _logger.LogInformation(
            "Atualizando o agente de {device} ({version} -> {target}), {reason}.",
            device?.DeviceName ?? deviceId,
            device?.AgentVersion,
            _upgradeService.GetCurrentVersion(),
            reason);
        await _agentHub.Clients.Client(connectionId).ReinstallAgent();
        return true;
    }
}
