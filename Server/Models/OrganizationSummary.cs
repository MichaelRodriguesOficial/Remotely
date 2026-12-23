namespace Monitaris.Server.Models;

/// <summary>Números de uma organização do servidor (Configuração › Visão geral).</summary>
public sealed record OrganizationSummary(
    string Id,
    string Name,
    bool IsDefault,
    int Users,
    int Admins,
    int DeviceGroups,
    int Devices,
    int Tags,
    int PendingInvites);
