#nullable enable
namespace Monitaris.Shared.Models;

public class ConnectionInfo
{
    private string? _host;

    public string DeviceID { get; set; } = Guid.NewGuid().ToString();
    public string? Host
    {
        get
        {
            return _host?.Trim()?.TrimEnd('/');
        }
        set
        {
            _host = value?.Trim()?.TrimEnd('/');
        }
    }
    public string? OrganizationID { get; set; }
    public string? ServerVerificationToken { get; set; }

    /// <summary>Chave secreta deste computador, gerada pelo agente. Prova ao servidor que é ele mesmo.</summary>
    public string? AgentKey { get; set; }

    /// <summary>
    /// Grupo escolhido no instalador. O agente informa ao servidor na primeira conexão
    /// (o servidor só usa se o computador ainda não tiver grupo) e depois apaga daqui.
    /// </summary>
    public string? EnrollGroupId { get; set; }

    /// <summary>Tags escolhidas no instalador ("A, B"). Mesmo caminho do grupo: vão uma vez e saem daqui.</summary>
    public string? EnrollTags { get; set; }

}
