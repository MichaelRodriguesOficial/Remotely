using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Monitaris.Server.Hubs;
using Monitaris.Server.Models;
using Monitaris.Server.Services;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Interfaces;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Monitaris.Server.Tests;

[TestClass]
public class AgentUpdaterTests
{
    private AgentHubSessionCache _agents = null!;
    private Mock<IRemoteControlSessionCache> _remoteSessions = null!;
    private Mock<IAgentHubClient> _oldAgent = null!;
    private Mock<IAgentHubClient> _currentAgent = null!;
    private SettingsModel _settings = null!;
    private AgentUpdater _updater = null!;

    [TestInitialize]
    public void Init()
    {
        _agents = new AgentHubSessionCache();
        _agents.AddOrUpdateByConnectionId("conn-old", new Device { ID = "old", DeviceName = "PC-ANTIGO", AgentVersion = "1.17.0" });
        _agents.AddOrUpdateByConnectionId("conn-current", new Device { ID = "current", DeviceName = "PC-NOVO", AgentVersion = "1.18.2" });

        _oldAgent = new Mock<IAgentHubClient>();
        _currentAgent = new Mock<IAgentHubClient>();
        var clients = new Mock<IHubClients<IAgentHubClient>>();
        clients.Setup(x => x.Client("conn-old")).Returns(_oldAgent.Object);
        clients.Setup(x => x.Client("conn-current")).Returns(_currentAgent.Object);
        var hub = new Mock<IHubContext<AgentHub, IAgentHubClient>>();
        hub.Setup(x => x.Clients).Returns(clients.Object);

        _remoteSessions = new Mock<IRemoteControlSessionCache>();
        _remoteSessions.Setup(x => x.Sessions).Returns([]);

        var upgrade = new Mock<IUpgradeService>();
        upgrade.Setup(x => x.GetCurrentVersion()).Returns(new Version(1, 18, 2));

        _settings = new SettingsModel();
        var data = new Mock<IDataService>();
        data.Setup(x => x.GetSettings()).ReturnsAsync(() => _settings);

        _updater = new AgentUpdater(
            hub.Object, _agents, _remoteSessions.Object, upgrade.Object, data.Object,
            new Mock<ILogger<AgentUpdater>>().Object);
    }

    [TestMethod]
    public async Task OutdatedOnlineAgent_IsToldToUpdate_CurrentOneIsNot()
    {
        await _updater.UpdateOutdatedAgents();

        _oldAgent.Verify(x => x.ReinstallAgent(), Times.Once);
        _currentAgent.Verify(x => x.ReinstallAgent(), Times.Never);
    }

    [TestMethod]
    public async Task FailedUpdate_IsNotRetriedOnEverySweep()
    {
        await _updater.UpdateOutdatedAgents();
        await _updater.UpdateOutdatedAgents();

        _oldAgent.Verify(x => x.ReinstallAgent(), Times.Once);
    }

    [TestMethod]
    public async Task AgentInRemoteSession_WaitsForTheSessionToEnd()
    {
        var session = new RemoteControlSession { DeviceId = "old" };
        session.ViewerList.Add("viewer-1");
        _remoteSessions.Setup(x => x.Sessions).Returns([session]);

        await _updater.UpdateOutdatedAgents();

        _oldAgent.Verify(x => x.ReinstallAgent(), Times.Never);
    }

    [TestMethod]
    public async Task AutoUpdateOff_SendsNothing_ButTheButtonStillWorks()
    {
        _settings.AutoUpdateAgents = false;

        await _updater.UpdateOutdatedAgents();
        _oldAgent.Verify(x => x.ReinstallAgent(), Times.Never);

        var sent = await _updater.UpdateNow(["old", "current", "offline-device"]);
        Assert.AreEqual(2, sent);
        _oldAgent.Verify(x => x.ReinstallAgent(), Times.Once);
        _currentAgent.Verify(x => x.ReinstallAgent(), Times.Once);
    }

    [TestMethod]
    public void IsOutdated_ComparesVersions_AndIgnoresUnknown()
    {
        Assert.IsTrue(_updater.IsOutdated("1.18.1"));
        Assert.IsTrue(_updater.IsOutdated("1.9.0"));
        Assert.IsFalse(_updater.IsOutdated("1.18.2"));
        Assert.IsFalse(_updater.IsOutdated("1.18.2.0"));
        Assert.IsFalse(_updater.IsOutdated(""));
        Assert.IsFalse(_updater.IsOutdated(null));
        CollectionAssert.AreEqual(new List<string> { "old" }, new List<string>(_updater.GetOutdatedOnlineDeviceIds()));
    }
}
