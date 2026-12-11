using Remotely.Server.Extensions;
using Microsoft.EntityFrameworkCore;
using Remotely.Server.Data;
using Remotely.Server.Models;
using Remotely.Shared.Entities;
using Remotely.Shared.Primitives;
using System.Text.Json;

namespace Remotely.Server.Services;

public interface IAccessProfileService
{
    Task<Result> AssignUser(string organizationId, string userId, string? profileId);
    Task<Result> DeleteProfile(string organizationId, string profileId);
    UserPermissions GetPermissions(RemotelyUser? user);
    RemoteControlPermissions GetRemoteControlPermissions(RemotelyUser? user);
    AccessProfile? GetProfileForUser(RemotelyUser user);
    IReadOnlyList<AccessProfile> GetProfiles(string organizationId);
    Task<Result<AccessProfile>> SaveProfile(string organizationId, AccessProfile profile);
}

/// <summary>
/// Guarda os perfis de acesso na tabela KeyValueRecords (um registro com todos os perfis,
/// por organização), sem exigir migração de banco. Os grupos visíveis de um perfil são
/// aplicados como associação dos usuários aos grupos de dispositivos, que é o que o resto
/// do sistema (painel, hubs e API) já usa para filtrar dispositivos.
/// </summary>
public class AccessProfileService : IAccessProfileService
{
    // Chave fixa do registro em KeyValueRecords.
    public static readonly Guid DbKey = Guid.Parse("6f0d3f6e-6a52-4c1f-9b0e-3a1c2d7e5b41");

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IAppDbFactory _appDbFactory;
    private readonly ILogger<AccessProfileService> _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly object _cacheLock = new();
    private Dictionary<string, List<AccessProfile>>? _cache;

    public AccessProfileService(IAppDbFactory appDbFactory, ILogger<AccessProfileService> logger)
    {
        _appDbFactory = appDbFactory;
        _logger = logger;
    }

    public IReadOnlyList<AccessProfile> GetProfiles(string organizationId)
    {
        var all = Load();
        // Prontos primeiro (Técnico, Somente leitura), depois os da organização em ordem alfabética.
        return ProfilesFor(all, organizationId)
            .Select(x => x.Clone())
            .OrderBy(x => x.BuiltIn switch { BuiltInProfiles.Technician => 0, BuiltInProfiles.ReadOnly => 1, _ => 2 })
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public AccessProfile? GetProfileForUser(RemotelyUser user)
    {
        var all = Load();
        return ProfilesFor(all, user.OrganizationID).FirstOrDefault(x => x.UserIds.Contains(user.Id))?.Clone();
    }

    /// <summary>
    /// Perfis da organização com os dois prontos sempre presentes e com as permissões de fábrica
    /// (o que estiver guardado neles, além dos membros, é ignorado).
    /// </summary>
    private static List<AccessProfile> ProfilesFor(Dictionary<string, List<AccessProfile>> all, string organizationId)
    {
        if (!all.TryGetValue(organizationId, out var profiles))
        {
            profiles = new List<AccessProfile>();
            all[organizationId] = profiles;
        }

        foreach (var (key, id) in new[] { (BuiltInProfiles.Technician, BuiltInProfiles.TechnicianId), (BuiltInProfiles.ReadOnly, BuiltInProfiles.ReadOnlyId) })
        {
            var index = profiles.FindIndex(x => x.BuiltIn == key || x.Id == id);
            if (index < 0)
            {
                profiles.Add(BuiltInProfiles.Create(key));
            }
            else
            {
                profiles[index].BuiltIn = key;
                profiles[index] = BuiltInProfiles.Normalize(profiles[index]);
            }
        }
        return profiles;
    }

    public UserPermissions GetPermissions(RemotelyUser? user)
    {
        if (user is null)
        {
            return new UserPermissions(false, false, false, false, null);
        }

        if (user.IsAdministrator)
        {
            return UserPermissions.Full;
        }

        // Sem perfil conta como Técnico (o mesmo acesso de antes dos perfis prontos existirem).
        var profile = GetProfileForUser(user) ?? BuiltInProfiles.Create(BuiltInProfiles.Technician);

        return new UserPermissions(
            profile.AllowRemoteControl,
            profile.AllowScripts,
            profile.AllowDeviceManagement,
            profile.AllowRepairs,
            profile.Name);
    }

    public RemoteControlPermissions GetRemoteControlPermissions(RemotelyUser? user)
    {
        if (user is null)
        {
            return RemoteControlPermissions.None;
        }

        if (user.IsAdministrator)
        {
            return RemoteControlPermissions.Full;
        }

        var profile = GetProfileForUser(user) ?? BuiltInProfiles.Create(BuiltInProfiles.Technician);

        if (!profile.AllowRemoteControl)
        {
            return RemoteControlPermissions.None;
        }

        return new RemoteControlPermissions(
            profile.AllowRemoteInput,
            profile.AllowRemoteFiles,
            profile.AllowRemoteClipboard,
            profile.AllowRemoteSystemActions);
    }

    public async Task<Result<AccessProfile>> SaveProfile(string organizationId, AccessProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Name))
        {
            return Result.Fail<AccessProfile>("Informe o nome do perfil.");
        }

