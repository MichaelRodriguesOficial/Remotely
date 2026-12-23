using System.Linq.Expressions;
using Monitaris.Shared.Entities;

namespace Monitaris.Server.Services;

/// <summary>
/// Quem vê cada computador: alguém da mesma organização que é administrador, está no grupo do computador
/// ou, para computador sem grupo, tem a opção "Ver computadores sem grupo" (padrão; o perfil de acesso
/// pode desligar). Uma regra só para consultas, permissões e avisos ao vivo.
/// </summary>
public static class DeviceAccess
{
    public static Expression<Func<Device, bool>> VisibleTo(MonitarisUser user)
    {
        var userId = user.Id;
        var orgId = user.OrganizationID;
        var isAdmin = user.IsAdministrator;
        var seeUngrouped = user.SeeUngroupedDevices;
        return device =>
            device.OrganizationID == orgId &&
            (isAdmin ||
             (seeUngrouped && device.DeviceGroupID == null) ||
             (device.DeviceGroup != null && device.DeviceGroup.Users.Any(member => member.Id == userId)));
    }

    /// <summary>Usuários que veem o computador (mesma regra de <see cref="VisibleTo"/>, ao contrário).</summary>
    public static Expression<Func<MonitarisUser, bool>> CanSee(Device device, IReadOnlyCollection<string> groupMemberIds)
    {
        var orgId = device.OrganizationID;
        var ungrouped = string.IsNullOrWhiteSpace(device.DeviceGroupID);
        return user => user.OrganizationID == orgId &&
            (user.IsAdministrator || groupMemberIds.Contains(user.Id) || (ungrouped && user.SeeUngroupedDevices));
    }
}
