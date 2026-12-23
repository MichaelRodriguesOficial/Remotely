using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Server.Services.Dashboard;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Models;
using Monitaris.Shared.Models.Deploy;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Monitaris.Server.Tests;

[TestClass]
public class DashboardTests
{
    [TestMethod]
    [DataRow("Microsoft Windows 11 Enterprise", "Windows", "Windows 11")]
    [DataRow("Microsoft Windows 10 Pro 22H2", "Windows", "Windows 10")]
    [DataRow("Microsoft Windows Server 2022 Standard", "Windows", "Windows Server 2022")]
    [DataRow("Microsoft Windows Server 2012 R2 Datacenter", "Windows", "Windows Server 2012 R2")]
    [DataRow("Ubuntu 24.04.1 LTS", "Linux", "Ubuntu 24.04")]
    [DataRow("Debian GNU/Linux 12 (bookworm)", "Linux", "Debian 12")]
    [DataRow("", "Linux", "Linux")]
    [DataRow(null, null, "Desconhecido")]
    public void OsFamily_GroupsByFamilyAndVersion(string? description, string? platform, string expected)
    {
        Assert.AreEqual(expected, DashboardService.OsFamily(description, platform));
    }

    [TestMethod]
    public void FreePercent_UsesFullestFixedDrive()
    {
        var device = new Device
        {
            Drives =
            [
                new Drive { DriveType = DriveType.Fixed, TotalSize = 100, FreeSpace = 50 },
                new Drive { DriveType = DriveType.Fixed, TotalSize = 200, FreeSpace = 10 },
                new Drive { DriveType = DriveType.Removable, TotalSize = 100, FreeSpace = 1 },
            ]
        };
        Assert.AreEqual(5, DashboardService.FreePercent(device));
    }

    [TestMethod]
    public void FreePercent_IgnoresReadOnlyAndTinyVolumes()
    {
        var device = new Device
        {
            Drives =
            [
                new Drive { DriveType = DriveType.Fixed, DriveFormat = "ext4", TotalSize = 250, FreeSpace = 200 },
                new Drive { DriveType = DriveType.Fixed, DriveFormat = "squashfs", TotalSize = 2, FreeSpace = 0 },
                new Drive { DriveType = DriveType.Fixed, DriveFormat = "ext4", TotalSize = 0.4, FreeSpace = 0.01 },
            ]
        };
        Assert.AreEqual(80, DashboardService.FreePercent(device));
    }

    [TestMethod]
    public void FreePercent_FallsBackToTotals()
    {
        Assert.AreEqual(25, DashboardService.FreePercent(new Device { TotalStorage = 400, UsedStorage = 300 }));
        Assert.IsNull(DashboardService.FreePercent(new Device()));
    }

    [TestMethod]
    public void TopSlices_GroupsTheRestAsOthers()
    {
        var values = new[] { "A", "A", "A", "B", "B", "C", "D", "E" };

        var slices = DashboardService.TopSlices(values, 3);

        CollectionAssert.AreEqual(new[] { "A", "B", "Outros" }, slices.Select(x => x.Label).ToArray());
        CollectionAssert.AreEqual(new[] { 3, 2, 3 }, slices.Select(x => x.Value).ToArray());
        Assert.AreEqual("c0", slices[2].Css);
    }

    [TestMethod]
    public void TopSlices_KeepsASingleLeftoverByName()
    {
        var slices = DashboardService.TopSlices(["A", "A", "B", "C"], 3);

        CollectionAssert.AreEqual(new[] { "A", "B", "C" }, slices.Select(x => x.Label).ToArray());
    }

    [TestMethod]
    public void Compose_CountsDevicesSessionsAndDeploys()
    {
        // Meio-dia: assim "5 minutos atrás" continua sendo hoje.
        var now = new DateTimeOffset(DateTime.Today.AddHours(12));
        var devices = new List<Device>
        {
            new() { ID = "1", DeviceName = "PC1", IsOnline = true, CpuUtilization = 0.9, TotalMemory = 8, UsedMemory = 6, AgentVersion = "1.0.0", OSDescription = "Microsoft Windows 11 Pro" },
            new() { ID = "2", DeviceName = "PC2", IsOnline = false, LastOnline = now.AddHours(-2), TotalStorage = 100, UsedStorage = 95, OSDescription = "Microsoft Windows 11 Pro" },
            new() { ID = "3", DeviceName = "PC3", IsOnline = false, LastOnline = now.AddDays(-3), AgentVersion = "2.0.0", OSDescription = "Ubuntu 24.04.1 LTS" },
            new() { ID = "4", DeviceName = "PC4", IsOnline = false, LastOnline = now.AddDays(-40), Alias = "Recepção" },
        };
        var sessions = new List<DateTimeOffset> { now, now.AddMinutes(-5), now.AddDays(-1), now.AddDays(-30) };
        var deploys = new List<(DateTimeOffset, string)>
        {
            (now, DeployTargetStatuses.Succeeded),
            (now, DeployTargetStatuses.Skipped),
            (now, DeployTargetStatuses.Failed),
            (now.AddDays(-2), DeployTargetStatuses.Failed),
        };

        var data = DashboardService.Compose(devices, sessions, deploys, now, version => version == "1.0.0");

        Assert.AreEqual(4, data.Total);
        Assert.AreEqual(1, data.Online);
        Assert.AreEqual(1, data.OfflineOver7Days);
        Assert.AreEqual(1, data.LowDisk);
        Assert.AreEqual(1, data.OutdatedAgents);
        Assert.AreEqual(2, data.SessionsToday);
        CollectionAssert.AreEqual(new[] { 1, 1, 1, 1 }, data.Connection.Select(x => x.Value).ToArray());

        Assert.AreEqual(DashboardService.Days, data.SessionsByDay.Count);
        Assert.AreEqual(3, data.SessionsByDay.Sum(x => x.Values[0]), "Sessões fora da janela de 14 dias ficam de fora.");
        CollectionAssert.AreEqual(new[] { 2, 1 }, data.DeploysByDay[^1].Values);
        CollectionAssert.AreEqual(new[] { 0, 1 }, data.DeploysByDay[^3].Values);

        Assert.AreEqual("PC1", data.TopCpu.Single().DeviceName);
        Assert.AreEqual(90, data.TopCpu[0].Percent, 0.001);
        Assert.AreEqual(75, data.TopMemory.Single().Percent, 0.001);
        Assert.AreEqual(95, data.FullestDisks.Single().Percent, 0.001);

        Assert.AreEqual(3, data.Issues.Count);
        Assert.IsTrue(data.Issues.Any(x => x.DeviceName == "Recepção (PC4)" && x.Text.Contains("40 dias")));
        Assert.AreEqual("Windows 11", data.OperatingSystems[0].Label);
    }
}
