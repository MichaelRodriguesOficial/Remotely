using Monitaris.Shared.Enums;
using Monitaris.Shared.Models;

namespace Monitaris.Shared.Interfaces;
public interface IAgentHubClient
{
    Task ChangeWindowsSession(
        string viewerConnectionId,
        string sessionId,
        string accessKey,
        string userConnectionId,
        string requesterName,
        string orgName,
        string orgId,
        int targetSessionId);

    /// <summary>
    /// Sessão assistida (atalho ou ícone, como o usuário) que o técnico pediu para elevar: o agente confere o
    /// processo do app, abre a sessão como SYSTEM na mesma sessão do Windows e o visualizador reconecta.
    /// </summary>
    Task ElevateAttendedSession(
        string viewerConnectionId,
        string sessionId,
        string accessKey,
        string userConnectionId,
        string requesterName,
        string orgName,
        string orgId,
        int attendedProcessId);

    Task SendChatMessage(
        string senderName, 
        string message, 
        string orgName, 
        string orgId, 
        bool disconnected, 
        string senderConnectionId);

    /// <summary>Chat avulso completo (anexos, "digitando", "lida"). Só para agentes com o recurso "chat2".</summary>
    Task SendChatMessageV2(
        ChatMessage message,
        string orgName,
        string orgId,
        string senderConnectionId);

    Task InvokeCtrlAltDel();

    Task DeleteLogs();

    Task ExecuteCommand(
        ScriptingShell shell, 
        string command, 
        string authToken, 
        string senderUsername, 
        string senderConnectionId);

    Task ExecuteCommandFromApi(ScriptingShell shell,
            string authToken,
            string requestID,
            string command,
            string senderUsername);

    Task GetLogs(string senderConnectionId);

    Task GetPowerShellCompletions(
        string inputText, 
        int currentIndex, 
        CompletionIntent intent, 
        bool? forward, 
        string senderConnectionId);

    Task ReinstallAgent();

    Task UninstallAgent();

    Task RemoteControl(
        Guid sessionId, 
        string accessKey, 
        string userConnectionId, 
        string requesterName, 
        string orgName, 
        string orgId);

    Task RestartScreenCaster(
        string[] viewerIds, 
        string sessionId, 
        string accessKey, 
        string userConnectionId, 
        string requesterName, 
        string orgName, 
        string orgId);

    Task RunScript(
        Guid savedScriptId, 
        int scriptRunId, 
        string initiator, 
        ScriptInputType scriptInputType, 
        string authToken);

    /// <summary>
    /// Baixa os arquivos enviados pelo painel e salva no destino escolhido
    /// (ver <see cref="Monitaris.Shared.Models.FileTransferDestinations"/>). Responde com FileTransferResult.
    /// </summary>
    Task ReceiveFiles(
        string transferId,
        string[] fileIds,
        string requesterId,
        string expiringToken,
        string destination);

    Task TriggerHeartbeat();

    /// <summary>A Personalização (nome ou logo) mudou: o agente refaz atalhos, ícone e bandeja.</summary>
    Task BrandingChanged();

    /// <summary>Coleta o inventário de hardware e software e envia ao servidor.</summary>
    Task RequestInventory();

    /// <summary>Executa os testes da aba Diagnóstico e envia o resultado com ReportDiagnostics.</summary>
    Task RunDiagnostics(string runId, string[] tests);

    /// <summary>Executa um reparo da lista fechada <c>DiagnosticRepairs</c> e envia o resultado com ReportDiagnostics.</summary>
    Task RunRepair(string runId, string repairId, string? target);

    /// <summary>Interrompe o diagnóstico/reparo em andamento e desfaz um teste de memória agendado.</summary>
    Task CancelDiagnostics();

    /// <summary>
    /// Reinicia, desliga ou reinicia em modo de segurança com rede (<see cref="Monitaris.Shared.Protocol.PowerActionNames"/>)
    /// o computador com aviso ao usuário.
    /// </summary>
    Task PowerAction(string action, int delaySeconds);

    /// <summary>Eventos do Windows (ou do journal no Linux) para a aba Eventos. Resultado direto do agente.</summary>
    Task<Monitaris.Shared.Models.DeviceEventResult> GetEventLog(Monitaris.Shared.Models.DeviceEventQuery query, CancellationToken cancellationToken);

    Task WakeDevice(string macAddress);

    /// <summary>Processos em execução, com CPU medida durante <paramref name="cpuSampleMilliseconds"/>.</summary>
    Task<DeviceProcessList> GetProcesses(int cpuSampleMilliseconds, CancellationToken cancellationToken);

