using System.Threading.Tasks;

namespace Monitaris.Agent.Interfaces;

/// <summary>
/// Reinstala o agente com o pacote atual do servidor. O servidor manda atualizar quando o agente
/// conecta desatualizado (e pelo botão "Atualizar agente"); o agente não decide sozinho.
/// </summary>
public interface IUpdater
{
    Task InstallLatestVersion();
}
