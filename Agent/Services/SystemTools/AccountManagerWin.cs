using Monitaris.Shared.Models;
using System;
using System.Collections.Generic;
using System.DirectoryServices.AccountManagement;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace Monitaris.Agent.Services.SystemTools;

/// <summary>Aba Contas no Windows: contas locais (como no lusrmgr), sessões abertas e perfis.</summary>
[SupportedOSPlatform("windows")]
internal static class AccountManagerWin
{
    private const string AdministratorsSid = "S-1-5-32-544";

    /// <summary>RIDs das contas do sistema: Administrador, Convidado, DefaultAccount, WDAGUtilityAccount.</summary>
    private static readonly string[] _builtInRids = ["-500", "-501", "-503", "-504"];

    public static DeviceAccountsInfo GetInfo()
    {
        var info = new DeviceAccountsInfo();
        try
        {
            using var context = new PrincipalContext(ContextType.Machine);
            using var admins = GroupPrincipal.FindByIdentity(context, IdentityType.Sid, AdministratorsSid);
            info.AdminGroupName = admins?.Name;
            var adminSids = AdminMemberSids(admins?.Name);

            using var searcher = new PrincipalSearcher(new UserPrincipal(context));
            foreach (var principal in searcher.FindAll().OfType<UserPrincipal>())
            {
                using (principal)
                {
                    info.Users.Add(ToModel(principal, adminSids));
                }
            }
            info.Users = info.Users.OrderBy(x => x.IsBuiltIn).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex)
        {
            info.Error = "Não foi possível ler as contas locais: " + ex.Message;
        }

        info.Sessions = GetSessions();
        info.Profiles = GetProfiles();

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Domain, PartOfDomain FROM Win32_ComputerSystem");
            foreach (ManagementObject item in searcher.Get())
            {
                info.Domain = item["Domain"]?.ToString();
                info.IsDomainJoined = item["PartOfDomain"] is true;
            }
        }
        catch
        {
            // Sem WMI: só não mostra o domínio.
        }
        return info;
    }

    public static DeviceCommandResult Edit(DeviceAccountEdit edit)
    {
        try
        {
            if (edit.Operation == AccountOperations.Logoff)
            {
                if (edit.SessionId is not { } sessionId || sessionId <= 0)
                {
                    return DeviceCommandResult.Fail("Sessão inválida.");
                }
                return WTSLogoffSession(nint.Zero, sessionId, false)
                    ? DeviceCommandResult.Ok("Sessão encerrada. O que estava aberto e não salvo foi perdido.")
                    : DeviceCommandResult.Fail($"O Windows não encerrou a sessão (erro {Marshal.GetLastWin32Error()}).");
            }

            if (!AccountRules.IsValidWindowsName(edit.UserName, out var nameError))
            {
                return DeviceCommandResult.Fail(nameError);
            }

            var current = GetInfo();
            if (current.Error is not null)
            {
                return DeviceCommandResult.Fail(current.Error);
            }
            if (AccountRules.CheckSafety(edit, current.Users) is { } safety)
            {
                return DeviceCommandResult.Fail(safety);
            }

            using var context = new PrincipalContext(ContextType.Machine);
            using var admins = GroupPrincipal.FindByIdentity(context, IdentityType.Sid, AdministratorsSid);

            if (edit.Operation == AccountOperations.Create)
            {
                return Create(context, admins, edit);
            }

            using var user = UserPrincipal.FindByIdentity(context, IdentityType.SamAccountName, edit.UserName.Trim());
            if (user is null)
            {
                return DeviceCommandResult.Fail("A conta não existe mais.");
            }

            switch (edit.Operation)
            {
                case AccountOperations.Update:
                    return Update(user, admins, edit);

                case AccountOperations.SetPassword:
                    if (!AccountRules.IsValidPassword(edit.Password, out var passwordError))
                    {
                        return DeviceCommandResult.Fail(passwordError);
                    }
                    user.SetPassword(edit.Password!);
                    user.PasswordNotRequired = false;
                    user.Save();
                    if (edit.MustChangePassword == true)
                    {
                        user.ExpirePasswordNow();
                    }
                    return DeviceCommandResult.Ok(edit.MustChangePassword == true
                        ? $"Senha de \"{user.SamAccountName}\" definida. Será pedida uma nova no próximo logon."
                        : $"Senha de \"{user.SamAccountName}\" definida.");

                case AccountOperations.RemovePassword:
                    user.PasswordNotRequired = true;
                    user.Save();
                    user.SetPassword(string.Empty);
                    return DeviceCommandResult.Ok($"\"{user.SamAccountName}\" agora entra sem senha. Isso deixa o computador menos seguro.");

                case AccountOperations.Unlock:
                    if (!user.IsAccountLockedOut())
                    {
                        return DeviceCommandResult.Ok("A conta não estava bloqueada.");
                    }
                    user.UnlockAccount();
                    return DeviceCommandResult.Ok($"\"{user.SamAccountName}\" desbloqueada.");

                case AccountOperations.Delete:
                    var name = user.SamAccountName;
                    user.Delete();
                    return DeviceCommandResult.Ok($"Conta \"{name}\" excluída. A pasta do perfil (se houver) continua no disco.");

                default:
                    return DeviceCommandResult.Fail("Operação desconhecida.");
            }
        }
        catch (PasswordException)
        {
            return DeviceCommandResult.Fail("A senha não atende à política de senhas do Windows (tamanho, complexidade ou histórico).");
        }
        catch (UnauthorizedAccessException)
        {
            return DeviceCommandResult.Fail("O Windows não permitiu a alteração.");
        }
        catch (Exception ex)
        {
            return DeviceCommandResult.Fail("Não foi possível alterar a conta: " + ex.Message);
        }
    }

    private static DeviceCommandResult Create(PrincipalContext context, GroupPrincipal? admins, DeviceAccountEdit edit)
    {
        if (!AccountRules.IsValidPassword(edit.Password, out var passwordError))
        {
            return DeviceCommandResult.Fail(passwordError);
        }

        using var user = new UserPrincipal(context, edit.UserName.Trim(), edit.Password, edit.Enabled ?? true)
        {
            DisplayName = Empty(edit.FullName),
            Description = Empty(edit.Description),
            PasswordNeverExpires = edit.PasswordNeverExpires ?? false,
            UserCannotChangePassword = edit.CannotChangePassword ?? false
        };
        user.Save();
        if (edit.MustChangePassword == true)
        {
            user.ExpirePasswordNow();
        }
        if (edit.IsAdmin == true && admins is not null)
        {
            admins.Members.Add(user);
            admins.Save();
        }
        return DeviceCommandResult.Ok(edit.IsAdmin == true
            ? $"Conta \"{user.SamAccountName}\" criada como administradora."
            : $"Conta \"{user.SamAccountName}\" criada.");
    }

    private static DeviceCommandResult Update(UserPrincipal user, GroupPrincipal? admins, DeviceAccountEdit edit)
    {
        if (edit.FullName is not null)
        {
            user.DisplayName = Empty(edit.FullName);
        }
        if (edit.Description is not null)
        {
            user.Description = Empty(edit.Description);
        }
        if (edit.Enabled is { } enabled)
        {
            user.Enabled = enabled;
        }
        if (edit.PasswordNeverExpires is { } neverExpires)
        {
            user.PasswordNeverExpires = neverExpires;
        }
        if (edit.CannotChangePassword is { } cannotChange)
        {
            user.UserCannotChangePassword = cannotChange;
        }
        user.Save();

        if (edit.MustChangePassword == true)
        {
            user.ExpirePasswordNow();
        }
        else if (edit.MustChangePassword == false && user.LastPasswordSet is null)
        {
            user.RefreshExpiredPassword();
        }

        if (edit.IsAdmin is { } isAdmin && admins is not null)
        {
            var member = user.Sid is not null && AdminMemberSids(admins.Name).Contains(user.Sid.Value);
            if (isAdmin && !member)
            {
                admins.Members.Add(user);
                admins.Save();
            }
            else if (!isAdmin && member)
            {
                admins.Members.Remove(user);
                admins.Save();
            }
        }

        return DeviceCommandResult.Ok($"\"{user.SamAccountName}\" atualizada.");
    }

    private static DeviceLocalUser ToModel(UserPrincipal user, HashSet<string> adminSids)
    {
        var sid = user.Sid?.Value;
        var model = new DeviceLocalUser
        {
            Name = user.SamAccountName ?? user.Name ?? string.Empty,
            FullName = user.DisplayName,
            Description = user.Description,
            Sid = sid,
            Enabled = user.Enabled ?? false,
            PasswordNeverExpires = user.PasswordNeverExpires,
            CannotChangePassword = user.UserCannotChangePassword,
            PasswordNotRequired = user.PasswordNotRequired,
            IsAdmin = sid is not null && adminSids.Contains(sid),
            IsBuiltIn = sid is not null && _builtInRids.Any(rid => sid.EndsWith(rid, StringComparison.Ordinal)),
            LastLogon = ToOffset(user.LastLogon),
            PasswordLastSet = ToOffset(user.LastPasswordSet)
        };
        model.MustChangePassword = user.LastPasswordSet is null && !user.PasswordNeverExpires && model.Enabled;

        try
        {
            model.LockedOut = user.IsAccountLockedOut();
        }
        catch
        {
            // Algumas contas do sistema não respondem.
        }
        try
        {
            model.Groups = user.GetGroups().Select(x => x.Name).Where(x => !string.IsNullOrEmpty(x)).OrderBy(x => x).ToList();
        }
        catch
        {
            // Grupos com membros órfãos às vezes falham: deixa vazio.
        }
        return model;
    }

    private static DateTimeOffset? ToOffset(DateTime? value) =>
        value is { } date ? new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc)) : null;

    private static string? Empty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>
    /// SIDs dos membros do grupo Administradores. Usa a API de rede (NetLocalGroupGetMembers), que não
    /// falha com membros órfãos como o GetMembers() do .NET.
    /// </summary>
    private static HashSet<string> AdminMemberSids(string? groupName)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(groupName))
        {
            return result;
        }
        var resume = nint.Zero;
        var status = NetLocalGroupGetMembers(null, groupName, 0, out var buffer, -1, out var read, out _, ref resume);
        try
        {
            if (status != 0 || buffer == nint.Zero)
            {
                return result;
            }
            var size = Marshal.SizeOf<LOCALGROUP_MEMBERS_INFO_0>();
            for (var i = 0; i < read; i++)
            {
                var item = Marshal.PtrToStructure<LOCALGROUP_MEMBERS_INFO_0>(buffer + i * size);
                if (item.lgrmi0_sid != nint.Zero)
                {
                    result.Add(new SecurityIdentifier(item.lgrmi0_sid).Value);
                }
            }
        }
        finally
        {
            if (buffer != nint.Zero)
            {
                NetApiBufferFree(buffer);
            }
        }
        return result;
    }

    public static List<DeviceUserSession> GetSessions()
    {
        var sessions = new List<DeviceUserSession>();
        var consoleId = WTSGetActiveConsoleSessionId();
        if (!WTSEnumerateSessions(nint.Zero, 0, 1, out var buffer, out var count))
        {
            return sessions;
        }
        try
        {
            var size = Marshal.SizeOf<WTS_SESSION_INFO>();
            for (var i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<WTS_SESSION_INFO>(buffer + i * size);
                if (info.SessionId == 0)
                {
                    continue;
                }
                var user = QueryString(info.SessionId, WTS_INFO_CLASS.WTSUserName);
                if (string.IsNullOrEmpty(user))
                {
                    continue;
                }
                sessions.Add(new DeviceUserSession
                {
                    Id = info.SessionId,
                    UserName = user,
                    Domain = QueryString(info.SessionId, WTS_INFO_CLASS.WTSDomainName),
                    Station = Marshal.PtrToStringUni(info.pWinStationName),
                    IsConsole = info.SessionId == consoleId,
                    State = info.State switch
                    {
                        0 => "Ativa",
                        4 => "Desconectada",
                        1 => "Conectada",
                        _ => "Outra"
                    }
                });
            }
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
        return sessions;
    }

    /// <summary>Bloqueia (desconecta) as sessões ativas: o Windows volta para a tela de entrada.</summary>
    public static int LockActiveSessions()
    {
        var locked = 0;
        foreach (var session in GetSessions().Where(x => x.State == "Ativa"))
        {
            if (WTSDisconnectSession(nint.Zero, session.Id, false))
            {
                locked++;
            }
        }
        return locked;
    }

    private static List<DeviceUserProfile> GetProfiles()
    {
        var profiles = new List<DeviceUserProfile>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT SID, LocalPath, LastUseTime, Loaded, Special FROM Win32_UserProfile");
            foreach (ManagementObject item in searcher.Get())
            {
                if (item["Special"] is true)
                {
                    continue;
                }
                var sid = item["SID"]?.ToString() ?? string.Empty;
                DateTimeOffset? lastUsed = null;
                if (item["LastUseTime"] is string cim && cim.Length > 0)
                {
                    try
                    {
                        lastUsed = new DateTimeOffset(ManagementDateTimeConverter.ToDateTime(cim));
                    }
                    catch
                    {
                        // Data em formato estranho: deixa vazia.
                    }
                }
                string? account = null;
                try
                {
                    account = new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value;
                }
                catch
                {
                    // Conta do domínio fora de alcance ou apagada.
                }
                profiles.Add(new DeviceUserProfile
                {
                    Sid = sid,
                    Account = account,
                    Path = item["LocalPath"]?.ToString(),
                    LastUsed = lastUsed,
                    Loaded = item["Loaded"] is true
                });
            }
        }
        catch
        {
            // Sem WMI: sem perfis.
        }
        return profiles.OrderByDescending(x => x.LastUsed ?? DateTimeOffset.MinValue).ToList();
    }

    private static string? QueryString(int sessionId, WTS_INFO_CLASS infoClass)
    {
        if (!WTSQuerySessionInformation(nint.Zero, sessionId, infoClass, out var buffer, out _))
        {
            return null;
        }
        try
        {
            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    private enum WTS_INFO_CLASS
    {
        WTSUserName = 5,
        WTSDomainName = 7
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WTS_SESSION_INFO
    {
        public int SessionId;
        public nint pWinStationName;
        public int State;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LOCALGROUP_MEMBERS_INFO_0
    {
        public nint lgrmi0_sid;
    }

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "WTSEnumerateSessionsW")]
    private static extern bool WTSEnumerateSessions(nint hServer, int reserved, int version, out nint ppSessionInfo, out int count);

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "WTSQuerySessionInformationW")]
    private static extern bool WTSQuerySessionInformation(nint hServer, int sessionId, WTS_INFO_CLASS infoClass, out nint buffer, out int bytesReturned);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(nint memory);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSLogoffSession(nint hServer, int sessionId, bool wait);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSDisconnectSession(nint hServer, int sessionId, bool wait);

    [DllImport("kernel32.dll")]
    private static extern int WTSGetActiveConsoleSessionId();

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetLocalGroupGetMembers(string? serverName, string localGroupName, int level, out nint bufptr, int prefmaxlen, out int entriesRead, out int totalEntries, ref nint resumeHandle);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(nint buffer);
}
