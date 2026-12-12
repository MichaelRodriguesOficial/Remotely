using Remotely.Shared.Models;
using Remotely.Shared.Models.Inventory;
using Remotely.Shared.Models.Diagnostics;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Remotely.Server.Data;
using Remotely.Server.Extensions;
using Remotely.Server.Models;
using Remotely.Shared;
using Remotely.Shared.Dtos;
using Remotely.Shared.Entities;
using Remotely.Shared.Helpers;
using Remotely.Shared.Utilities;
using Remotely.Shared.ViewModels;
using System.Text.Json;
using System.Collections.Concurrent;

namespace Remotely.Server.Services;

// TODO: Separate this into domain-specific services.
public interface IDataService
{
    Task AddAlert(string deviceId, string organizationId, string alertMessage, string? details = null);

    Task<Result<DeviceGroup>> AddDeviceGroup(string orgId, DeviceGroup deviceGroup);
    Task<Result> AddDeviceToGroup(string deviceId, string groupId);
    Task<Result<InviteLink>> AddInvite(string orgId, InviteViewModel invite);

    Task<Result<Device>> AddOrUpdateDevice(DeviceClientDto device);

    /// <summary>Esquece a chave do agente: o próximo agente que conectar com este ID registra a dele.</summary>
    Task<Result> ResetAgentKey(string orgId, string deviceId);

    /// <summary>Computadores da organização que ainda não registraram chave (agente antigo).</summary>
    Task<int> CountDevicesWithoutAgentKey(string? orgId = null);

    Task<DeviceInventoryRecord?> GetDeviceInventory(string deviceId);

    /// <summary>Registra uma execução de diagnóstico e mantém só as 20 mais recentes do dispositivo.</summary>
    Task<DeviceDiagnosticRun> CreateDiagnosticRun(string deviceId, string? requestedBy, IReadOnlyCollection<string> tests);

    Task<Result<DeviceDiagnosticRun>> UpdateDiagnosticRun(string deviceId, DiagnosticReport report);

    Task<List<DeviceDiagnosticRun>> GetDiagnosticRuns(string deviceId, int take = 20);

    /// <summary>Diagnóstico ou reparo ainda em andamento no dispositivo (null se nenhum).</summary>
    Task<DeviceDiagnosticRun?> GetActiveDiagnosticRun(string deviceId);

    /// <summary>Encerra as execuções abertas do dispositivo como canceladas. Devolve quantas foram canceladas.</summary>
    Task<int> CancelDiagnosticRuns(string deviceId, string? canceledBy);

    /// <summary>Início do último diagnóstico (não reparo) de cada dispositivo.</summary>
    Task<Dictionary<string, DateTimeOffset>> GetLastDiagnosticTimes(IReadOnlyCollection<string> deviceIds);

    /// <summary>
    /// Situação de cada dispositivo pelos diagnósticos mais recentes: o resultado mais novo de
    /// cada teste (um re-teste de disco não apaga o problema que o teste de sistema achou antes).
    /// </summary>
    Task<Dictionary<string, DeviceDiagnosticSummary>> GetDiagnosticSummaries(IReadOnlyCollection<string> deviceIds);

    /// <summary>
    /// IDs dos dispositivos (entre os informados) cujo inventário contém o texto
    /// (softwares, IPs, componentes...). Sem diferenciar maiúsculas.
    /// </summary>
    Task<HashSet<string>> SearchDeviceInventories(IReadOnlyCollection<string> deviceIds, string text);

    Task<Result<Device>> SaveDeviceInventory(string deviceId, DeviceInventory inventory, string json);

    Task<Result> UpdateDeviceAsset(string deviceId, string? assetTag, string? location);

    Task<Result> AddOrUpdateSavedScript(SavedScript script, string userId);

    Task AddOrUpdateScriptSchedule(ScriptSchedule schedule);

    Task<Result<ScriptResult>> AddScriptResult(ScriptResultDto dto);
    Task<Result> AddScriptResultToScriptRun(string scriptResultId, int scriptRunId);

    Task AddScriptRun(ScriptRun scriptRun);

    Task<string> AddSharedFile(IBrowserFile file, string organizationId, Action<double, string> progressCallback);

    Task<string> AddSharedFile(IFormFile file, string organizationId);

    bool AddUserToDeviceGroup(string orgId, string groupId, string userName, out string resultMessage);

    /// <summary>
    /// Dá ou tira o administrador da organização. Só um SuperAdmin mexe num SuperAdmin, e a organização
    /// nunca fica sem administrador.
    /// </summary>
    Task<Result> ChangeUserIsAdmin(string organizationId, string targetUserId, bool isAdmin, bool actorIsServerAdmin = false);

    Task CleanupOldRecords();

    Task<Result<ApiToken>> CreateApiToken(string userName, string tokenName, string secretHash, string? scopes = null, DateTimeOffset? expiresAt = null);

    /// <summary>Muda permissões, validade e se a chave está ativa.</summary>
    Task<Result> UpdateApiToken(string userName, string tokenId, string? scopes, DateTimeOffset? expiresAt, bool disabled);

    Task<Result<Device>> CreateDevice(DeviceSetupOptions options);

    Task<Result> CreateUser(string userEmail, bool isAdmin, string organizationId, UserProfileModel? profile = null);

    /// <summary>Atualiza o cadastro (nome, telefone, endereço...) de um usuário da organização. Retorna os campos que mudaram.</summary>
    Task<Result<List<string>>> UpdateUserProfile(string orgId, string targetUserId, UserProfileModel profile, bool includeAdminFields);

    /// <summary>Marca o último acesso ao painel (chamado ao entrar).</summary>
    Task SetLastLogin(string userId);

    /// <summary>Usuário pelo ID, sem rastreamento (null se não existe).</summary>
    Task<RemotelyUser?> GetUserById(string userId);

    /// <summary>Marca quando a senha foi definida (início da validade da política de senha).</summary>
    Task SetPasswordChangedAt(string userId, DateTimeOffset when);

    /// <summary>Liga ou desliga "ver computadores sem grupo" para usuários da organização.</summary>
    Task SetSeeUngroupedDevices(string orgId, IReadOnlyCollection<string> userIds, bool value);

    /// <summary>
    /// Coloca os computadores num grupo (ou tira de todos, com <paramref name="groupId"/> vazio). Quem não é
    /// administrador só move computadores que enxerga, para grupos dos quais participa. Retorna quantos mudaram.
    /// </summary>
    Task<Result<int>> MoveDevicesToGroup(RemotelyUser user, IReadOnlyCollection<string> deviceIds, string? groupId);

    /// <summary>Tags do cadastro da organização, com quantos computadores (que o usuário enxerga) têm cada uma.</summary>
    Task<List<(string Tag, int Count)>> GetDeviceTagUsage(RemotelyUser user);

    /// <summary>Adiciona e/ou tira tags dos computadores (só administradores; só tags do cadastro para pôr). Devolve quantos mudaram.</summary>
    Task<Result<int>> ChangeDeviceTags(RemotelyUser user, IReadOnlyCollection<string> deviceIds, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove);

    /// <summary>
    /// Cadastro de tags da organização. Na primeira vez (cadastro vazio), as tags que já estão nos
    /// computadores entram sozinhas no cadastro.
    /// </summary>
    Task<List<OrganizationTag>> GetOrganizationTags(string orgId);

    /// <summary>Quantos computadores da organização têm cada tag (sem diferenciar maiúsculas).</summary>
    Task<Dictionary<string, int>> GetTagDeviceCounts(string orgId);

    /// <summary>Tags que estão nos computadores mas não no cadastro (de antes do cadastro ou da API).</summary>
    Task<List<(string Tag, int Count)>> GetUncatalogedDeviceTags(string orgId);

    /// <summary>Cria (ID vazio ou desconhecido) ou altera uma tag. Renomear troca o nome em todos os computadores.</summary>
    Task<Result<OrganizationTag>> SaveOrganizationTag(string orgId, OrganizationTag tag);

    /// <summary>Exclui a tag do cadastro e a tira de todos os computadores. Devolve quantos computadores mudaram.</summary>
    Task<Result<int>> DeleteOrganizationTag(string orgId, string tagId);

    /// <summary>Tira uma tag fora do cadastro de todos os computadores da organização.</summary>
    Task<Result<int>> RemoveTagFromAllDevices(string orgId, string tag);

    /// <summary>Só as tags que existem no cadastro, com a grafia do cadastro (as outras são ignoradas).</summary>
    Task<List<string>> KeepCatalogTags(string orgId, IEnumerable<string> tags);

    /// <summary>Salva nome e regras de acesso remoto do grupo de uma vez.</summary>
    Task<Result> UpdateDeviceGroup(string orgId, DeviceGroup changes);

    /// <summary>Quantos computadores há em cada grupo (chave vazia = sem grupo).</summary>
    Dictionary<string, int> CountDevicesByGroup(string orgId);

    Task DeleteAlert(Alert alert);

    Task DeleteAllAlerts(string orgId, string? userName = null);

    Task<Result> DeleteApiToken(string userName, string tokenId);

    Task<Result> DeleteDeviceGroup(string orgId, string deviceGroupId);

    /// <summary>Aceite do usuário (null = padrão do servidor) e aviso de sessões do grupo.</summary>
    Task<Result> UpdateDeviceGroupRemoteSettings(string orgId, string deviceGroupId, string? consent, bool notifyRemoteSessions, int? autoAcceptSeconds = null);

    Task<Result> UpdateDeviceGroupSessionSettings(string orgId, string deviceGroupId, string? privacyScreen, bool recordSessions);

    Task<Result> DeleteInvite(string orgId, string inviteId);

    Task DeleteSavedScript(Guid scriptId);

    Task DeleteScriptSchedule(int scriptScheduleId);

    Task<Result> DeleteUser(string orgId, string targetUserId);

    /// <summary>
    /// Quem pode excluir quem: só administradores (ou SuperAdmin) da organização; ninguém exclui a si
    /// mesmo; só SuperAdmin exclui outro SuperAdmin; o último administrador não pode ser excluído.
    /// </summary>
    Task<Result> CheckUserDeletion(string orgId, string? actorUserId, string targetUserId);

    /// <summary>
    /// Apaga a organização e tudo dela (computadores, usuários, grupos, scripts, histórico...).
    /// Mandar os agentes se desinstalarem é com quem chama (ver OrganizationRemover).
    /// </summary>
    Task<Result<int>> DeleteOrganization(string orgId);

    void DeviceDisconnected(string deviceId);

    bool DoesUserExist(string userName);

    bool DoesUserHaveAccessToDevice(string deviceId, RemotelyUser remotelyUser);

    bool DoesUserHaveAccessToDevice(string deviceId, string remotelyUserId);

    string[] FilterDeviceIdsByUserPermission(string[] deviceIds, RemotelyUser remotelyUser);

    string[] FilterUsersByDevicePermission(IEnumerable<string> userIds, string deviceId);

    Task<Result<Alert>> GetAlert(string alertId);

    Alert[] GetAlerts(string userId);

    ApiToken[] GetAllApiTokens(string userId);

    ScriptResult[] GetAllCommandResults(string orgId);

    ScriptResult[] GetAllCommandResultsForUser(string orgId, string userName, string deviceId);

    Device[] GetAllDevices(string orgId);

    InviteLink[] GetAllInviteLinks(string organizationId);

    ScriptResult[] GetAllScriptResults(string orgId, string deviceId);

    RemotelyUser[] GetAllUsersForServer();

    Task<RemotelyUser[]> GetAllUsersInOrganization(string orgId);

    Task<Result<ApiToken>> GetApiKey(string keyId);

    Task<Result<BrandingInfo>> GetBrandingInfo(string organizationId);

    Task<Result<Organization>> GetDefaultOrganization();

    Task<Result<Device>> GetDevice(
          string deviceId);

    Task<Result<Device>> GetDevice(string orgId, string deviceId);

    Task<Result<DeviceGroup>> GetDeviceGroup(
        string deviceGroupId,
        bool includeDevices = false,
        bool includeUsers = false);

    DeviceGroup[] GetDeviceGroups(string username);

    DeviceGroup[] GetDeviceGroupsForOrganization(string organizationId);

    List<Device> GetDevices(IEnumerable<string> deviceIds);

    Device[] GetDevicesForUser(string userName);

    Task<Result<Organization>> GetOrganizationById(string organizationId);

    Task<Result<Organization>> GetOrganizationByUserName(string userName);

    int GetOrganizationCount();
    Task<int> GetOrganizationCountAsync();

    Task<Result<string>> GetOrganizationNameById(string organizationId);

    Task<Result<string>> GetOrganizationNameByUserName(string userName);

    Task<IEnumerable<ScriptRun>> GetPendingScriptRuns(string deviceId);

    Task<List<SavedScript>> GetQuickScripts(string userId);

    Task<Result<SavedScript>> GetSavedScript(Guid scriptId);

    Task<Result<SavedScript>> GetSavedScript(string userId, Guid scriptId);

    Task<List<SavedScript>> GetSavedScriptsWithoutContent(string userId, string organizationId);

    Task<Result<ScriptResult>> GetScriptResult(string resultId);

    Task<Result<ScriptResult>> GetScriptResult(string resultId, string orgId);

    Task<List<ScriptSchedule>> GetScriptSchedules(string organizationId);

    Task<List<ScriptSchedule>> GetScriptSchedulesDue();

    List<string> GetServerAdmins();

    Task<SettingsModel> GetSettings();

    Task<Result<SharedFile>> GetSharedFiled(string fileId);

    /// <summary>Arquivos enviados sem organização (pelo app do usuário) passam a ser da organização informada.</summary>
    Task ClaimSharedFiles(IEnumerable<string> fileIds, string organizationId);

    int GetTotalDevices();

    Task<Result<RemotelyUser>> GetUserByName(
        string userName);

    Task<Result> JoinViaInvitation(string userName, string inviteId);

    void RemoveDevices(string[] deviceIds);

    Task<bool> RemoveUserFromDeviceGroup(string orgId, string groupId, string userId);

    Task<Result> RenameApiToken(string userName, string tokenId, string tokenName);

    Task ResetBranding(string organizationId);

    /// <summary>Textos e cor do pedido de acesso e do painel da sessão (vazio = padrão).</summary>
    Task UpdateBrandingTexts(string organizationId, BrandingInfo texts);

    Task SaveSettings(SettingsModel settings);

    Task SetAllDevicesNotOnline();

    Task SetIsDefaultOrganization(string orgId, bool isDefault);

    /// <summary>Resumo de cada organização do servidor (Configuração › Visão geral).</summary>
    Task<List<OrganizationSummary>> GetOrganizationSummaries();

    Task SetIsServerAdmin(string targetUserId, bool isServerAdmin, string callerUserId);

    void SetServerVerificationToken(string deviceId, string verificationToken);

    Task UpdateBrandingInfo(
        string organizationId,
        string productName,
        byte[] iconBytes);

    /// <summary>Tira o ícone enviado (volta ao do Remotely) e desliga o logotipo do painel.</summary>
    Task RemoveBrandingIcon(string organizationId);

