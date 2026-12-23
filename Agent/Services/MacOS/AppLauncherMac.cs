using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR.Client;
using Monitaris.Agent.Interfaces;

namespace Monitaris.Agent.Services.MacOS;

public class AppLauncherMac : IAppLauncher
{

    public async Task<int> LaunchChatService(string pipeName, string userConnectionId, string requesterName, string orgName, string orgId, HubConnection hubConnection)
    {
        await hubConnection.SendAsync("DisplayMessage", "O controle remoto e o chat ainda não funcionam no macOS. Inventário, scripts, terminal e deploy funcionam.", "Ainda não disponível no macOS", "bg-warning", userConnectionId);
        return 0;
    }

    public async Task LaunchRemoteControl(int targetSessionId, string sessionId, string accessKey, string userConnectionId, string requesterName, string orgName, string orgId, HubConnection hubConnection)
    {
        await hubConnection.SendAsync("DisplayMessage", "O controle remoto e o chat ainda não funcionam no macOS. Inventário, scripts, terminal e deploy funcionam.", "Ainda não disponível no macOS", "bg-warning", userConnectionId);
    }

    public async Task RestartScreenCaster(string[] viewerIds, string sessionId, string accessKey, string userConnectionId, string requesterName, string orgName, string orgId, HubConnection hubConnection, int targetSessionID = -1)
    {
        await hubConnection.SendAsync("DisplayMessage", "O controle remoto e o chat ainda não funcionam no macOS. Inventário, scripts, terminal e deploy funcionam.", "Ainda não disponível no macOS", "bg-warning", userConnectionId);
    }
}
