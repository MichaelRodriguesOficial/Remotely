using Monitaris.Shared.Models.Inventory;
using System.Threading;
using System.Threading.Tasks;

namespace Monitaris.Agent.Interfaces;

/// <summary>
/// Coleta o inventário de hardware e software do computador (no estilo do GLPI Inventory).
/// </summary>
public interface IInventoryCollector
{
    Task<DeviceInventory> Collect(CancellationToken cancellationToken);

    /// <summary>Só os programas instalados (verificações dos pacotes).</summary>
    System.Collections.Generic.List<InventorySoftware> ListSoftware();
}