    Task<Result<Device>> UpdateDevice(DeviceSetupOptions deviceOptions, string organizationId);

    Task UpdateDevice(string deviceId, string? tag, string? alias, string? deviceGroupId, string? notes);

    Task<Result> UpdateOrganizationName(string orgId, string newName);

    Task UpdateTags(string deviceID, string tags);

    Task<Result> UpdateUserOptions(string userName, RemotelyUserOptions options);
    Task<bool> ValidateApiKey(string keyId, string apiSecret, string requestPath, string remoteIP);
}

public class DataService : IDataService
{
    private readonly IAppDbFactory _appDbFactory;
    private readonly IHostEnvironment _hostEnvironment;
    private readonly ILogger<DataService> _logger;

    public DataService(
        IHostEnvironment hostEnvironment,
        IAppDbFactory appDbFactory,
        ILogger<DataService> logger)
    {
        _hostEnvironment = hostEnvironment;
        _appDbFactory = appDbFactory;
        _logger = logger;
    }

    public async Task AddAlert(string deviceId, string organizationId, string alertMessage, string? details = null)
    {
        using var dbContext = _appDbFactory.GetContext();

        var users = dbContext.Users
           .Include(x => x.Alerts)
           .Where(x => x.OrganizationID == organizationId);

        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            var filteredUserIDs = FilterUsersByDevicePermissionInternal(
                dbContext,
                users.Select(x => x.Id),
                deviceId);

            users = users.Where(x => filteredUserIDs.Contains(x.Id));
        }

        await users.ForEachAsync(x =>
        {
            var alert = new Alert()
            {
                CreatedOn = DateTimeOffset.Now,
                DeviceID = deviceId,
                Message = alertMessage,
                OrganizationID = organizationId,
                Details = details
            };
            x.Alerts ??= new List<Alert>();
            x.Alerts.Add(alert);
        });

