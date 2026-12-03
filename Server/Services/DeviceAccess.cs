using System.Linq.Expressions;
using Remotely.Shared.Entities;

namespace Remotely.Server.Services;

/// <summary>
/// Quem vê cada computador: alguém da mesma organização que é administrador ou está no grupo do computador.
/// Computador sem grupo: só administradores. Uma regra só para consultas, permissões e avisos ao vivo.
/// </summary>
public static class DeviceAccess
{
    public static Expression<Func<Device, bool>> VisibleTo(RemotelyUser user)
    {
        var userId = user.Id;
        var orgId = user.OrganizationID;
        var isAdmin = user.IsAdministrator;
        return device =>
            device.OrganizationID == orgId &&
            (isAdmin || (device.DeviceGroup != null && device.DeviceGroup.Users.Any(member => member.Id == userId)));
    }

    /// <summary>Usuários que veem o computador (mesma regra de <see cref="VisibleTo"/>, ao contrário).</summary>
    public static Expression<Func<RemotelyUser, bool>> CanSee(Device device, IReadOnlyCollection<string> groupMemberIds)
    {
        var orgId = device.OrganizationID;
        return user => user.OrganizationID == orgId && (user.IsAdministrator || groupMemberIds.Contains(user.Id));
    }
}