        profile.Name = profile.Name.Trim();
        if (profile.Name.Length > 60)
        {
            return Result.Fail<AccessProfile>("O nome do perfil pode ter até 60 caracteres.");
        }

        await _writeLock.WaitAsync();
        try
        {
            var all = Load();
            var profiles = ProfilesFor(all, organizationId);

            // Perfil pronto: só os membros mudam (as permissões são as de fábrica).
            var builtIn = profiles.FirstOrDefault(x => x.Id == profile.Id && x.IsBuiltIn);
            if (builtIn is not null)
            {
                var members = profile.UserIds.ToList();
                profile = builtIn.Clone();
                profile.UserIds = members;
            }
            else if (profiles.Any(x => x.Id != profile.Id &&
                string.Equals(x.Name, profile.Name, StringComparison.OrdinalIgnoreCase)))
            {
                return Result.Fail<AccessProfile>("Já existe um perfil com esse nome.");
            }

            using var dbContext = _appDbFactory.GetContext();
            var validGroupIds = dbContext.DeviceGroups
                .Where(x => x.OrganizationID == organizationId)
                .Select(x => x.ID)
                .ToHashSet();
            var validUserIds = dbContext.Users
                .Where(x => x.OrganizationID == organizationId)
                .Select(x => x.Id)
                .ToHashSet();

            var previousMembers = profiles.FirstOrDefault(x => x.Id == profile.Id)?.UserIds.ToList() ?? new List<string>();
            var toSave = profile.Clone();
            toSave.DeviceGroupIds = toSave.DeviceGroupIds.Distinct().Where(validGroupIds.Contains).ToList();
            toSave.UserIds = toSave.UserIds.Distinct().Where(validUserIds.Contains).ToList();

            // Um usuário só pode estar em um perfil.
            foreach (var other in profiles.Where(x => x.Id != toSave.Id))
            {
                other.UserIds.RemoveAll(toSave.UserIds.Contains);
            }

            var index = profiles.FindIndex(x => x.Id == toSave.Id);
            if (index >= 0)
            {
                profiles[index] = toSave;
            }
            else
            {
                profiles.Add(toSave);
            }

            all[organizationId] = profiles;
            await Persist(dbContext, all);

            if (toSave.RestrictToGroups)
            {
                await ApplyGroups(dbContext, organizationId, toSave.UserIds, toSave.DeviceGroupIds);
            }

            await SetUngrouped(dbContext, organizationId, toSave.UserIds, toSave.ShowUngroupedDevices);
            // Quem saiu do perfil volta ao padrão de quem não tem perfil.
            await SetUngrouped(dbContext, organizationId, previousMembers.Except(toSave.UserIds), true);

            return Result.Ok(toSave.Clone());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while saving access profile.");
            return Result.Fail<AccessProfile>("Não foi possível salvar o perfil.");
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<Result> DeleteProfile(string organizationId, string profileId)
    {
        await _writeLock.WaitAsync();
        try
        {
            var all = Load();
            var profiles = ProfilesFor(all, organizationId);
            var removed = profiles.FirstOrDefault(x => x.Id == profileId);
            if (removed is null)
            {
                return Result.Fail("Perfil não encontrado.");
            }
            if (removed.IsBuiltIn)
            {
                return Result.Fail("Os perfis prontos não podem ser excluídos.");
            }
            profiles.Remove(removed);

            using var dbContext = _appDbFactory.GetContext();
            await Persist(dbContext, all);
            await SetUngrouped(dbContext, organizationId, removed.UserIds, true);
            return Result.Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while deleting access profile.");
            return Result.Fail("Não foi possível excluir o perfil.");
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<Result> AssignUser(string organizationId, string userId, string? profileId)
    {
        await _writeLock.WaitAsync();
        try
        {
            using var dbContext = _appDbFactory.GetContext();
            var dbUser = dbContext.Users.FirstOrDefault(x => x.Id == userId && x.OrganizationID == organizationId);
            if (dbUser is null)
            {
                return Result.Fail("Usuário não encontrado.");
            }

            var all = Load();
            var profiles = ProfilesFor(all, organizationId);

            // Administrador sem perfil escolhido sai de todos (perfis não valem para ele). Os demais sempre
            // ficam em um perfil: sem escolha, Técnico.
            AccessProfile? target = null;
            if (!dbUser.IsAdministrator || !string.IsNullOrWhiteSpace(profileId))
            {
                var wanted = string.IsNullOrWhiteSpace(profileId) ? BuiltInProfiles.TechnicianId : profileId;
                target = profiles.FirstOrDefault(x => x.Id == wanted);
                if (target is null)
                {
                    return Result.Fail("Perfil não encontrado.");
                }
            }

            foreach (var profile in profiles)
            {
                profile.UserIds.Remove(userId);
            }
            target?.UserIds.Add(userId);

            all[organizationId] = profiles;
            await Persist(dbContext, all);

            if (target?.RestrictToGroups == true)
            {
                await ApplyGroups(dbContext, organizationId, new[] { userId }, target.DeviceGroupIds);
            }

            await SetUngrouped(dbContext, organizationId, new[] { userId }, target?.ShowUngroupedDevices ?? true);

            return Result.Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while assigning access profile.");
            return Result.Fail("Não foi possível alterar o perfil do usuário.");
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private static async Task SetUngrouped(AppDb dbContext, string organizationId, IEnumerable<string> userIds, bool value)
    {
        var ids = userIds.ToHashSet();
        if (ids.Count == 0)
        {
            return;
        }
        var users = await dbContext.Users
            .Where(x => x.OrganizationID == organizationId && ids.Contains(x.Id))
            .ToListAsync();
        foreach (var user in users.Where(x => x.SeeUngroupedDevices != value))
        {
            user.SeeUngroupedDevices = value;
        }
        await dbContext.SaveChangesAsync();
    }

    private static async Task ApplyGroups(
        AppDb dbContext,
        string organizationId,
        IEnumerable<string> userIds,
        IEnumerable<string> groupIds)
    {
        var userIdSet = userIds.ToHashSet();
        var groupIdSet = groupIds.ToHashSet();
        if (userIdSet.Count == 0)
        {
            return;
        }

        var users = await dbContext.Users
            .Include(x => x.DeviceGroups)
            .Where(x => x.OrganizationID == organizationId && userIdSet.Contains(x.Id))
            .ToListAsync();

        var groups = await dbContext.DeviceGroups
            .Where(x => x.OrganizationID == organizationId && groupIdSet.Contains(x.ID))
            .ToListAsync();

        foreach (var user in users)
        {
            // Administradores enxergam tudo de qualquer forma; não mexe nos grupos deles.
            if (user.IsAdministrator)
            {
                continue;
            }

            user.DeviceGroups ??= new List<DeviceGroup>();
            user.DeviceGroups.Clear();
            foreach (var group in groups)
            {
                user.DeviceGroups.Add(group);
            }
        }

        await dbContext.SaveChangesAsync();
    }

    private Dictionary<string, List<AccessProfile>> Load()
    {
        lock (_cacheLock)
        {
            if (_cache is not null)
            {
                return Copy(_cache);
            }
        }

        // Sem catch de propósito: se o banco falhar, quem não é administrador fica sem acesso
        // (perfil vazio daria acesso total a todo mundo).
        using var dbContext = _appDbFactory.GetContext();
        var record = dbContext.KeyValueRecords.AsNoTracking().FirstOrDefault(x => x.Key == DbKey);
        var loaded = string.IsNullOrWhiteSpace(record?.Value)
            ? new()
            : JsonSerializer.Deserialize<Dictionary<string, List<AccessProfile>>>(record.Value, _jsonOptions) ?? new();

        lock (_cacheLock)
        {
            _cache = loaded;
            return Copy(_cache);
        }
    }

    private async Task Persist(AppDb dbContext, Dictionary<string, List<AccessProfile>> all)
    {
        await dbContext.SaveJsonRecord(DbKey, all, _jsonOptions);

        lock (_cacheLock)
        {
            _cache = Copy(all);
        }
    }

    private static Dictionary<string, List<AccessProfile>> Copy(Dictionary<string, List<AccessProfile>> source)
    {
        return source.ToDictionary(
            x => x.Key,
            x => x.Value.Select(p => p.Clone()).ToList());
    }
}