    /// <summary>
    /// Encerra o processo, se ainda tiver o nome esperado (o número pode ter sido reaproveitado).
    /// </summary>
    Task<DeviceCommandResult> KillProcess(int processId, string expectedName, bool entireTree, CancellationToken cancellationToken);

    Task<DeviceServiceList> GetServices(CancellationToken cancellationToken);

    /// <summary>Inicia, para ou reinicia (<see cref="Monitaris.Shared.Protocol.ServiceActions"/>) um serviço.</summary>
    Task<DeviceCommandResult> ControlService(string serviceName, string action, CancellationToken cancellationToken);

    /// <summary>Muda como o serviço inicia (<see cref="Monitaris.Shared.Protocol.ServiceStartupTypes"/>).</summary>
    Task<DeviceCommandResult> SetServiceStartup(string serviceName, string startupType, CancellationToken cancellationToken);

    /// <summary>Conteúdo de uma pasta (vazio = só os locais: unidades e pastas de usuário).</summary>
    Task<DeviceDirectoryListing> ListDirectory(string path, CancellationToken cancellationToken);

    Task<DeviceCommandResult> CreateFolder(string parentPath, string name, CancellationToken cancellationToken);

    Task<DeviceCommandResult> RenamePath(string path, string newName, CancellationToken cancellationToken);

    /// <summary>Exclui de vez (sem lixeira) os arquivos e pastas.</summary>
    Task<DeviceCommandResult> DeletePaths(string[] paths, CancellationToken cancellationToken);

    /// <summary>
    /// Envia o arquivo ao servidor (pasta vai compactada em .zip) com o token, para o técnico baixar.
    /// </summary>
    Task<DeviceFileDownload> UploadPathToServer(string path, string expiringToken, CancellationToken cancellationToken);

    /// <summary>
    /// Executa um pacote em segundo plano. O agente responde depois com DeployProgress e DeployReport.
    /// </summary>
    Task RunDeployment(Monitaris.Shared.Models.Deploy.DeployInstruction instruction);

    /// <summary>Interrompe a execução do pacote, se estiver rodando.</summary>
    Task CancelDeployment(string targetId);

    /// <summary>Subchaves e valores de uma chave do registro (vazio = raízes). Só Windows.</summary>
    Task<DeviceRegistryListing> GetRegistryKey(string path, CancellationToken cancellationToken);

    /// <summary>Busca nomes de chaves e valores (e, se pedido, os dados) abaixo da chave.</summary>
    Task<DeviceRegistrySearchResult> SearchRegistry(string path, string text, bool searchData, CancellationToken cancellationToken);

    /// <summary>Cria, renomeia, apaga ou grava chaves e valores. Guarda uma cópia .reg antes de apagar ou sobrescrever.</summary>
    Task<DeviceCommandResult> EditRegistry(DeviceRegistryEdit edit, CancellationToken cancellationToken);

    /// <summary>Exporta a chave (com as subchaves) em formato .reg.</summary>
    Task<DeviceRegistryExport> ExportRegistry(string path, CancellationToken cancellationToken);

    /// <summary>Posição pelo serviço de localização do Windows (opcionalmente ligando o serviço antes).</summary>
    Task<DeviceLocationReading> GetLocation(bool enableService, CancellationToken cancellationToken);

    /// <summary>Bloqueia as sessões abertas (volta para a tela de entrada).</summary>
    Task<DeviceCommandResult> LockDevice(CancellationToken cancellationToken);

    /// <summary>Liga ou desliga o modo perdido (mensagem na tela de entrada e sessões encerradas).</summary>
    Task<DeviceCommandResult> SetLostMode(LostModeRequest request, CancellationToken cancellationToken);

    /// <summary>Relatório de conformidade (e, se pedido, as senhas de recuperação do BitLocker).</summary>
    Task<DeviceComplianceReport> GetCompliance(bool includeRecoveryKeys, CancellationToken cancellationToken);

    /// <summary>Apaga dados (pastas ou restaurar de fábrica). Irreversível.</summary>
    Task<RemoteWipeResult> WipeDevice(RemoteWipeRequest request, CancellationToken cancellationToken);

    /// <summary>Contas locais, sessões abertas e perfis.</summary>
    Task<DeviceAccountsInfo> GetAccounts(CancellationToken cancellationToken);

    /// <summary>Cria, altera, troca a senha, desbloqueia ou exclui uma conta local; ou encerra uma sessão.</summary>
    Task<DeviceCommandResult> EditAccount(DeviceAccountEdit edit, CancellationToken cancellationToken);
}
