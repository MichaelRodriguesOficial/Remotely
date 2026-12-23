using Monitaris.Shared.Dtos;
using System.Threading.Tasks;

namespace Monitaris.Agent.Interfaces;

public interface IDeviceInformationService
{
    Task<DeviceClientDto> CreateDevice(string deviceId, string orgId);
}
