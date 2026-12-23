using Microsoft.Extensions.Logging;
using Monitaris.Shared.Dtos;
using Monitaris.Shared.Models;
using Monitaris.Shared.Utilities;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Monitaris.Agent.Services;

public abstract class DeviceInfoGeneratorBase
{
    protected readonly ILogger<DeviceInfoGeneratorBase> _logger;

    public DeviceInfoGeneratorBase(ILogger<DeviceInfoGeneratorBase> logger) 
    {
        _logger = logger;
    }

    /// <summary>
    /// "usuario (Nome Sobrenome)". O painel separa as duas partes; sem nome de exibição
    /// fica só o usuário, como antes.
    /// </summary>
    protected static string FormatUserWithDisplayName(string userName, string? displayName)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            return string.Empty;
        }

        if (string.IsNullOrWhiteSpace(displayName) ||
            displayName.Trim().Equals(userName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return userName.Trim();
        }

        return $"{userName.Trim()} ({displayName.Trim().Replace("(", "").Replace(")", "")})";
    }

    protected DeviceClientDto GetDeviceBase(string deviceID, string orgID)
    {

        return new DeviceClientDto()
        {
            ID = deviceID,
            DeviceName = Environment.MachineName,
            Platform = EnvironmentHelper.Platform.ToString(),
            ProcessorCount = Environment.ProcessorCount,
            OSArchitecture = RuntimeInformation.OSArchitecture,
            OSDescription = RuntimeInformation.OSDescription,
            Is64Bit = Environment.Is64BitOperatingSystem,
            IsOnline = true,
            MacAddresses = GetMacAddresses().ToArray(),
            OrganizationID = orgID,
            AgentVersion = AppVersionHelper.GetAppVersion()
    };
    }

    protected (double usedStorage, double totalStorage) GetSystemDriveInfo()
    {
        try
        {
            DriveInfo? systemDrive;
            var allDrives = DriveInfo.GetDrives();

            if (EnvironmentHelper.IsWindows)
            {
                var rootPath = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
                systemDrive = allDrives.FirstOrDefault(x =>
                     x.IsReady &&
                     x.RootDirectory.FullName.Contains(rootPath));
            }
            else
            {
                systemDrive = allDrives.FirstOrDefault(x =>
                    x.IsReady &&
                    x.RootDirectory.FullName == Path.GetPathRoot(Environment.CurrentDirectory));
            }


            if (systemDrive != null && systemDrive.TotalSize > 0 && systemDrive.TotalFreeSpace > 0)
            {
                var totalStorage = ToGb(systemDrive.TotalSize);
                var usedStorage = ToGb(systemDrive.TotalSize - systemDrive.TotalFreeSpace);

                return (usedStorage, totalStorage);
            }

        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting system drive info.");
        }

        return (0, 0);
    }

    protected List<Drive> GetAllDrives()
    {
        try
        {
            return DriveInfo.GetDrives().Where(x => x.IsReady).Select(x => new Drive()
            {
                DriveFormat = x.DriveFormat,
                DriveType = x.DriveType,
                Name = x.Name,
                RootDirectory = x.RootDirectory.FullName,
                FreeSpace = ToGb(x.TotalFreeSpace),
                TotalSize = ToGb(x.TotalSize),
                VolumeLabel = x.VolumeLabel
            }).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting drive info.");
            return new();
        }
    }

    /// <summary>Bytes em GB com duas casas (a divisão é feita em double, sem truncar).</summary>
    private static double ToGb(long bytes) => bytes > 0 ? Math.Round(bytes / 1024d / 1024 / 1024, 2) : 0;

    private IEnumerable<string> GetMacAddresses()
    {
        var macAddress = new List<string>();

        try
        {
            var nics = NetworkInterface.GetAllNetworkInterfaces();

            if (!nics.Any())
            {
                return macAddress;
            }

            var onlineNics = nics
                .Where(c =>
                    c.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    c.OperationalStatus == OperationalStatus.Up);

            foreach (var adapter in onlineNics)
            {
                var ipProperties = adapter.GetIPProperties();

                var unicastAddresses = ipProperties.UnicastAddresses;
                if (!unicastAddresses.Any(temp => temp.Address.AddressFamily == AddressFamily.InterNetwork))
                {
                    continue;
                }

                var address = adapter.GetPhysicalAddress();
                macAddress.Add(address.ToString());
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while getting MAC addresses.");
        }

        return macAddress;
    }
}