        await dbContext.SaveChangesAsync();
    }

    public async Task<Result<DeviceGroup>> AddDeviceGroup(string orgId, DeviceGroup deviceGroup)
    {
        using var dbContext = _appDbFactory.GetContext();

        var organization = dbContext.Organizations
            .Include(x => x.DeviceGroups)
            .FirstOrDefault(x => x.ID == orgId);

        if (organization is null)
        {
            return Result.Fail<DeviceGroup>("Organization not found.");
        }

        if (dbContext.DeviceGroups.Any(x =>
            x.OrganizationID == orgId &&
            x.Name.ToLower() == deviceGroup.Name.ToLower()))
        {
            return Result.Fail<DeviceGroup>("Device group already exists.");
        }

        dbContext.Attach(deviceGroup);
        deviceGroup.Organization = organization;
        deviceGroup.OrganizationID = orgId;

        organization.DeviceGroups ??= new List<DeviceGroup>();
        organization.DeviceGroups.Add(deviceGroup);
        await dbContext.SaveChangesAsync();
        return Result.Ok(deviceGroup);
    }

    public async Task<Result> AddDeviceToGroup(string deviceId, string groupId)
    {
        using var context = _appDbFactory.GetContext();
        var device = await context.Devices.FirstOrDefaultAsync(x => x.ID == deviceId);

        if (device is null)
        {
            return Result.Fail("Device not found.");
        }

        var group = await context.DeviceGroups.FirstOrDefaultAsync(x => 
            x.OrganizationID == device.OrganizationID &&
            x.ID == groupId);

        if (group is null)
        {
            return Result.Fail("Group not found.");
        }

        group.Devices ??= new();
        group.Devices.Add(device);
        device.DeviceGroup = group;
        device.DeviceGroupID = group.ID;
        await context.SaveChangesAsync();

        return Result.Ok();
    }

    public async Task<Result<InviteLink>> AddInvite(string orgId, InviteViewModel invite)
    {
        using var dbContext = _appDbFactory.GetContext();

        var organization = dbContext.Organizations
            .Include(x => x.InviteLinks)
            .FirstOrDefault(x => x.ID == orgId);

        if (organization is null)
        {
            return Result.Fail<InviteLink>("Organização não encontrada.");
        }

        // Um convite por e-mail: convidar de novo troca o anterior (e renova a validade).
        var email = invite.InvitedUser?.Trim().ToLower();
        var previous = organization.InviteLinks?.Where(x => x.InvitedUser == email).ToList() ?? [];
        foreach (var old in previous)
        {
            organization.InviteLinks!.Remove(old);
            dbContext.InviteLinks.Remove(old);
        }

        var inviteLink = new InviteLink()
        {
            InvitedUser = email,
            DateSent = DateTimeOffset.Now,
            IsAdmin = invite.IsAdmin,
            Organization = organization,
            OrganizationID = organization.ID,
        };

        organization.InviteLinks ??= new List<InviteLink>();
        organization.InviteLinks.Add(inviteLink);
        await dbContext.SaveChangesAsync();
        return Result.Ok(inviteLink);
    }

    public async Task<Result<Device>> AddOrUpdateDevice(DeviceClientDto deviceDto)
    {
        using var dbContext = _appDbFactory.GetContext();

        var device = await dbContext.Devices.FindAsync(deviceDto.ID);
        var requireKey = (await dbContext.GetAppSettings()).RequireAgentKey;
        var keyHash = AgentKeys.Hash(deviceDto.AgentKey);

        if (device is null)
        {
            if (keyHash is null && requireKey)
            {
                _logger.LogWarning("Device {deviceId} ({deviceName}) refused: agent without key.", deviceDto.ID, deviceDto.DeviceName);
                return Result.Fail<Device>(AgentKeyRejected);
            }

            device = new Device
            {
                OrganizationID = deviceDto.OrganizationID,
                ID = deviceDto.ID,
                AgentKeyHash = keyHash
            };
            await dbContext.Devices.AddAsync(device);
        }
        else if (!string.IsNullOrEmpty(device.AgentKeyHash))
        {
            // Computador já registrado: só conecta quem tem a chave dele.
            if (!AgentKeys.Matches(device.AgentKeyHash, deviceDto.AgentKey))
            {
                _logger.LogWarning(
                    "Device {deviceId} ({deviceName}) refused: wrong or missing agent key. IP: {ip}.",
                    deviceDto.ID, device.DeviceName, deviceDto.PublicIP);

                // Um alerta por hora por computador (o agente tenta de novo a cada poucos segundos).
                var now = DateTimeOffset.Now;
                if (!_agentKeyAlerts.TryGetValue(device.ID, out var last) || now - last > TimeSpan.FromHours(1))
                {
                    _agentKeyAlerts[device.ID] = now;
                    await AddAlert(
                        device.ID,
                        device.OrganizationID,
                        $"Conexão recusada: um agente tentou entrar como {device.DeviceName} sem a chave deste computador.",
                        $"IP de origem: {deviceDto.PublicIP}. Se o computador foi reinstalado ou restaurado, use " +
                        "\"Redefinir chave do agente\" nos detalhes dele. Se não, pode ser outra máquina se passando por ele.");
                }
                return Result.Fail<Device>(AgentKeyRejected);
            }
        }
        else if (keyHash is not null)
        {
            // Primeiro contato com chave (agente atualizado ou chave redefinida): registra.
            device.AgentKeyHash = keyHash;
            _logger.LogInformation("Agent key registered for device {deviceId} ({deviceName}).", device.ID, device.DeviceName);
        }
        else if (requireKey)
        {
            _logger.LogWarning("Device {deviceId} ({deviceName}) refused: agent without key.", deviceDto.ID, device.DeviceName);
            return Result.Fail<Device>(AgentKeyRejected);
        }

        device.CurrentUser = deviceDto.CurrentUser;
        device.CurrentUserGivenName = Truncate(deviceDto.CurrentUserGivenName, 100);
        device.CurrentUserSurname = Truncate(deviceDto.CurrentUserSurname, 100);
        device.DeviceName = deviceDto.DeviceName;
        device.Drives = deviceDto.Drives;
        device.CpuUtilization = deviceDto.CpuUtilization;
        device.UsedMemory = deviceDto.UsedMemory;
        device.UsedStorage = deviceDto.UsedStorage;
        device.Is64Bit = deviceDto.Is64Bit;
        device.IsOnline = true;
        device.OSArchitecture = deviceDto.OSArchitecture;
        device.OSDescription = deviceDto.OSDescription;
        device.Platform = deviceDto.Platform;
        device.ProcessorCount = deviceDto.ProcessorCount;
        device.PublicIP = deviceDto.PublicIP;
        device.TotalMemory = deviceDto.TotalMemory;
        device.TotalStorage = deviceDto.TotalStorage;
        device.AgentVersion = deviceDto.AgentVersion;
        device.MacAddresses = deviceDto.MacAddresses ?? Array.Empty<string>();
        device.LastOnline = DateTimeOffset.Now;

        // Grupo e tags escolhidos no instalador (o agente manda só até a primeira conexão dar certo).
        // O grupo só vale se o computador ainda não tiver um (não tira de um grupo escolhido no painel);
        // as tags somam às que ele já tem.
        if (!string.IsNullOrWhiteSpace(deviceDto.EnrollGroupId) &&
            string.IsNullOrEmpty(device.DeviceGroupID) &&
            await dbContext.DeviceGroups.AnyAsync(x => x.ID == deviceDto.EnrollGroupId && x.OrganizationID == device.OrganizationID))
        {
            device.DeviceGroupID = deviceDto.EnrollGroupId;
        }
        if (!string.IsNullOrWhiteSpace(deviceDto.EnrollTags) && !string.IsNullOrEmpty(device.OrganizationID))
        {
            // Só tags do cadastro (um link de instalação mexido à mão não cria tag).
            var enrollTags = await KeepCatalogTags(device.OrganizationID, DeviceTags.Parse(deviceDto.EnrollTags));
            if (enrollTags.Count > 0)
            {
                device.Tags = DeviceTags.Add(device.Tags, enrollTags);
            }
        }

        if (_hostEnvironment.IsDevelopment() && dbContext.Organizations.Any())
        {
            var org = await dbContext.Organizations.FirstAsync();
            device.Organization = org;
            device.OrganizationID = org.ID;
        }

        if (!await dbContext.Organizations.AnyAsync(x => x.ID == device.OrganizationID))
        {
            _logger.LogInformation(
                "Unable to add device {deviceName} because organization {organizationID}" +
                "does not exist.  Device ID: {ID}.",
                device.DeviceName,
                device.OrganizationID,
                device.ID);

            return Result.Fail<Device>("Organization does not exist.");
        }

        await dbContext.SaveChangesAsync();
        return Result.Ok(device);
    }

    public const string AgentKeyRejected = "AgentKeyRejected";
    private static readonly ConcurrentDictionary<string, DateTimeOffset> _agentKeyAlerts = new();

    public async Task<Result> ResetAgentKey(string orgId, string deviceId)
    {
        using var dbContext = _appDbFactory.GetContext();
        var device = await dbContext.Devices.FirstOrDefaultAsync(x => x.ID == deviceId && x.OrganizationID == orgId);
        if (device is null)
        {
            return Result.Fail("Computador não encontrado.");
        }

        device.AgentKeyHash = null;
        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<int> CountDevicesWithoutAgentKey(string? orgId = null)
    {
        using var dbContext = _appDbFactory.GetContext();
        return await dbContext.Devices
            .Where(x => orgId == null || x.OrganizationID == orgId)
            .CountAsync(x => x.AgentKeyHash == null || x.AgentKeyHash == "");
    }

    public async Task<DeviceInventoryRecord?> GetDeviceInventory(string deviceId)
    {
        using var dbContext = _appDbFactory.GetContext();
        return await dbContext.DeviceInventories
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.DeviceID == deviceId);
    }

    public async Task<DeviceDiagnosticRun> CreateDiagnosticRun(string deviceId, string? requestedBy, IReadOnlyCollection<string> tests)
    {
        using var dbContext = _appDbFactory.GetContext();

        var run = new DeviceDiagnosticRun
        {
            DeviceID = deviceId,
            RequestedBy = Truncate(requestedBy, 256),
            Tests = Truncate(string.Join(',', tests), 500) ?? string.Empty,
            StartedAt = DateTimeOffset.Now,
            Status = nameof(DiagnosticStatus.Running)
        };
        await dbContext.DeviceDiagnosticRuns.AddAsync(run);
        await dbContext.SaveChangesAsync();

        var old = await dbContext.DeviceDiagnosticRuns
            .Where(x => x.DeviceID == deviceId)
            .OrderByDescending(x => x.StartedAt)
            .Skip(20)
            .ToListAsync();
        if (old.Count > 0)
        {
            dbContext.DeviceDiagnosticRuns.RemoveRange(old);
            await dbContext.SaveChangesAsync();
        }

        return run;
    }

    public async Task<Result<DeviceDiagnosticRun>> UpdateDiagnosticRun(string deviceId, DiagnosticReport report)
    {
        using var dbContext = _appDbFactory.GetContext();

        var run = await dbContext.DeviceDiagnosticRuns
            .FirstOrDefaultAsync(x => x.ID == report.RunId && x.DeviceID == deviceId);
        if (run is null)
        {
            return Result.Fail<DeviceDiagnosticRun>("Diagnostic run not found.");
        }

        // Depois de concluída, a execução não muda mais (evita reescrever o histórico
        // e disparar o re-teste automático mais de uma vez).
        if (run.FinishedAt is not null)
        {
            return Result.Fail<DeviceDiagnosticRun>("Diagnostic run already completed.");
        }

        // Só aceita os testes que foram pedidos.
        var requested = run.Tests.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        report.Tests = report.Tests.Where(x => requested.Contains(x.Id)).ToList();
        report.StartedAt = run.StartedAt;

        if (report.Completed)
        {
            report.FinishedAt ??= DateTimeOffset.Now;
            run.FinishedAt = report.FinishedAt;
        }

        run.Status = report.Completed ? report.OverallStatus.ToString() : nameof(DiagnosticStatus.Running);
        run.Data = DiagnosticSerializer.ToJson(report);
        await dbContext.SaveChangesAsync();
        return Result.Ok(run);
    }

    public async Task<List<DeviceDiagnosticRun>> GetDiagnosticRuns(string deviceId, int take = 20)
    {
        using var dbContext = _appDbFactory.GetContext();
        return await dbContext.DeviceDiagnosticRuns
            .AsNoTracking()
            .Where(x => x.DeviceID == deviceId)
            .OrderByDescending(x => x.StartedAt)
            .Take(take)
            .ToListAsync();
    }

    public async Task<DeviceDiagnosticRun?> GetActiveDiagnosticRun(string deviceId)
    {
        using var dbContext = _appDbFactory.GetContext();
        var latest = await dbContext.DeviceDiagnosticRuns
            .AsNoTracking()
            .Where(x => x.DeviceID == deviceId)
            .OrderByDescending(x => x.StartedAt)
            .Select(x => new { x.ID, x.Tests, x.StartedAt, x.FinishedAt, HasData = x.Data != null })
            .FirstOrDefaultAsync();

        if (latest is null ||
            !DiagnosticRunRules.IsActive(latest.Tests, latest.HasData, latest.StartedAt, latest.FinishedAt, superseded: false, DateTimeOffset.Now))
        {
            return null;
        }

        return await dbContext.DeviceDiagnosticRuns.AsNoTracking().FirstOrDefaultAsync(x => x.ID == latest.ID);
    }

    public async Task<int> CancelDiagnosticRuns(string deviceId, string? canceledBy)
    {
        using var dbContext = _appDbFactory.GetContext();
        var open = await dbContext.DeviceDiagnosticRuns
            .Where(x => x.DeviceID == deviceId && x.FinishedAt == null)
            .ToListAsync();

        var now = DateTimeOffset.Now;
        var reason = string.IsNullOrWhiteSpace(canceledBy) ? "Cancelado." : $"Cancelado por {canceledBy}.";
        foreach (var run in open)
        {
            var report = DiagnosticSerializer.FromJson(run.Data) ?? new DiagnosticReport
            {
                RunId = run.ID,
                StartedAt = run.StartedAt,
                Tests = run.Tests.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(id => new DiagnosticTestResult
                    {
                        Id = id,
                        Name = DiagnosticTests.Get(id)?.Name ?? DiagnosticRepairs.FromTestId(id)?.Name ?? id,
                        Status = DiagnosticStatus.Pending
                    })
                    .ToList()
            };

            foreach (var test in report.Tests.Where(x => x.Status is DiagnosticStatus.Pending or DiagnosticStatus.Running))
            {
                test.Status = DiagnosticStatus.Canceled;
                test.Summary = reason;
                test.FinishedAt = now;
            }

            report.Completed = true;
            report.FinishedAt = now;
            run.FinishedAt = now;
            run.Status = nameof(DiagnosticStatus.Canceled);
            run.Data = DiagnosticSerializer.ToJson(report);
        }

        await dbContext.SaveChangesAsync();
        return open.Count;
    }

    public async Task<Dictionary<string, DateTimeOffset>> GetLastDiagnosticTimes(IReadOnlyCollection<string> deviceIds)
    {
        if (deviceIds.Count == 0)
        {
            return [];
        }

        using var dbContext = _appDbFactory.GetContext();
        var rows = await dbContext.DeviceDiagnosticRuns
            .AsNoTracking()
            .Where(x => deviceIds.Contains(x.DeviceID) && !x.Tests.StartsWith(DiagnosticRepairs.Prefix))
            .Select(x => new { x.DeviceID, x.StartedAt })
            .ToListAsync();

        return rows
            .GroupBy(x => x.DeviceID)
            .ToDictionary(x => x.Key, x => x.Max(y => y.StartedAt));
    }

    // Execuções concluídas não mudam: o resultado de cada teste pode ficar em memória.
    private static readonly ConcurrentDictionary<string, Dictionary<string, (string Name, DiagnosticStatus Status, string? Summary, int? Score)>> _diagnosticTestCache = new();

    public async Task<Dictionary<string, DeviceDiagnosticSummary>> GetDiagnosticSummaries(IReadOnlyCollection<string> deviceIds)
    {
        var summaries = new Dictionary<string, DeviceDiagnosticSummary>();
        if (deviceIds.Count == 0)
        {
            return summaries;
        }

        using var dbContext = _appDbFactory.GetContext();
        var rows = await dbContext.DeviceDiagnosticRuns
            .AsNoTracking()
            .Where(x => deviceIds.Contains(x.DeviceID))
            .Select(x => new { x.ID, x.DeviceID, x.StartedAt, x.FinishedAt, x.Status, x.Tests, x.RequestedBy, HasData = x.Data != null })
            .ToListAsync();

        var since = DateTimeOffset.Now.AddDays(-60);
        var now = DateTimeOffset.Now;
        var allTests = DiagnosticTests.All.Select(x => x.Id).ToHashSet();

        foreach (var device in rows.GroupBy(x => x.DeviceID))
        {
            var ordered = device.OrderByDescending(x => x.StartedAt).ToList();

            // Diagnóstico em andamento (o agente responde em segundos; depois de 20 min é abandonado).
            // Só a execução mais recente pode estar em andamento (uma mais nova encerra as antigas).
            var latest = ordered[0];
            var latestActive = DiagnosticRunRules.IsActive(latest.Tests, latest.HasData, latest.StartedAt, latest.FinishedAt, superseded: false, now);
            var runningRun = latestActive && !DiagnosticRepairs.IsRepairRun(latest.Tests) ? latest : null;

            // Reparo em andamento: o agente responde na hora; sem resposta em 3 min, ficou para trás.
            string? runningRepair = latestActive && DiagnosticRepairs.IsRepairRun(latest.Tests)
                ? DiagnosticRepairs.FromTestId(latest.Tests)?.Name
                : null;

            DiagnosticRepairState? lastRepair = null;
            if (ordered.FirstOrDefault(x => DiagnosticRepairs.IsRepairRun(x.Tests)) is { } repairRun &&
                DiagnosticRepairs.FromTestId(repairRun.Tests) is { } repair)
            {
                var repairStatus = Enum.TryParse<DiagnosticStatus>(repairRun.Status, out var parsed) ? parsed : DiagnosticStatus.Running;
                if (repairRun.FinishedAt is null && !(latestActive && ReferenceEquals(repairRun, latest)))
                {
                    repairStatus = DiagnosticStatus.Skipped;
                }
                lastRepair = new DiagnosticRepairState(repair.Name, repairStatus, repairRun.StartedAt, repairRun.RequestedBy);
            }

            var tests = new Dictionary<string, DiagnosticTestState>();
            var diagnosticRuns = ordered
                .Where(x => x.FinishedAt is not null && !DiagnosticRepairs.IsRepairRun(x.Tests) && x.StartedAt >= since)
                .Take(10)
                .ToList();

            foreach (var run in diagnosticRuns)
            {
                var runTests = run.Tests.Split(',', StringSplitOptions.RemoveEmptyEntries);
                if (runTests.All(tests.ContainsKey))
                {
                    continue;
                }

                if (!_diagnosticTestCache.TryGetValue(run.ID, out var perTest))
                {
                    var data = await dbContext.DeviceDiagnosticRuns
                        .AsNoTracking()
                        .Where(x => x.ID == run.ID)
                        .Select(x => x.Data)
                        .FirstOrDefaultAsync();
                    perTest = DiagnosticSerializer.FromJson(data)?.Tests
                        .GroupBy(x => x.Id)
                        .ToDictionary(x => x.Key, x => (x.First().Name, x.First().Status, x.First().Summary, x.First().Score)) ?? [];
                    if (_diagnosticTestCache.Count > 5000)
                    {
                        _diagnosticTestCache.Clear();
                    }
                    _diagnosticTestCache[run.ID] = perTest;
                }

                foreach (var testId in runTests.Where(x => !tests.ContainsKey(x)))
                {
                    // Teste cancelado não substitui o resultado anterior.
                    if (perTest.TryGetValue(testId, out var result) && result.Status != DiagnosticStatus.Canceled)
                    {
                        tests[testId] = new DiagnosticTestState(testId, result.Name, result.Status, run.StartedAt, result.Summary, result.Score);
                    }
                }

                if (allTests.IsSubsetOf(tests.Keys))
                {
                    break;
                }
            }

            // Execução em andamento: o que já terminou nela vale como resultado mais novo;
            // o resto aparece "executando".
            var runningTests = new HashSet<string>();
            var runningTotal = 0;
            if (runningRun is not null)
            {
                var requested = runningRun.Tests.Split(',', StringSplitOptions.RemoveEmptyEntries);
                runningTotal = requested.Length;
                var data = await dbContext.DeviceDiagnosticRuns.AsNoTracking()
                    .Where(x => x.ID == runningRun.ID)
                    .Select(x => x.Data)
                    .FirstOrDefaultAsync();
                var partial = DiagnosticSerializer.FromJson(data)?.Tests.GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First()) ?? [];
                foreach (var testId in requested)
                {
                    if (partial.TryGetValue(testId, out var test) &&
                        test.Status is not (DiagnosticStatus.Pending or DiagnosticStatus.Running or DiagnosticStatus.Canceled))
                    {
                        tests[testId] = new DiagnosticTestState(testId, test.Name, test.Status, runningRun.StartedAt, test.Summary, test.Score);
                    }
                    else
                    {
                        runningTests.Add(testId);
                    }
                }
            }

            // Testes pesados (rodados à mão) só contam na situação geral por 30 dias.
            var counted = tests.Values
                .Where(x => DiagnosticTests.Get(x.Id) is { Heavy: false } || now - x.At < TimeSpan.FromDays(30))
                .ToList();
            var status = counted.Any(x => x.Status == DiagnosticStatus.Error) ? DiagnosticStatus.Error
                : counted.Any(x => x.Status == DiagnosticStatus.Warning) ? DiagnosticStatus.Warning
                : DiagnosticStatus.Ok;
            var lastRun = diagnosticRuns.FirstOrDefault();

            if (tests.Count == 0 && lastRepair is null && runningTests.Count == 0 && runningRepair is null)
            {
                continue;
            }

            summaries[device.Key] = new DeviceDiagnosticSummary(
                status,
                runningRun?.StartedAt ?? lastRun?.StartedAt ?? default,
                runningRun?.RequestedBy ?? lastRun?.RequestedBy,
                tests,
                lastRepair,
                runningTests,
                runningRepair,
                runningTotal);
        }

        return summaries;
    }

    public async Task<HashSet<string>> SearchDeviceInventories(IReadOnlyCollection<string> deviceIds, string text)
    {
        if (deviceIds.Count == 0 || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        using var dbContext = _appDbFactory.GetContext();
        var term = text.Trim().ToLower();

        var ids = await dbContext.DeviceInventories
            .AsNoTracking()
            .Where(x => x.Data.ToLower().Contains(term))
            .Select(x => x.DeviceID)
            .ToListAsync();

        return ids.Where(deviceIds.Contains).ToHashSet();
    }

    public async Task<Result<Device>> SaveDeviceInventory(string deviceId, DeviceInventory inventory, string json)
    {
        using var dbContext = _appDbFactory.GetContext();

        var device = await dbContext.Devices.FindAsync(deviceId);
        if (device is null)
        {
            return Result.Fail<Device>("Device not found.");
        }

        var collectedAt = inventory.CollectedAt == default ? DateTimeOffset.Now : inventory.CollectedAt;

        device.DeviceType = Truncate(inventory.DeviceType, 50);
        device.Manufacturer = Truncate(inventory.Manufacturer, 200);
        device.Model = Truncate(inventory.Model, 200);
        device.SerialNumber = Truncate(inventory.SerialNumber, 200);
        device.ProcessorName = Truncate(inventory.Processors.FirstOrDefault()?.Name, 200);
        device.InventoryUpdatedAt = collectedAt;

        var record = await dbContext.DeviceInventories.FindAsync(deviceId);
        if (record is null)
        {
            record = new DeviceInventoryRecord { DeviceID = deviceId };
            await dbContext.DeviceInventories.AddAsync(record);
        }

        record.CollectedAt = collectedAt;
        record.Data = json;

        await dbContext.SaveChangesAsync();
        return Result.Ok(device);
    }

    public async Task<Result> UpdateDeviceAsset(string deviceId, string? assetTag, string? location)
    {
        using var dbContext = _appDbFactory.GetContext();

        var device = await dbContext.Devices.FindAsync(deviceId);
        if (device is null)
        {
            return Result.Fail("Device not found.");
        }

        device.AssetTag = Truncate(assetTag?.Trim(), 100);
        device.Location = Truncate(location?.Trim(), 200);
        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        value = value.Trim();
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    public async Task<Result> AddOrUpdateSavedScript(SavedScript script, string userId)
    {
        using var dbContext = _appDbFactory.GetContext();

        dbContext.SavedScripts.Update(script);

        if (script.Creator is null)
        {
            var user = await dbContext.Users.FindAsync(userId);
            if (user is null)
            {
                return Result.Fail("User not found.");
            }

            script.CreatorId = user.Id;
            script.Creator = user;
            script.OrganizationID = user.OrganizationID;
        }

        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task AddOrUpdateScriptSchedule(ScriptSchedule schedule)
    {
        using var dbContext = _appDbFactory.GetContext();

        var existingSchedule = await dbContext.ScriptSchedules
            .Include(x => x.Creator)
            .Include(x => x.Devices)
            .Include(x => x.DeviceGroups)
            .FirstOrDefaultAsync(x => x.Id == schedule.Id);

        if (existingSchedule is null)
        {
            dbContext.Update(schedule);
        }
        else
        {
            var entry = dbContext.Entry(existingSchedule);
            entry.CurrentValues.SetValues(schedule);

            existingSchedule.Devices.Clear();
            if (schedule.Devices?.Any() == true)
            {
                var deviceIds = schedule.Devices.Select(x => x.ID);
                var newDevices = await dbContext.Devices
                    .Where(x => deviceIds.Contains(x.ID))
                    .ToListAsync();
                existingSchedule.Devices.AddRange(newDevices);
            }

            existingSchedule.DeviceGroups.Clear();
            if (schedule.DeviceGroups?.Any() == true)
            {
                var deviceGroupIds = schedule.DeviceGroups.Select(x => x.ID);
                var newDeviceGroups = await dbContext.DeviceGroups
                    .Where(x => deviceGroupIds.Contains(x.ID))
                    .ToListAsync();
                existingSchedule.DeviceGroups.AddRange(newDeviceGroups);
            }
        }

        await dbContext.SaveChangesAsync();
    }

    public async Task<Result<ScriptResult>> AddScriptResult(ScriptResultDto dto)
    {
        using var dbContext = _appDbFactory.GetContext();

        var device = dbContext.Devices.Find(dto.DeviceID);

        if (device is null)
        {
            return Result.Fail<ScriptResult>("Device not found.");
        }

        var scriptResult = new ScriptResult
        {
            DeviceID = dto.DeviceID,
            OrganizationID = device.OrganizationID
        };

        var entry = dbContext.Attach(scriptResult);
        entry.CurrentValues.SetValues(dto);
        entry.State = EntityState.Added;

        // As ligações (script, agendamento, execução) só valem dentro da organização do computador.
        if (scriptResult.SavedScriptId is { } savedScriptId &&
            !dbContext.SavedScripts.Any(x => x.Id == savedScriptId && x.OrganizationID == device.OrganizationID))
        {
            scriptResult.SavedScriptId = null;
        }
        if (scriptResult.ScheduleId is { } scheduleId &&
            !dbContext.ScriptSchedules.Any(x => x.Id == scheduleId && x.OrganizationID == device.OrganizationID))
        {
            scriptResult.ScheduleId = null;
        }
        if (scriptResult.ScriptRunId is { } runId &&
            !dbContext.ScriptRuns.Any(x => x.Id == runId && x.OrganizationID == device.OrganizationID))
        {
            scriptResult.ScriptRunId = null;
        }
        await dbContext.ScriptResults.AddAsync(scriptResult);
        await dbContext.SaveChangesAsync();
        return Result.Ok(scriptResult);
    }

    public async Task<Result> AddScriptResultToScriptRun(string scriptResultId, int scriptRunId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var run = await dbContext.ScriptRuns
            .Include(x => x.Results)
            .FirstOrDefaultAsync(x => x.Id == scriptRunId);

        if (run is null)
        {
            return Result.Fail("Run not found.");
        }

        var result = await dbContext.ScriptResults.FindAsync(scriptResultId);

        if (result is null)
        {
            return Result.Fail("Results not found.");
        }

        if (result.OrganizationID != run.OrganizationID)
        {
            return Result.Fail("Run not found.");
        }

        run.Results ??= new List<ScriptResult>();
        run.Results.Add(result);

        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task AddScriptRun(ScriptRun scriptRun)
    {
        using var dbContext = _appDbFactory.GetContext();

        dbContext.Attach(scriptRun);
        dbContext.ScriptRuns.Add(scriptRun);
        await dbContext.SaveChangesAsync();
    }

    public async Task ClaimSharedFiles(IEnumerable<string> fileIds, string organizationId)
    {
        var ids = fileIds.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        using var dbContext = _appDbFactory.GetContext();
        var files = await dbContext.SharedFiles
            .Where(x => ids.Contains(x.ID) && (x.OrganizationID == null || x.OrganizationID == ""))
            .ToListAsync();
        foreach (var file in files)
        {
            file.OrganizationID = organizationId;
        }
        await dbContext.SaveChangesAsync();
    }

    public async Task<string> AddSharedFile(IBrowserFile file, string organizationId, Action<double, string> progressCallback)
    {
        var fileSize = file.Size;
        var fileName = file.Name;

        var fileContents = new byte[fileSize];
        using var stream = file.OpenReadStream(AppConstants.MaxUploadFileSize);

        var bytesRead = 0;
        while (bytesRead < fileSize)
        {
            var segmentEnd = Math.Min(50_000, fileSize - bytesRead);
            var read = await stream.ReadAsync(fileContents.AsMemory(bytesRead, (int)segmentEnd));
            if (read == 0)
            {
                break;
            }
            bytesRead += read;
            progressCallback.Invoke((double)bytesRead / fileSize, fileName);
        }

        progressCallback.Invoke(1, fileName);

        return await AddSharedFileImpl(file.Name, fileContents, file.ContentType, organizationId);
    }

    public async Task<string> AddSharedFile(IFormFile file, string organizationId)
    {
        using var stream = file.OpenReadStream();
        using var ms = new MemoryStream();
        // A single ReadAsync call isn't guaranteed to read the whole stream.
        await stream.CopyToAsync(ms);
        var fileContents = ms.ToArray();

        // IFormFile.Name is the form field name.  FileName is the actual file name.
        var fileName = Path.GetFileName(file.FileName);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = file.Name;
        }

        return await AddSharedFileImpl(fileName, fileContents, file.ContentType, organizationId);
    }

    public bool AddUserToDeviceGroup(string orgId, string groupId, string userName, out string resultMessage)
    {
        using var dbContext = _appDbFactory.GetContext();

        resultMessage = string.Empty;

        var deviceGroup = dbContext.DeviceGroups
            .Include(x => x.Users)
            .FirstOrDefault(x =>
                x.ID == groupId &&
                x.OrganizationID == orgId);

        if (deviceGroup == null)
        {
            resultMessage = "Device group not found.";
            return false;
        }

        userName = userName.Trim().ToLower();

        var user = dbContext.Users
            .Include(x => x.DeviceGroups)
            .FirstOrDefault(x =>
                x.UserName!.ToLower() == userName &&
                x.OrganizationID == orgId);

        if (user == null)
        {
            resultMessage = "User not found.";
            return false;
        }

        deviceGroup.Devices ??= new List<Device>();
        user.DeviceGroups ??= new List<DeviceGroup>();

        if (deviceGroup.Users.Any(x => x.Id == user.Id))
        {
            resultMessage = "User already in group.";
            return false;
        }

        deviceGroup.Users.Add(user);
        user.DeviceGroups.Add(deviceGroup);
        dbContext.SaveChanges();
        resultMessage = user.Id;
        return true;
    }

    public async Task<Result> ChangeUserIsAdmin(string organizationId, string targetUserId, bool isAdmin, bool actorIsServerAdmin = false)
    {
        using var dbContext = _appDbFactory.GetContext();

        var targetUser = await dbContext.Users.FirstOrDefaultAsync(x =>
                            x.OrganizationID == organizationId &&
                            x.Id == targetUserId);

        if (targetUser is null)
        {
            return Result.Fail("Usuário não encontrado.");
        }
        if (targetUser.IsAdministrator == isAdmin)
        {
            return Result.Ok();
        }
        if (targetUser.IsServerAdmin && !actorIsServerAdmin)
        {
            return Result.Fail("Só um SuperAdmin muda as permissões de outro SuperAdmin.");
        }
        if (!isAdmin && !await dbContext.Users.AnyAsync(x =>
                x.OrganizationID == organizationId && x.IsAdministrator && x.Id != targetUserId))
        {
            return Result.Fail("A organização precisa de pelo menos um administrador.");
        }

        targetUser.IsAdministrator = isAdmin;
        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task CleanupOldRecords()
    {
        var settings = await GetSettings();
        using var dbContext = _appDbFactory.GetContext();

        if (settings.KeepsDataForever)
        {
            return;
        }

        var expirationDate = settings.RetentionCutoff(DateTimeOffset.Now);

        var scriptRuns = await dbContext.ScriptRuns
            .Include(x => x.Results)
            .Include(x => x.Devices)
            .Where(x => x.RunAt < expirationDate)
            .ToArrayAsync();

        foreach (var run in scriptRuns)
        {
            run.Devices?.Clear();
            run.Results?.Clear();
        }

        dbContext.RemoveRange(scriptRuns);

        var commandResults = dbContext.ScriptResults
                                .Where(x => x.TimeStamp < expirationDate);

        dbContext.RemoveRange(commandResults);

        var sharedFiles = dbContext.SharedFiles
                                .Where(x => x.Timestamp < expirationDate);

        dbContext.RemoveRange(sharedFiles);

        await dbContext.SaveChangesAsync();
    }

    public async Task<Result<ApiToken>> CreateApiToken(string userName, string tokenName, string secretHash, string? scopes = null, DateTimeOffset? expiresAt = null)
    {
        using var dbContext = _appDbFactory.GetContext();

        var user = dbContext.Users.FirstOrDefault(x => x.UserName == userName);

        if (user is null)
        {
            return Result.Fail<ApiToken>("User not found.");
        }
        
        var newToken = new ApiToken()
        {
            Name = tokenName,
            OrganizationID = user.OrganizationID,
            Secret = secretHash,
            Scopes = scopes,
            ExpiresAt = expiresAt,
            CreatedAt = DateTimeOffset.Now,
            CreatedBy = user.UserName
        };
        dbContext.ApiTokens.Add(newToken);
        await dbContext.SaveChangesAsync();
        return Result.Ok(newToken);
    }

    public async Task<Result<Device>> CreateDevice(DeviceSetupOptions options)
    {
        using var dbContext = _appDbFactory.GetContext();

        try
        {
            // Sem login (o instalador chama antes do agente subir): ID com formato de GUID, organização
            // existente e textos curtos, para ninguém encher o painel de outra organização com lixo.
            if (options is null ||
                !Guid.TryParse(options.DeviceID, out _) ||
                string.IsNullOrWhiteSpace(options.OrganizationID) ||
                !dbContext.Organizations.Any(x => x.ID == options.OrganizationID) ||
                options.DeviceAlias?.Length > 100 ||
                options.DeviceGroupName?.Length > 200 ||
                dbContext.Devices.Any(x => x.ID == options.DeviceID))
            {
                return Result.Fail<Device>("Required parameters are missing or incorrect.");
            }

            var device = new Device()
            {
                ID = options.DeviceID,
                OrganizationID = options.OrganizationID
            };

            if (!string.IsNullOrWhiteSpace(options.DeviceAlias))
            {
                device.Alias = options.DeviceAlias;
            }

            if (!string.IsNullOrWhiteSpace(options.DeviceGroupName))
            {
                var group = dbContext.DeviceGroups.FirstOrDefault(x =>
                    x.Name.ToLower() == options.DeviceGroupName.ToLower() &&
                    x.OrganizationID == device.OrganizationID);
                device.DeviceGroup = group;
            }

            dbContext.Devices.Add(device);

            await dbContext.SaveChangesAsync();

            return Result.Ok(device);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while creating device for organization {id}.", options.OrganizationID);
            return Result.Fail<Device>("An error occurred while creating the device.");
        }
    }

    public async Task<Result> CreateUser(string userEmail, bool isAdmin, string organizationId, UserProfileModel? profile = null)
    {
        using var dbContext = _appDbFactory.GetContext();

        try
        {
            var normalizedEmail = userEmail.Trim().ToLower();
            var user = new RemotelyUser()
            {
                UserName = normalizedEmail,
                Email = normalizedEmail,
                // Users are added directly to the DbContext here (bypassing UserManager),
                // so the normalized values must be set manually.  Otherwise lookups like
                // UserManager.FindByEmailAsync/FindByNameAsync won't find the new user.
                NormalizedUserName = normalizedEmail.ToUpperInvariant(),
                NormalizedEmail = normalizedEmail.ToUpperInvariant(),
                IsAdministrator = isAdmin,
                OrganizationID = organizationId,
                UserOptions = new RemotelyUserOptions(),
                LockoutEnabled = true,
                // Conta criada por um administrador: o e-mail já vale (antes era confirmado depois via
                // UserManager, o que dava conflito de rastreamento no circuito do Blazor).
                EmailConfirmed = true,
                // Sem carimbo de segurança o Identity não gera o link de criação de senha.
                SecurityStamp = Guid.NewGuid().ToString("N").ToUpperInvariant(),
                ConcurrencyStamp = Guid.NewGuid().ToString()
            };
            profile?.ApplyTo(user, includeAdminFields: true);
            var org = dbContext.Organizations
                .Include(x => x.RemotelyUsers)
                .FirstOrDefault(x => x.ID == organizationId);

            if (org is null)
            {
                return Result.Fail("Organization not found.");
            }

            dbContext.Users.Add(user);
            org.RemotelyUsers.Add(user);
            await dbContext.SaveChangesAsync();
            return Result.Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while creating user for organization {id}.", organizationId);
            return Result.Fail("An error occurred while creating user.");
        }
    }

    public async Task DeleteAlert(Alert alert)
    {
        using var dbContext = _appDbFactory.GetContext();

        dbContext.Alerts.Remove(alert);
        await dbContext.SaveChangesAsync();
    }

    public async Task DeleteAllAlerts(string orgId, string? userName = null)
    {
        using var dbContext = _appDbFactory.GetContext();

        var alerts = dbContext.Alerts.Where(x => x.OrganizationID == orgId);

        if (!string.IsNullOrWhiteSpace(userName))
        {
            var userResult = await GetUserByName(userName);

            if (userResult.IsSuccess)
            {
                var userId = userResult.Value.Id;
                alerts = alerts.Where(x => x.UserID == userId);
            }
        }

        dbContext.Alerts.RemoveRange(alerts);
        await dbContext.SaveChangesAsync();
    }

    public async Task<Result> UpdateApiToken(string userName, string tokenId, string? scopes, DateTimeOffset? expiresAt, bool disabled)
    {
        using var dbContext = _appDbFactory.GetContext();
        var user = dbContext.Users.FirstOrDefault(x => x.UserName == userName);
        if (user is null)
        {
            return Result.Fail("Usuário não encontrado.");
        }
        var token = dbContext.ApiTokens.FirstOrDefault(x => x.OrganizationID == user.OrganizationID && x.ID == tokenId);
        if (token is null)
        {
            return Result.Fail("Chave não encontrada.");
        }
        token.Scopes = scopes;
        token.ExpiresAt = expiresAt;
        token.Disabled = disabled;
        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<Result> DeleteApiToken(string userName, string tokenId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var user = dbContext.Users.FirstOrDefault(x => x.UserName == userName);

        if (user is null)
        {
            return Result.Fail("User not found.");
        }

        var token = dbContext.ApiTokens.FirstOrDefault(x =>
            x.OrganizationID == user.OrganizationID &&
            x.ID == tokenId);

        if (token is null)
        {
            return Result.Fail("Token not found.");
        }

        dbContext.ApiTokens.Remove(token);
        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<Result> UpdateDeviceGroupRemoteSettings(string orgId, string deviceGroupId, string? consent, bool notifyRemoteSessions, int? autoAcceptSeconds = null)
    {
        using var dbContext = _appDbFactory.GetContext();
        var group = await dbContext.DeviceGroups.FirstOrDefaultAsync(x =>
            x.ID == deviceGroupId &&
            x.OrganizationID == orgId);

        if (group is null)
        {
            return Result.Fail("Grupo não encontrado.");
        }

        group.RemoteControlConsent = string.IsNullOrWhiteSpace(consent) ? null : RemoteControlPolicy.Normalize(consent);
        group.NotifyRemoteSessions = notifyRemoteSessions;
        group.RemoteControlConsentSeconds = Remotely.Shared.Models.BrandingTexts.NormalizeAutoAcceptSeconds(autoAcceptSeconds);
        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<Result> UpdateDeviceGroupSessionSettings(string orgId, string deviceGroupId, string? privacyScreen, bool recordSessions)
    {
        using var dbContext = _appDbFactory.GetContext();
        var group = await dbContext.DeviceGroups.FirstOrDefaultAsync(x =>
            x.ID == deviceGroupId &&
            x.OrganizationID == orgId);

        if (group is null)
        {
            return Result.Fail("Grupo não encontrado.");
        }

        var privacy = RemoteControlPolicy.NormalizePrivacy(privacyScreen);
        group.PrivacyScreen = privacy == PrivacyScreenModes.Allow ? null : privacy;
        group.RecordSessions = recordSessions;
        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<Result> DeleteDeviceGroup(string orgId, string deviceGroupID)
    {
        using var dbContext = _appDbFactory.GetContext();

        var deviceGroup = dbContext.DeviceGroups
            .Include(x => x.Devices)
            .Include(x => x.Users)
            .ThenInclude(x => x.DeviceGroups)
            .FirstOrDefault(x =>
                x.ID == deviceGroupID &&
                x.OrganizationID == orgId);

        if (deviceGroup is null)
        {
            return Result.Fail("Device group not found.");
        }

        deviceGroup.Devices.ForEach(x =>
        {
            x.DeviceGroup = null;
            x.DeviceGroupID = null;
        });

        deviceGroup.Users.ForEach(x =>
        {
            x.DeviceGroups.Remove(deviceGroup);
        });

        deviceGroup.Devices.Clear();
        deviceGroup.Users.Clear();

        dbContext.DeviceGroups.Remove(deviceGroup);

        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<Result> DeleteInvite(string orgId, string inviteID)
    {
        using var dbContext = _appDbFactory.GetContext();

        var invite = dbContext.InviteLinks.FirstOrDefault(x =>
            x.OrganizationID == orgId &&
            x.ID == inviteID);

        if (invite is null)
        {
            return Result.Fail("Invite not found.");
        }

        var user = dbContext.Users.FirstOrDefault(x => x.UserName == invite.InvitedUser);

        if (user is null)
        {
            return Result.Fail("User not found.");
        }

        if (string.IsNullOrWhiteSpace(user.PasswordHash))
        {
            dbContext.Remove(user);
        }

        dbContext.Remove(invite);
        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task DeleteSavedScript(Guid scriptId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var schedules = await dbContext.ScriptSchedules
            .Where(x => x.SavedScriptId == scriptId)
            .ToListAsync();

        if (schedules.Count > 0)
        {
            dbContext.ScriptSchedules.RemoveRange(schedules);
        }

        var script = await dbContext.SavedScripts
            .Include(x => x.ScriptResults)
            .Include(x => x.ScriptRuns)
            .FirstOrDefaultAsync(x => x.Id == scriptId);

        if (script is not null)
        {
            dbContext.SavedScripts.Remove(script);
        }

        await dbContext.SaveChangesAsync();
    }

    public async Task DeleteScriptSchedule(int scriptScheduleId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var schedule = await dbContext.ScriptSchedules
            .Include(x => x.ScriptRuns)
            .ThenInclude(x => x.Results)
            .Include(x => x.Devices)
            .Include(x => x.DeviceGroups)
            .FirstOrDefaultAsync(x => x.Id == scriptScheduleId);

        if (schedule is not null)
        {
            dbContext.ScriptSchedules.Remove(schedule);
            await dbContext.SaveChangesAsync();
        }
    }

    public async Task<Result> CheckUserDeletion(string orgId, string? actorUserId, string targetUserId)
    {
        using var dbContext = _appDbFactory.GetContext();
        var users = await dbContext.Users.AsNoTracking()
            .Where(x => x.OrganizationID == orgId)
            .Select(x => new { x.Id, x.IsAdministrator, x.IsServerAdmin })
            .ToListAsync();

        var target = users.FirstOrDefault(x => x.Id == targetUserId);
        if (target is null)
        {
            return Result.Fail("Usuário não encontrado.");
        }

        if (actorUserId is not null)
        {
            var actor = await dbContext.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == actorUserId);
            if (actor is null || !(actor.IsServerAdmin || actor.IsAdministrator && actor.OrganizationID == orgId))
            {
                return Result.Fail("Só administradores excluem usuários.");
            }
            if (actor.Id == targetUserId)
            {
                return Result.Fail("Você não pode excluir a sua própria conta. Peça a outro administrador.");
            }
            if (target.IsServerAdmin && !actor.IsServerAdmin)
            {
                return Result.Fail("Só um SuperAdmin exclui outro SuperAdmin.");
            }
        }
        else if (target.IsServerAdmin)
        {
            // Pela API (chave de organização) não dá para excluir SuperAdmin.
            return Result.Fail("SuperAdmin não pode ser excluído pela API.");
        }

        if (target.IsAdministrator && users.Count(x => x.IsAdministrator) <= 1)
        {
            return Result.Fail("Este é o último administrador da organização. Torne outra pessoa administradora antes.");
        }

        return Result.Ok();
    }

    public async Task<Result<int>> DeleteOrganization(string orgId)
    {
        string[] deviceIds;
        string[] userIds;
        using (var db = _appDbFactory.GetContext())
        {
            if (!await db.Organizations.AnyAsync(x => x.ID == orgId))
            {
                return Result.Fail<int>("Organização não encontrada.");
            }
            deviceIds = await db.Devices.Where(x => x.OrganizationID == orgId).Select(x => x.ID).ToArrayAsync();
            userIds = await db.Users.Where(x => x.OrganizationID == orgId).Select(x => x.Id).ToArrayAsync();
        }

        try
        {
            // Tudo o que é por computador (localização, chaves do BitLocker, inventário, diagnósticos...).
            await DeleteWhere("DeviceID", deviceIds, exclude: [typeof(Device)], passes: 3);

            RemoveDevices(deviceIds);

            foreach (var userId in userIds)
            {
                await DeleteUser(orgId, userId);
            }

            // O resto que tem a organização: várias passadas, porque uma tabela pode depender de outra.
            Type[] exclude = [typeof(Organization), typeof(RemotelyUser), typeof(Device)];
            await DeleteWhere("OrganizationID", [orgId], exclude, passes: 5);
            await DeleteWhere("OrganizationId", [orgId], exclude, passes: 5);

            using (var db = _appDbFactory.GetContext())
            {
                var org = await db.Organizations.FirstOrDefaultAsync(x => x.ID == orgId);
                if (org is not null)
                {
                    db.Organizations.Remove(org);
                    await db.SaveChangesAsync();
                }
            }

            return Result.Ok(deviceIds.Length);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while deleting organization {orgId}.", orgId);
            return Result.Fail<int>("Não foi possível apagar tudo. Veja os logs do servidor.");
        }
    }

    /// <summary>
    /// Apaga, em toda entidade que tem a propriedade (texto), os registros com um dos valores.
    /// Pelo EF (vale para todos os bancos e respeita as exclusões em cascata configuradas).
    /// </summary>
    private async Task DeleteWhere(string property, IReadOnlyList<string> values, Type[] exclude, int passes = 1)
    {
        if (values.Count == 0)
        {
            return;
        }

        List<Type> pending;
        using (var db = _appDbFactory.GetContext())
        {
            pending = db.Model.GetEntityTypes()
                .Where(x => !x.IsOwned() && !x.HasSharedClrType && !exclude.Contains(x.ClrType))
                .Where(x => x.FindProperty(property)?.ClrType == typeof(string))
                .Select(x => x.ClrType)
                .Distinct()
                .ToList();
        }

        var method = typeof(DataService).GetMethod(nameof(DeleteEntities), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        for (var pass = 0; pass < passes && pending.Count > 0; pass++)
        {
            foreach (var type in pending.ToList())
            {
                try
                {
                    using var db = _appDbFactory.GetContext();
                    await (Task)method.MakeGenericMethod(type).Invoke(null, [db, property, values])!;
                    pending.Remove(type);
                }
                catch (Exception ex) when (pass < passes - 1)
                {
                    _logger.LogDebug(ex, "Delete of {type} postponed (depends on another table).", type.Name);
                }
            }
        }
    }

    private static async Task DeleteEntities<T>(AppDb db, string property, IReadOnlyList<string> values) where T : class
    {
        foreach (var chunk in values.Chunk(200))
        {
            var items = await db.Set<T>().Where(x => chunk.Contains(EF.Property<string>(x, property))).ToListAsync();
            if (items.Count > 0)
            {
                db.Set<T>().RemoveRange(items);
                await db.SaveChangesAsync();
            }
        }
    }

    public async Task<Result> DeleteUser(string orgId, string targetUserId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var org = dbContext
            .Organizations
            .Include(x => x.RemotelyUsers)
            .FirstOrDefault(x => x.ID == orgId);

        if (org is null)
        {
            return Result.Fail("Organization not found.");
        }

        // All the joins are necessary for client-side cascade delete.
        // This method will be called rarely, so I'm not concerned
        // about the performance.
        var target = dbContext.Users
            .Include(x => x.DeviceGroups)
            .ThenInclude(x => x.Devices)
            .Include(x => x.Organization)
            .Include(x => x.Alerts)
            .Include(x => x.SavedScripts)
            .ThenInclude(x => x.ScriptRuns)
            .Include(x => x.SavedScripts)
            .ThenInclude(x => x.ScriptResults)
            .Include(x => x.ScriptSchedules)
            .ThenInclude(x => x.ScriptRuns)
            .ThenInclude(x => x.Results)
            .FirstOrDefault(x =>
                x.Id == targetUserId &&
                x.OrganizationID == orgId);

        if (target is null)
        {
            return Result.Fail("User not found.");
        }

        dbContext.Users.Remove(target);

        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public void DeviceDisconnected(string deviceId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var device = dbContext.Devices.Find(deviceId);
        if (device != null)
        {
            device.LastOnline = DateTimeOffset.Now;
            device.IsOnline = false;
            dbContext.SaveChanges();
        }
    }

    public bool DoesUserExist(string userName)
    {
        using var dbContext = _appDbFactory.GetContext();

        if (string.IsNullOrWhiteSpace(userName))
        {
            return false;
        }

        return dbContext.Users
            .Where(x => x.UserName != null)
            .Any(x => x.UserName!.Trim().ToLower() == userName.Trim().ToLower());
    }

    public bool DoesUserHaveAccessToDevice(string deviceId, RemotelyUser remotelyUser)
    {
        if (remotelyUser is null)
        {
            return false;
        }

        using var dbContext = _appDbFactory.GetContext();

        return dbContext.Devices
            .Where(x => x.ID == deviceId)
            .Any(DeviceAccess.VisibleTo(remotelyUser));
    }

    public bool DoesUserHaveAccessToDevice(string deviceId, string remotelyUserId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var remotelyUser = dbContext.Users.Find(remotelyUserId);

        if (remotelyUser is null)
        {
            return false;
        }

        return DoesUserHaveAccessToDevice(deviceId, remotelyUser);
    }

    public string[] FilterDeviceIdsByUserPermission(string[] deviceIds, RemotelyUser remotelyUser)
    {
        using var dbContext = _appDbFactory.GetContext();

        return dbContext.Devices
            .Where(x => deviceIds.Contains(x.ID))
            .Where(DeviceAccess.VisibleTo(remotelyUser))
            .Select(x => x.ID)
            .ToArray();
    }

    public string[] FilterUsersByDevicePermission(IEnumerable<string> userIds, string deviceId)
    {
        using var dbContext = _appDbFactory.GetContext();

        return FilterUsersByDevicePermissionInternal(dbContext, userIds, deviceId);
    }

    public async Task<Result<Alert>> GetAlert(string alertId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var alert = await dbContext.Alerts
            .AsNoTracking()
            .Include(x => x.Device)
            .Include(x => x.User)
            .FirstOrDefaultAsync(x => x.ID == alertId);

        if (alert is null)
        {
            return Result.Fail<Alert>("Alert not found.");
        }

        return Result.Ok(alert);
    }

    public Alert[] GetAlerts(string userId)
    {
        using var dbContext = _appDbFactory.GetContext();

        return dbContext.Alerts
            .AsNoTracking()
            .Include(x => x.Device)
            .Include(x => x.User)
            .Where(x => x.UserID == userId)
            .OrderByDescending(x => x.CreatedOn)
            .ToArray();
    }

    public ApiToken[] GetAllApiTokens(string userId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var user = dbContext.Users.FirstOrDefault(x => x.Id == userId);

        if (user is null)
        {
            return Array.Empty<ApiToken>();
        }

        return dbContext.ApiTokens
            .AsNoTracking()
            .Where(x => x.OrganizationID == user.OrganizationID)
            .OrderByDescending(x => x.LastUsed)
            .ToArray();
    }

    public ScriptResult[] GetAllCommandResults(string orgId)
    {
        using var dbContext = _appDbFactory.GetContext();

        return dbContext.ScriptResults
            .AsNoTracking()
            .Where(x => x.OrganizationID == orgId)
            .OrderByDescending(x => x.TimeStamp)
            .ToArray();
    }

    public ScriptResult[] GetAllCommandResultsForUser(string orgId, string userName, string deviceId)
    {
        using var dbContext = _appDbFactory.GetContext();

        return dbContext.ScriptResults
            .AsNoTracking()
            .Where(x => x.OrganizationID == orgId &&
                x.SenderUserName == userName &&
                x.DeviceID == deviceId)
            .OrderByDescending(x => x.TimeStamp)
            .ToArray();
    }

    public Device[] GetAllDevices(string orgId)
    {
        using var dbContext = _appDbFactory.GetContext();

        return dbContext.Devices
            .AsNoTracking()
            .Where(x => x.OrganizationID == orgId)
            .ToArray();
    }

    public InviteLink[] GetAllInviteLinks(string organizationId)
    {
        using var dbContext = _appDbFactory.GetContext();

        return dbContext.InviteLinks
            .AsNoTracking()
            .Where(x => x.OrganizationID == organizationId)
            .ToArray();
    }

    public ScriptResult[] GetAllScriptResults(string orgId, string deviceId)
    {
        using var dbContext = _appDbFactory.GetContext();

        return dbContext.ScriptResults
            .AsNoTracking()
            .Where(x => x.OrganizationID == orgId && x.DeviceID == deviceId)
            .OrderByDescending(x => x.TimeStamp)
            .ToArray();
    }

    public RemotelyUser[] GetAllUsersForServer()
    {
        using var dbContext = _appDbFactory.GetContext();

        return dbContext.Users
            .AsNoTracking()
            .ToArray();
    }

    public async Task<RemotelyUser[]> GetAllUsersInOrganization(string orgId)
    {
        if (string.IsNullOrWhiteSpace(orgId))
        {
            return Array.Empty<RemotelyUser>();
        }

        using var dbContext = _appDbFactory.GetContext();

        var organization = await dbContext.Organizations
            .AsNoTracking()
            .Include(x => x.RemotelyUsers)
            .FirstOrDefaultAsync(x => x.ID == orgId);

        if (organization is null)
        {
            return Array.Empty<RemotelyUser>();
        }

        return organization.RemotelyUsers.ToArray();
    }

    public async Task<Result<ApiToken>> GetApiKey(string keyId)
    {
        if (string.IsNullOrWhiteSpace(keyId))
        {
            return Result.Fail<ApiToken>("Key ID cannot be empty.");
        }

        using var dbContext = _appDbFactory.GetContext();

        var token = await dbContext.ApiTokens
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.ID == keyId);

        if (token is null)
        {
            return Result.Fail<ApiToken>("API key not found.");
        }

        return Result.Ok(token);
    }

    public async Task<Result<BrandingInfo>> GetBrandingInfo(string organizationId)
    {
        if (string.IsNullOrWhiteSpace(organizationId))
        {
            return Result.Fail<BrandingInfo>("Organization ID cannot be empty.");
        }

        using var dbContext = _appDbFactory.GetContext();

        var organization = await dbContext.Organizations
          .AsNoTracking()
          .Include(x => x.BrandingInfo)
          .FirstOrDefaultAsync(x => x.ID == organizationId);

        if (organization is null)
        {
            return Result.Fail<BrandingInfo>("Organization not found.");
        }

        if (organization.BrandingInfo is null)
        {
            var brandingInfo = new BrandingInfo()
            {
                OrganizationId = organizationId
            };

            dbContext.BrandingInfos.Add(brandingInfo);
            organization.BrandingInfo = brandingInfo;

            await dbContext.SaveChangesAsync();
        }
        return Result.Ok(organization.BrandingInfo);
    }

    public async Task<Result<Organization>> GetDefaultOrganization()
    {
        using var dbContext = _appDbFactory.GetContext();

        var org = await dbContext.Organizations
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.IsDefaultOrganization);
        
        if (org is null)
        {
            return Result.Fail<Organization>("Organization not found.");
        }

        return Result.Ok(org);
    }

    public async Task<Result<Device>> GetDevice(string orgId, string deviceId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var device = await dbContext.Devices
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.OrganizationID == orgId &&
                x.ID == deviceId);

        if (device is null)
        {
            return Result.Fail<Device>("Device not found.");
        }
        return Result.Ok(device);
    }

    public async Task<Result<Device>> GetDevice(
        string deviceId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var device = await dbContext.Devices
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.ID == deviceId);

        if (device is null)
        {
            return Result.Fail<Device>("Device not found.");
        }
        return Result.Ok(device);
    }

    public async Task<Result<DeviceGroup>> GetDeviceGroup(
        string deviceGroupId,
        bool includeDevices = false,
        bool includeUsers = false)
    {
        using var dbContext = _appDbFactory.GetContext();

        var query = dbContext.DeviceGroups
            .AsNoTracking()
            .AsQueryable();

        if (includeDevices)
        {
            query = query.Include(x => x.Devices);
        }
        if (includeUsers)
        {
            query = query.Include(x => x.Users);
        }

        var group = await query.FirstOrDefaultAsync(x => x.ID == deviceGroupId);

        if (group is null)
        {
            return Result.Fail<DeviceGroup>("Device group not found.");
        }
        return Result.Ok(group);
    }

    public DeviceGroup[] GetDeviceGroups(string username)
    {
        using var dbContext = _appDbFactory.GetContext();

        var user = dbContext.Users
            .AsNoTracking()
            .FirstOrDefault(x => x.UserName == username);

        if (user is null)
        {
            return Array.Empty<DeviceGroup>();
        }
        var userId = user.Id;

        var groupIds = dbContext.DeviceGroups
            .AsNoTracking()
            .Include(x => x.Users)
            .ThenInclude(x => x.DeviceGroups)
            .Where(x =>
                x.OrganizationID == user.OrganizationID &&
                (
                    user.IsAdministrator ||
                    x.Users.Any(x => x.Id == userId)
                )
            )
            .Select(x => x.ID)
            .ToHashSet();

        if (groupIds.Any())
        {
            return dbContext.DeviceGroups
                .AsNoTracking()
                .Where(x => groupIds.Contains(x.ID))
                .OrderBy(x => x.Name)
                .ToArray();
        }

        return Array.Empty<DeviceGroup>();
    }

    public DeviceGroup[] GetDeviceGroupsForOrganization(string organizationId)
    {
        using var dbContext = _appDbFactory.GetContext();

        return dbContext.DeviceGroups
            .AsNoTracking()
            .Include(x => x.Users)
            .Where(x => x.OrganizationID == organizationId)
            .OrderBy(x => x.Name)
            .ToArray();
    }

    public List<Device> GetDevices(IEnumerable<string> deviceIds)
    {
        using var dbContext = _appDbFactory.GetContext();

        return dbContext.Devices
            .AsNoTracking()
            .Where(x => deviceIds.Contains(x.ID))
            .ToList();
    }

    public Device[] GetDevicesForUser(string userName)
    {
        using var dbContext = _appDbFactory.GetContext();

        if (string.IsNullOrWhiteSpace(userName))
        {
            return [];
        }

        var user = dbContext.Users
            .AsNoTracking()
            .FirstOrDefault(x => x.UserName == userName);

        if (user is null)
        {
            return [];
        }

        return dbContext.Devices
            .AsNoTracking()
            .Where(DeviceAccess.VisibleTo(user))
            .ToArray();
    }

    public async Task<Result<Organization>> GetOrganizationById(string organizationId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var org = await dbContext.Organizations.FindAsync(organizationId);

        if (org is null)
        {
            return Result.Fail<Organization>("Organization not found.");
        }
        return Result.Ok(org);
    }

    public async Task<Result<Organization>> GetOrganizationByUserName(string userName)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            return Result.Fail<Organization>("User name is required.");
        }

        using var dbContext = _appDbFactory.GetContext();

        var user = await dbContext.Users
            .AsNoTracking()
            .Include(x => x.Organization)
            .FirstOrDefaultAsync(x => x.UserName!.ToLower() == userName.ToLower());

        if (user?.Organization is null)
        {
            return Result.Fail<Organization>("User not found.");
        }

        return Result.Ok(user.Organization);
    }

    public int GetOrganizationCount()
    {
        using var dbContext = _appDbFactory.GetContext();

        return dbContext.Organizations.Count();
    }

    public async Task<int> GetOrganizationCountAsync()
    {
        using var dbContext = _appDbFactory.GetContext();

        return await dbContext.Organizations.CountAsync();
    }

    public async Task<Result<string>> GetOrganizationNameById(string organizationId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var org = await dbContext.Organizations
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.ID == organizationId);

        if (org is null)
        {
            return Result.Fail<string>("Organization not found.");
        }

        return Result.Ok(org.OrganizationName);
    }

    public async Task<Result<string>> GetOrganizationNameByUserName(string userName)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            return Result.Fail<string>("Username cannot be empty.");
        }

        using var dbContext = _appDbFactory.GetContext();

        var user = await dbContext.Users
            .AsNoTracking()
            .Include(x => x.Organization)
            .FirstOrDefaultAsync(x => x.UserName == userName);

        if (user is null)
        {
            return Result.Fail<string>("User not found.");
        }

        var orgName = $"{user.Organization?.OrganizationName}";
        return Result.Ok(orgName);
    }

    public async Task<IEnumerable<ScriptRun>> GetPendingScriptRuns(string deviceId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var device = await dbContext.Devices
            .AsNoTracking()
            .Include(x => x.ScriptRuns)
            .ThenInclude(x => x.Results)
            .Include(x => x.ScriptResults)
            .FirstOrDefaultAsync(x => x.ID == deviceId);

        if (device is null)
        {
            return Enumerable.Empty<ScriptRun>();
        }

        device.ScriptResults ??= new();
        var scriptResultsLookup = device.ScriptResults
            .Select(x => x.ScriptRunId)
            .Distinct()
            .ToHashSet();

        return device.ScriptRuns
            .OrderByDescending(x => x.RunAt)
            .DistinctBy(x => x.SavedScriptId)
            .Where(x => !scriptResultsLookup.Contains(x.Id))
            .ToArray();
    }

    public async Task<List<SavedScript>> GetQuickScripts(string userId)
    {
        using var dbContext = _appDbFactory.GetContext();

        return await dbContext.SavedScripts
            .Where(x => x.CreatorId == userId && x.IsQuickScript)
            .ToListAsync();
    }

    public async Task<Result<SavedScript>> GetSavedScript(string userId, Guid scriptId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var script = await dbContext.SavedScripts
            .AsNoTracking()
            .Include(x => x.Creator)
            .FirstOrDefaultAsync(x =>
                x.Id == scriptId &&
                (x.IsPublic || x.CreatorId == userId));

        if (script is null)
        {
            return Result.Fail<SavedScript>("Script not found.");
        }
        return Result.Ok(script);
    }

    public async Task<Result<SavedScript>> GetSavedScript(Guid scriptId)
    {
        using var dbContext = _appDbFactory.GetContext();
        var script = await dbContext.SavedScripts
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == scriptId);

        if (script is null)
        {
            return Result.Fail<SavedScript>("Script not found.");
        }
        return Result.Ok(script);
    }

    public async Task<List<SavedScript>> GetSavedScriptsWithoutContent(string userId, string organizationId)
    {
        using var dbContext = _appDbFactory.GetContext();

        return await dbContext.SavedScripts
            .AsNoTracking()
            .Include(x => x.Creator)
            .Where(x => 
                x.Creator!.OrganizationID == organizationId &&
                (x.IsPublic || x.CreatorId == userId))
            .Select(x => new SavedScript()
            {
                Creator = x.Creator,
                CreatorId = x.CreatorId,
                FolderPath = x.FolderPath,
                Id = x.Id,
                IsPublic = x.IsPublic,
                IsQuickScript = x.IsQuickScript,
                Name = x.Name,
                OrganizationID = x.OrganizationID,
                Shell = x.Shell
            })
            .ToListAsync();
    }

    public async Task<Result<ScriptResult>> GetScriptResult(string resultId, string orgId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var result = await dbContext.ScriptResults
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.OrganizationID == orgId &&
                x.ID == resultId);

        if (result is null)
        {
            return Result.Fail<ScriptResult>("Script result not found.");
        }
        return Result.Ok(result);
    }

    public async Task<Result<ScriptResult>> GetScriptResult(string resultId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var result = await dbContext.ScriptResults.FindAsync(resultId);

        if (result is null)
        {
            return Result.Fail<ScriptResult>("Script result not found.");
        }
        return Result.Ok(result);
    }

    public async Task<List<ScriptSchedule>> GetScriptSchedules(string organizationId)
    {
        using var dbContext = _appDbFactory.GetContext();
        return await dbContext.ScriptSchedules
            .AsNoTracking()
            .Include(x => x.Creator)
            .Include(x => x.Devices)
            .Include(x => x.DeviceGroups)
            .Where(x => x.OrganizationID == organizationId)
            .ToListAsync();
    }

    public async Task<List<ScriptSchedule>> GetScriptSchedulesDue()
    {
        using var dbContext = _appDbFactory.GetContext();

        var now = Time.Now;

        return await dbContext.ScriptSchedules
            .AsNoTracking()
            .Include(x => x.Devices)
            .Include(x => x.DeviceGroups)
            .ThenInclude(x => x.Devices)
            .Where(x => x.NextRun < now)
            .ToListAsync();
    }

    public List<string> GetServerAdmins()
    {
        using var dbContext = _appDbFactory.GetContext();

        return dbContext.Users
            .AsNoTracking()
            .Where(x => x.IsServerAdmin && x.UserName != null)
            .Select(x => x.UserName!)
            .ToList();
    }

    // Configurações do servidor: lidas em todo lugar (51 chamadas), mudam raramente. Ficam em memória por
    // pouco tempo, uma cópia por banco (a fábrica é única no servidor; nos testes, cada um tem a sua), e são
    // invalidadas ao salvar. Cada chamada recebe um objeto novo, porque há telas que editam o que recebem.
    private static readonly TimeSpan _settingsTtl = TimeSpan.FromSeconds(30);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IAppDbFactory, SettingsCacheEntry> _settingsCache = new();

    private sealed class SettingsCacheEntry
    {
        public string? Json;
        public DateTimeOffset ReadAt;
    }

    public async Task<SettingsModel> GetSettings()
    {
        var entry = _settingsCache.GetValue(_appDbFactory, _ => new SettingsCacheEntry());
        string? cached;
        lock (entry)
        {
            cached = DateTimeOffset.UtcNow - entry.ReadAt < _settingsTtl ? entry.Json : null;
        }
        if (cached is not null)
        {
            return System.Text.Json.JsonSerializer.Deserialize<SettingsModel>(cached) ?? new SettingsModel();
        }

        using var dbContext = _appDbFactory.GetContext();
        var settings = await dbContext.GetAppSettings();
        lock (entry)
        {
            entry.Json = System.Text.Json.JsonSerializer.Serialize(settings);
            entry.ReadAt = DateTimeOffset.UtcNow;
        }
        return settings;
    }

    private void InvalidateSettings()
    {
        if (_settingsCache.TryGetValue(_appDbFactory, out var entry))
        {
            lock (entry)
            {
                entry.Json = null;
                entry.ReadAt = default;
            }
        }
    }

    public async Task<Result<SharedFile>> GetSharedFiled(string fileId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var file = await dbContext.SharedFiles.FindAsync(fileId);

        if (file is null)
        {
            return Result.Fail<SharedFile>("File not found.");
        }
        return Result.Ok(file);
    }

    public int GetTotalDevices()
    {
        using var dbContext = _appDbFactory.GetContext();

        return dbContext.Devices.Count();
    }

    public async Task<Result<RemotelyUser>> GetUserByName(
        string userName)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            return Result.Fail<RemotelyUser>("Username cannot be empty.");
        }

        using var dbContext = _appDbFactory.GetContext();

        var user = await dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.UserName!.ToLower().Trim() == userName.ToLower().Trim());

        if (user is null)
        {
            return Result.Fail<RemotelyUser>("User not found.");
        }
        return Result.Ok(user);
    }

    public async Task<Result> JoinViaInvitation(string userName, string inviteId)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            return Result.Fail("Entre com a sua conta para aceitar o convite.");
        }
        if (string.IsNullOrWhiteSpace(inviteId))
        {
            return Result.Fail("O link do convite está incompleto.");
        }

        using var dbContext = _appDbFactory.GetContext();

        var invite = await dbContext.InviteLinks
            .FirstOrDefaultAsync(x =>
                x.InvitedUser!.ToLower() == userName.ToLower() &&
                x.ID == inviteId);

        if (invite is null)
        {
            return Result.Fail("Convite não encontrado. Confira se entrou com o mesmo e-mail que recebeu o convite, ou peça um novo.");
        }

        if (invite.DateSent < DateTimeOffset.Now - InviteLifetime)
        {
            dbContext.InviteLinks.Remove(invite);
            await dbContext.SaveChangesAsync();
            return Result.Fail("Este convite expirou. Peça um novo ao administrador da organização.");
        }

        var user = await dbContext.Users
            .FirstOrDefaultAsync(x => x.UserName == userName);

        if (user is null)
        {
            return Result.Fail("Usuário não encontrado.");
        }

        var organization = await dbContext.Organizations
            .Include(x => x.RemotelyUsers)
            .FirstOrDefaultAsync(x => x.ID == invite.OrganizationID);

        if (organization is null)
        {
            return Result.Fail("Organization not found.");
        }

        user.Organization = organization;
        user.OrganizationID = organization.ID;
        user.IsAdministrator = invite.IsAdmin;
        organization.RemotelyUsers.Add(user);

        await dbContext.SaveChangesAsync();

        dbContext.InviteLinks.Remove(invite);
        dbContext.SaveChanges();
        return Result.Ok();
    }

    public void RemoveDevices(string[] deviceIDs)
    {
        using var dbContext = _appDbFactory.GetContext();

        var devices = dbContext.Devices
            .Include(x => x.ScriptResults)
            .Include(x => x.ScriptRuns)
            .Include(x => x.ScriptSchedules)
            .Include(x => x.DeviceGroup)
            .Include(x => x.Alerts)
            .Where(x => deviceIDs.Contains(x.ID));

        dbContext.Devices.RemoveRange(devices);
        dbContext.SaveChanges();
    }

    public async Task<bool> RemoveUserFromDeviceGroup(string orgID, string groupID, string userID)
    {
        using var dbContext = _appDbFactory.GetContext();

        var deviceGroup = await dbContext.DeviceGroups
            .Include(x => x.Users)
            .ThenInclude(x => x.DeviceGroups)
            .FirstOrDefaultAsync(x =>
                x.ID == groupID &&
                x.OrganizationID == orgID);

        if (deviceGroup?.Users?.Any(x => x.Id == userID) != true)
        {
            return false;
        }

        var user = deviceGroup.Users.FirstOrDefault(x => x.Id == userID);

        if (user is null)
        {
            return false;
        }

        user.DeviceGroups.Remove(deviceGroup);
        deviceGroup.Users.Remove(user);

        await dbContext.SaveChangesAsync();
        return true;
    }

    public async Task<Result> RenameApiToken(string userName, string tokenId, string tokenName)
    {
        using var dbContext = _appDbFactory.GetContext();

        var user = await dbContext.Users.FirstOrDefaultAsync(x => x.UserName == userName);
        if (user is null)
        {
            return Result.Fail("User not found.");
        }

        var token = await dbContext.ApiTokens.FirstOrDefaultAsync(x =>
            x.OrganizationID == user.OrganizationID &&
            x.ID == tokenId);

        if (token is null)
        {
            return Result.Fail("API token not found.");
        }

        token.Name = tokenName;
        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task ResetBranding(string organizationId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var organization = await dbContext.Organizations
           .Include(x => x.BrandingInfo)
           .FirstOrDefaultAsync(x => x.ID == organizationId);

        if (organization?.BrandingInfo is null)
        {
            return;
        }

        // Só os valores: a chave e a organização continuam (SetValues tentava zerar a chave).
        var branding = organization.BrandingInfo;
        var defaults = BrandingInfo.Default;
        branding.Product = defaults.Product;
        branding.Icon = defaults.Icon;
        branding.PromptTitle = null;
        branding.PromptMessage = null;
        branding.PromptAllowText = null;
        branding.PromptDenyText = null;
        branding.SupportContact = null;
        branding.ControlStatusText = null;
        branding.ViewStatusText = null;
        branding.AccentColor = null;
        branding.ChatWelcomeMessage = null;
        branding.LostModeMessage = null;
        branding.LostModePhone = null;
        branding.PanelName = null;
        branding.PanelTagline = null;
        branding.PanelShowLogo = false;

        await dbContext.SaveChangesAsync();
    }

    public async Task SaveSettings(SettingsModel settings)
    {
        using var dbContext = _appDbFactory.GetContext();
        await dbContext.SaveAppSettings(settings);
        InvalidateSettings();
    }

    public async Task SetAllDevicesNotOnline()
    {
        using var dbContext = _appDbFactory.GetContext();

        await dbContext.Devices.ForEachAsync(x =>
        {
            x.IsOnline = false;
        });
        await dbContext.SaveChangesAsync();
    }

    public async Task<List<OrganizationSummary>> GetOrganizationSummaries()
    {
        using var dbContext = _appDbFactory.GetContext();

        var orgs = await dbContext.Organizations
            .AsNoTracking()
            .Select(x => new { x.ID, x.OrganizationName, x.IsDefaultOrganization })
            .ToListAsync();
        var users = await dbContext.Users.AsNoTracking()
            .GroupBy(x => x.OrganizationID)
            .Select(g => new { g.Key, Count = g.Count(), Admins = g.Count(x => x.IsAdministrator) })
            .ToListAsync();
        var groups = await dbContext.DeviceGroups.AsNoTracking()
            .GroupBy(x => x.OrganizationID).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var devices = await dbContext.Devices.AsNoTracking()
            .GroupBy(x => x.OrganizationID).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var tags = await dbContext.OrganizationTags.AsNoTracking()
            .GroupBy(x => x.OrganizationID).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var inviteCutoff = DateTimeOffset.Now - InviteLifetime;
        var invites = (await dbContext.InviteLinks.AsNoTracking()
                .Select(x => new { x.OrganizationID, x.DateSent })
                .ToListAsync())
            .Where(x => x.DateSent >= inviteCutoff)
            .GroupBy(x => x.OrganizationID)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToList();

        return orgs
            .Select(o =>
            {
                var u = users.FirstOrDefault(x => x.Key == o.ID);
                return new OrganizationSummary(
                    o.ID,
                    string.IsNullOrWhiteSpace(o.OrganizationName) ? "(sem nome)" : o.OrganizationName,
                    o.IsDefaultOrganization,
                    u?.Count ?? 0,
                    u?.Admins ?? 0,
                    groups.FirstOrDefault(x => x.Key == o.ID)?.Count ?? 0,
                    devices.FirstOrDefault(x => x.Key == o.ID)?.Count ?? 0,
                    tags.FirstOrDefault(x => x.Key == o.ID)?.Count ?? 0,
                    invites.FirstOrDefault(x => x.Key == o.ID)?.Count ?? 0);
            })
            .OrderByDescending(x => x.IsDefault)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task SetIsDefaultOrganization(string orgID, bool isDefault)
    {
        using var dbContext = _appDbFactory.GetContext();

        var organization = await dbContext.Organizations.FindAsync(orgID);
        if (organization is null)
        {
            return;
        }

        if (isDefault)
        {
            await dbContext.Organizations.ForEachAsync(x => x.IsDefaultOrganization = false);
        }

        organization.IsDefaultOrganization = isDefault;
        await dbContext.SaveChangesAsync();
    }

    public async Task SetIsServerAdmin(string targetUserId, bool isServerAdmin, string callerUserId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var caller = await dbContext.Users.FindAsync(callerUserId);
        if (caller?.IsServerAdmin != true)
        {
            return;
        }

        var targetUser = await dbContext.Users.FindAsync(targetUserId);

        if (targetUser is null)
        {
            return;
        }

        if (caller.Id == targetUser.Id)
        {
            // A server admin can't change themselves.
            return;
        }

        targetUser.IsServerAdmin = isServerAdmin;
        await dbContext.SaveChangesAsync();
    }

    public void SetServerVerificationToken(string deviceID, string verificationToken)
    {
        using var dbContext = _appDbFactory.GetContext();

        var device = dbContext.Devices.Find(deviceID);
        if (device != null)
        {
            device.ServerVerificationToken = verificationToken;
            dbContext.SaveChanges();
        }
    }

    public async Task UpdateBrandingInfo(
        string organizationId,
        string productName,
        byte[] iconBytes)
    {
        using var dbContext = _appDbFactory.GetContext();

        var organization = await dbContext.Organizations
            .Include(x => x.BrandingInfo)
            .FirstOrDefaultAsync(x => x.ID == organizationId);

        if (organization is null)
        {
            return;
        }

        organization.BrandingInfo ??= new BrandingInfo();

        organization.BrandingInfo.Product = productName;

        if (iconBytes?.Any() == true)
        {
            organization.BrandingInfo.Icon = iconBytes;
        }

        await dbContext.SaveChangesAsync();
    }

    public async Task RemoveBrandingIcon(string organizationId)
    {
        using var dbContext = _appDbFactory.GetContext();
        var branding = await dbContext.BrandingInfos.FirstOrDefaultAsync(x => x.OrganizationId == organizationId);
        if (branding is null)
        {
            return;
        }
        branding.Icon = BrandingInfo.Default.Icon;
        branding.PanelShowLogo = false;
        await dbContext.SaveChangesAsync();
    }

    public async Task UpdateBrandingTexts(string organizationId, BrandingInfo texts)
    {
        using var dbContext = _appDbFactory.GetContext();

        var organization = await dbContext.Organizations
            .Include(x => x.BrandingInfo)
            .FirstOrDefaultAsync(x => x.ID == organizationId);

        if (organization is null)
        {
            return;
        }

        static string? Clean(string? value, int max)
        {
            var trimmed = value?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed.Length > max ? trimmed[..max] : trimmed;
        }

        organization.BrandingInfo ??= new BrandingInfo();
        var branding = organization.BrandingInfo;
        branding.PromptTitle = Clean(texts.PromptTitle, 120);
        branding.PromptMessage = Clean(texts.PromptMessage, 600);
        branding.PromptAllowText = Clean(texts.PromptAllowText, 30);
        branding.PromptDenyText = Clean(texts.PromptDenyText, 30);
        branding.SupportContact = Clean(texts.SupportContact, 200);
        branding.ControlStatusText = Clean(texts.ControlStatusText, 120);
        branding.ViewStatusText = Clean(texts.ViewStatusText, 120);
        branding.AccentColor = Remotely.Shared.Models.BrandingTexts.IsColor(texts.AccentColor) ? texts.AccentColor!.ToUpperInvariant() : null;
        branding.ChatWelcomeMessage = Clean(texts.ChatWelcomeMessage, 600);
        branding.LostModeMessage = Clean(texts.LostModeMessage, Remotely.Shared.Models.LocationRules.MaxMessageLength);
        branding.LostModePhone = Clean(texts.LostModePhone, 60);
        branding.PanelName = Clean(texts.PanelName, 60);
        branding.PanelTagline = Clean(texts.PanelTagline, 160);
        branding.PanelShowLogo = texts.PanelShowLogo;

        await dbContext.SaveChangesAsync();
    }

    public async Task UpdateDevice(string deviceId, string? tag, string? alias, string? deviceGroupId, string? notes)
    {
        using var dbContext = _appDbFactory.GetContext();

        var device = await dbContext.Devices
            .Include(x => x.DeviceGroup)
            .FirstOrDefaultAsync(x => x.ID == deviceId);

        if (device is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(deviceGroupId))
        {
            device.DeviceGroup?.Devices?.RemoveAll(x => x.ID == deviceId);
            device.DeviceGroup = null;
            device.DeviceGroupID = null;
        }
        else if (await dbContext.DeviceGroups.AnyAsync(x => x.ID == deviceGroupId && x.OrganizationID == device.OrganizationID))
        {
            device.DeviceGroupID = deviceGroupId;
        }

        // Novas tags só do cadastro; as que o computador já tinha continuam.
        var current = DeviceTags.Parse(device.Tags);
        var catalog = string.IsNullOrEmpty(device.OrganizationID)
            ? []
            : await KeepCatalogTags(device.OrganizationID, DeviceTags.Parse(tag));
        device.Tags = DeviceTags.Join(DeviceTags.Parse(tag)
            .Where(x => current.Contains(x, StringComparer.OrdinalIgnoreCase) || catalog.Contains(x, StringComparer.OrdinalIgnoreCase))
            .Select(x => catalog.FirstOrDefault(c => c.Equals(x, StringComparison.OrdinalIgnoreCase)) ?? x));
        device.Alias = alias;
        device.Notes = notes;
        await dbContext.SaveChangesAsync();
    }

    public async Task<Result<Device>> UpdateDevice(DeviceSetupOptions deviceOptions, string organizationId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var device = await dbContext.Devices.FindAsync(deviceOptions.DeviceID);
        if (device == null || device.OrganizationID != organizationId)
        {
            return Result.Fail<Device>("Device not found.");
        }

        var group = await dbContext.DeviceGroups.FirstOrDefaultAsync(x =>
          x.Name.ToLower() == $"{deviceOptions.DeviceGroupName}".ToLower() &&
          x.OrganizationID == device.OrganizationID);
        device.DeviceGroup = group;

        device.Alias = deviceOptions.DeviceAlias;
        await dbContext.SaveChangesAsync();
        return Result.Ok(device);
    }

    public async Task<Result> UpdateOrganizationName(string orgId, string newName)
    {
        using var dbContext = _appDbFactory.GetContext();

        var org = await dbContext.Organizations.FirstOrDefaultAsync(x => x.ID == orgId);

        if (org is null)
        {
            return Result.Fail("Organization not found.");
        }
        
        org.OrganizationName = newName;
        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task UpdateTags(string deviceID, string tags)
    {
        using var dbContext = _appDbFactory.GetContext();

        var device = await dbContext.Devices.FindAsync(deviceID);
        if (device?.OrganizationID is null)
        {
            return;
        }

        device.Tags = DeviceTags.Join(await KeepCatalogTags(device.OrganizationID, DeviceTags.Parse(tags)));
        await dbContext.SaveChangesAsync();
    }

    public async Task<Result<List<string>>> UpdateUserProfile(string orgId, string targetUserId, UserProfileModel profile, bool includeAdminFields)
    {
        using var dbContext = _appDbFactory.GetContext();

        var user = await dbContext.Users.FirstOrDefaultAsync(x => x.Id == targetUserId && x.OrganizationID == orgId);
        if (user is null)
        {
            return Result.Fail<List<string>>("Usuário não encontrado.");
        }

        var changed = profile.ApplyTo(user, includeAdminFields);
        if (changed.Count > 0)
        {
            await dbContext.SaveChangesAsync();
        }
        return Result.Ok(changed);
    }

    public async Task<RemotelyUser?> GetUserById(string userId)
    {
        using var dbContext = _appDbFactory.GetContext();
        return await dbContext.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
    }

    public async Task SetPasswordChangedAt(string userId, DateTimeOffset when)
    {
        using var dbContext = _appDbFactory.GetContext();
        var user = await dbContext.Users.FirstOrDefaultAsync(x => x.Id == userId);
        if (user is null)
        {
            return;
        }
        user.PasswordChangedAt = when;
        await dbContext.SaveChangesAsync();
    }

    public async Task SetSeeUngroupedDevices(string orgId, IReadOnlyCollection<string> userIds, bool value)
    {
        if (userIds.Count == 0)
        {
            return;
        }
        using var dbContext = _appDbFactory.GetContext();
        var users = await dbContext.Users
            .Where(x => x.OrganizationID == orgId && userIds.Contains(x.Id))
            .ToListAsync();
        foreach (var user in users)
        {
            user.SeeUngroupedDevices = value;
        }
        await dbContext.SaveChangesAsync();
    }

    public async Task<Result<int>> MoveDevicesToGroup(RemotelyUser user, IReadOnlyCollection<string> deviceIds, string? groupId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var actor = await dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == user.Id);
        if (actor is null)
        {
            return Result.Fail<int>("Usuário não encontrado.");
        }

        DeviceGroup? group = null;
        if (!string.IsNullOrWhiteSpace(groupId))
        {
            group = await dbContext.DeviceGroups
                .Include(x => x.Users)
                .FirstOrDefaultAsync(x => x.ID == groupId && x.OrganizationID == actor.OrganizationID);
            if (group is null)
            {
                return Result.Fail<int>("Grupo não encontrado.");
            }
            if (!actor.IsAdministrator && !group.Users.Any(x => x.Id == actor.Id))
            {
                return Result.Fail<int>("Você só pode colocar computadores em grupos dos quais participa.");
            }
        }
        else if (!actor.IsAdministrator && !actor.SeeUngroupedDevices)
        {
            return Result.Fail<int>("Seu perfil não enxerga computadores sem grupo; escolha um grupo.");
        }

        var ids = deviceIds.ToArray();
        var devices = await dbContext.Devices
            .Where(x => ids.Contains(x.ID))
            .Where(DeviceAccess.VisibleTo(actor))
            .ToListAsync();

        var changed = 0;
        foreach (var device in devices.Where(x => x.DeviceGroupID != group?.ID))
        {
            device.DeviceGroupID = group?.ID;
            changed++;
        }
        await dbContext.SaveChangesAsync();
        return Result.Ok(changed);
    }

    public async Task<List<(string Tag, int Count)>> GetDeviceTagUsage(RemotelyUser user)
    {
        using var dbContext = _appDbFactory.GetContext();

        var actor = await dbContext.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == user.Id);
        if (actor?.OrganizationID is null)
        {
            return [];
        }

        var catalog = await GetOrganizationTags(actor.OrganizationID);

        var tagFields = await dbContext.Devices
            .AsNoTracking()
            .Where(DeviceAccess.VisibleTo(actor))
            .Where(x => x.Tags != null && x.Tags != "")
            .Select(x => x.Tags)
            .ToListAsync();

        var counts = CountTags(tagFields);
        return catalog
            .Select(x => (x.Name, counts.GetValueOrDefault(x.Name)))
            .OrderByDescending(x => x.Item2)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static Dictionary<string, int> CountTags(IEnumerable<string?> tagFields)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tagFields.SelectMany(DeviceTags.Parse))
        {
            counts[tag] = counts.GetValueOrDefault(tag) + 1;
        }
        return counts;
    }

    public async Task<List<OrganizationTag>> GetOrganizationTags(string orgId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var tags = await dbContext.OrganizationTags
            .AsNoTracking()
            .Where(x => x.OrganizationID == orgId)
            .ToListAsync();

        if (tags.Count == 0)
        {
            // Primeira vez: as tags que já estão nos computadores entram no cadastro (nada se perde).
            // Com trava: a tela pede o cadastro de vários lugares ao mesmo tempo e duplicaria as tags.
            await _tagSeedLock.WaitAsync();
            try
            {
                tags = await dbContext.OrganizationTags
                    .AsNoTracking()
                    .Where(x => x.OrganizationID == orgId)
                    .ToListAsync();
                if (tags.Count == 0)
                {
                    tags = await SeedOrganizationTags(dbContext, orgId);
                }
            }
            finally
            {
                _tagSeedLock.Release();
            }
        }

        return tags.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static readonly SemaphoreSlim _tagSeedLock = new(1, 1);

    private static async Task<List<OrganizationTag>> SeedOrganizationTags(AppDb dbContext, string orgId)
    {
        {
            var tagFields = await dbContext.Devices
                .AsNoTracking()
                .Where(x => x.OrganizationID == orgId && x.Tags != null && x.Tags != "")
                .Select(x => x.Tags)
                .ToListAsync();

            var seeded = tagFields
                .SelectMany(DeviceTags.Parse)
                .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.GroupBy(x => x).OrderByDescending(x => x.Count()).First().Key)
                .Take(MaxOrganizationTags)
                .Select(name => new OrganizationTag
                {
                    OrganizationID = orgId,
                    Name = name,
                    Color = DeviceTags.ColorIndex(name)
                })
                .ToList();

            if (seeded.Count > 0)
            {
                dbContext.OrganizationTags.AddRange(seeded);
                await dbContext.SaveChangesAsync();
            }
            return seeded;
        }
    }

    private const int MaxOrganizationTags = 200;

    /// <summary>Por quanto tempo um convite vale.</summary>
    public static readonly TimeSpan InviteLifetime = TimeSpan.FromDays(7);

    public async Task<Dictionary<string, int>> GetTagDeviceCounts(string orgId)
    {
        using var dbContext = _appDbFactory.GetContext();
        var tagFields = await dbContext.Devices
            .AsNoTracking()
            .Where(x => x.OrganizationID == orgId && x.Tags != null && x.Tags != "")
            .Select(x => x.Tags)
            .ToListAsync();
        return CountTags(tagFields);
    }

    public async Task<List<(string Tag, int Count)>> GetUncatalogedDeviceTags(string orgId)
    {
        var catalog = (await GetOrganizationTags(orgId)).Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var counts = await GetTagDeviceCounts(orgId);
        return counts
            .Where(x => !catalog.Contains(x.Key))
            .Select(x => (x.Key, x.Value))
            .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<Result<OrganizationTag>> SaveOrganizationTag(string orgId, OrganizationTag tag)
    {
        var name = DeviceTags.Normalize(tag.Name);
        if (name.Length == 0)
        {
            return Result.Fail<OrganizationTag>("Informe o nome da tag (letras, números e espaços).");
        }
        // Caracteres seguros: o nome vai para dentro dos scripts de instalação.
        if (!name.All(c => char.IsLetterOrDigit(c) || " -_./+#&()".Contains(c)))
        {
            return Result.Fail<OrganizationTag>("Use só letras, números, espaço e - _ . / + # & ( ) no nome da tag.");
        }
        var description = string.IsNullOrWhiteSpace(tag.Description) ? null : tag.Description.Trim();
        if (description?.Length > 200)
        {
            description = description[..200];
        }

        using var dbContext = _appDbFactory.GetContext();

        var existing = await dbContext.OrganizationTags
            .Where(x => x.OrganizationID == orgId)
            .ToListAsync();

        var current = existing.FirstOrDefault(x => x.ID == tag.ID);
        if (existing.Any(x => x.ID != current?.ID && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            return Result.Fail<OrganizationTag>($"Já existe a tag \"{name}\".");
        }

        if (current is null)
        {
            if (existing.Count >= MaxOrganizationTags)
            {
                return Result.Fail<OrganizationTag>($"Limite de {MaxOrganizationTags} tags atingido.");
            }
            current = new OrganizationTag { OrganizationID = orgId };
            dbContext.OrganizationTags.Add(current);
        }
        else if (!current.Name.Equals(name, StringComparison.Ordinal))
        {
            // Renomear: troca o nome em todos os computadores que têm a tag antiga.
            var oldName = current.Name;
            var devices = await dbContext.Devices
                .Where(x => x.OrganizationID == orgId && x.Tags != null && x.Tags != "")
                .ToListAsync();
            foreach (var device in devices.Where(x => DeviceTags.Has(x.Tags, oldName)))
            {
                device.Tags = DeviceTags.Join(DeviceTags.Parse(device.Tags)
                    .Select(x => x.Equals(oldName, StringComparison.OrdinalIgnoreCase) ? name : x));
            }
        }

        current.Name = name;
        current.Color = Math.Clamp(tag.Color, 0, 7);
        current.Description = description;
        await dbContext.SaveChangesAsync();
        return Result.Ok(current);
    }

    public async Task<Result<int>> DeleteOrganizationTag(string orgId, string tagId)
    {
        using var dbContext = _appDbFactory.GetContext();

        var tag = await dbContext.OrganizationTags.FirstOrDefaultAsync(x => x.ID == tagId && x.OrganizationID == orgId);
        if (tag is null)
        {
            return Result.Fail<int>("Tag não encontrada.");
        }

        dbContext.OrganizationTags.Remove(tag);
        var changed = await RemoveTagFromDevices(dbContext, orgId, tag.Name);
        await dbContext.SaveChangesAsync();
        return Result.Ok(changed);
    }

    public async Task<Result<int>> RemoveTagFromAllDevices(string orgId, string tag)
    {
        using var dbContext = _appDbFactory.GetContext();
        var changed = await RemoveTagFromDevices(dbContext, orgId, tag);
        await dbContext.SaveChangesAsync();
        return Result.Ok(changed);
    }

    private static async Task<int> RemoveTagFromDevices(AppDb dbContext, string orgId, string tag)
    {
        var devices = await dbContext.Devices
            .Where(x => x.OrganizationID == orgId && x.Tags != null && x.Tags != "")
            .ToListAsync();
        var changed = 0;
        foreach (var device in devices.Where(x => DeviceTags.Has(x.Tags, tag)))
        {
            device.Tags = DeviceTags.Remove(device.Tags, [tag]);
            changed++;
        }
        return changed;
    }

    public async Task<List<string>> KeepCatalogTags(string orgId, IEnumerable<string> tags)
    {
        var wanted = tags.ToList();
        if (wanted.Count == 0)
        {
            return [];
        }
        var catalog = await GetOrganizationTags(orgId);
        return wanted
            .Select(x => catalog.FirstOrDefault(c => c.Name.Equals(DeviceTags.Normalize(x), StringComparison.OrdinalIgnoreCase))?.Name)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<Result<int>> ChangeDeviceTags(RemotelyUser user, IReadOnlyCollection<string> deviceIds, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove)
    {
        using var dbContext = _appDbFactory.GetContext();

        var actor = await dbContext.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == user.Id);
        if (actor is null)
        {
            return Result.Fail<int>("Usuário não encontrado.");
        }
        if (!actor.IsAdministrator || actor.OrganizationID is null)
        {
            return Result.Fail<int>("Só administradores mudam as tags dos computadores.");
        }

        var toAdd = await KeepCatalogTags(actor.OrganizationID, add);

        var ids = deviceIds.ToArray();
        var devices = await dbContext.Devices
            .Where(x => ids.Contains(x.ID))
            .Where(DeviceAccess.VisibleTo(actor))
            .ToListAsync();

        var changed = 0;
        foreach (var device in devices)
        {
            var updated = DeviceTags.Remove(DeviceTags.Add(device.Tags, toAdd), remove);
            if (!string.Equals(updated, device.Tags, StringComparison.Ordinal))
            {
                device.Tags = updated;
                changed++;
            }
        }
        await dbContext.SaveChangesAsync();
        return Result.Ok(changed);
    }

    public async Task<Result> UpdateDeviceGroup(string orgId, DeviceGroup changes)
    {
        var name = changes.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Fail("Informe o nome do grupo.");
        }
        if (name.Length > 200)
        {
            return Result.Fail("O nome pode ter até 200 caracteres.");
        }

        using var dbContext = _appDbFactory.GetContext();
        var group = await dbContext.DeviceGroups.FirstOrDefaultAsync(x => x.ID == changes.ID && x.OrganizationID == orgId);
        if (group is null)
        {
            return Result.Fail("Grupo não encontrado.");
        }

        if (!string.Equals(group.Name, name, StringComparison.Ordinal) &&
            await dbContext.DeviceGroups.AnyAsync(x => x.OrganizationID == orgId && x.ID != group.ID && x.Name.ToLower() == name.ToLower()))
        {
            return Result.Fail("Já existe um grupo com esse nome.");
        }

        group.Name = name;
        group.RemoteControlConsent = string.IsNullOrWhiteSpace(changes.RemoteControlConsent) ? null : RemoteControlPolicy.Normalize(changes.RemoteControlConsent);
        group.RemoteControlConsentSeconds = Remotely.Shared.Models.BrandingTexts.NormalizeAutoAcceptSeconds(changes.RemoteControlConsentSeconds);
        group.NotifyRemoteSessions = changes.NotifyRemoteSessions;
        var privacy = RemoteControlPolicy.NormalizePrivacy(changes.PrivacyScreen);
        group.PrivacyScreen = privacy == PrivacyScreenModes.Allow ? null : privacy;
        group.RecordSessions = changes.RecordSessions;
        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public Dictionary<string, int> CountDevicesByGroup(string orgId)
    {
        using var dbContext = _appDbFactory.GetContext();
        return dbContext.Devices
            .Where(x => x.OrganizationID == orgId)
            .GroupBy(x => x.DeviceGroupID ?? "")
            .Select(x => new { x.Key, Count = x.Count() })
            .ToDictionary(x => x.Key, x => x.Count);
    }

    public async Task SetLastLogin(string userId)
    {
        try
        {
            using var dbContext = _appDbFactory.GetContext();
            var user = await dbContext.Users.FirstOrDefaultAsync(x => x.Id == userId);
            if (user is null)
            {
                return;
            }
            user.LastLoginAt = DateTimeOffset.Now;
            await dbContext.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Não foi possível registrar o último acesso do usuário {id}.", userId);
        }
    }

    public async Task<Result> UpdateUserOptions(string userName, RemotelyUserOptions options)
    {
        using var dbContext = _appDbFactory.GetContext();

        var user = await dbContext.Users.FirstOrDefaultAsync(x => x.UserName == userName);

        if (user is null)
        {
            return Result.Fail("User not found.");
        }
        user.UserOptions = options;
        await dbContext.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<bool> ValidateApiKey(string keyId, string apiSecret, string requestPath, string remoteIP)
    {
        using var dbContext = _appDbFactory.GetContext();

        var hasher = new PasswordHasher<string>();
        var token = await dbContext.ApiTokens.FirstOrDefaultAsync(x => x.ID == keyId);

        var secretOk =
            !string.IsNullOrWhiteSpace(token?.Secret) &&
            hasher.VerifyHashedPassword(string.Empty, token.Secret, apiSecret) == PasswordVerificationResult.Success;
        // Chave desativada ou vencida não entra, mesmo com o segredo certo.
        var isValid = secretOk && !token!.Disabled && (token.ExpiresAt is null || token.ExpiresAt > DateTimeOffset.Now);

        if (token is not null && secretOk)
        {
            token.LastUsed = DateTimeOffset.Now;
            token.LastUsedIp = remoteIP.Length > 64 ? remoteIP[..64] : remoteIP;
            token.UseCount++;
            await dbContext.SaveChangesAsync();
        }

        _logger.LogInformation(
            "API token used.  Token: {keyId}.  Path: {requestPath}.  Validated: {isValid}.  Remote IP: {remoteIP}", 
            keyId,
            requestPath,
            isValid,
            remoteIP);

        return isValid;
    }

    private async Task<string> AddSharedFileImpl(
        string fileName,
        byte[] fileContents,
        string contentType,
        string organizationId)
    {
        var settings = await GetSettings();
        using var dbContext = _appDbFactory.GetContext();

        var expirationDate = settings.RetentionCutoff(DateTimeOffset.Now);
        var expiredFiles = dbContext.SharedFiles.Where(x => x.Timestamp < expirationDate);
        dbContext.RemoveRange(expiredFiles);

        var sharedFile = new SharedFile()
        {
            FileContents = fileContents,
            FileName = fileName,
            ContentType = contentType,
            // Sem organização (enviado pelo agente ou pelo app do usuário): nulo, não vazio.
            OrganizationID = string.IsNullOrWhiteSpace(organizationId) ? null : organizationId
        };

        dbContext.SharedFiles.Add(sharedFile);

        await dbContext.SaveChangesAsync();
        return sharedFile.ID;
    }

    private string[] FilterUsersByDevicePermissionInternal(AppDb dbContext, IEnumerable<string> userIDs, string deviceID)
    {
        var device = dbContext.Devices
             .AsNoTracking()
             .Include(x => x.DeviceGroup)
             .ThenInclude(x => x!.Users)
             .FirstOrDefault(x => x.ID == deviceID);

        if (device is null)
        {
            return [];
        }

        var groupMembers = device.DeviceGroup?.Users.Select(x => x.Id).ToArray() ?? [];
        var candidates = userIDs.ToArray();

        return dbContext.Users
            .Where(x => candidates.Contains(x.Id))
            .Where(DeviceAccess.CanSee(device, groupMembers))
            .Select(x => x.Id)
            .ToArray();
    }
}