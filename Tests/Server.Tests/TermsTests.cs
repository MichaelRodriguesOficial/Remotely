using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Server.Data;
using Remotely.Server.Hubs;
using Remotely.Server.Services;
using Remotely.Server.Services.Terms;
using Remotely.Server.Tests.Mocks;
using Remotely.Shared.Entities;
using Remotely.Shared.Interfaces;
using Remotely.Shared.Models;
using Remotely.Shared.Protocol;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Remotely.Server.Tests;

[TestClass]
public class TermsTests
{
#nullable disable
    private TestData _testData;
    private IAppDbFactory _dbFactory;
    private HubContextFixture<AgentHub, IAgentHubClient> _agentHub;
    private Mock<IAgentHubSessionCache> _sessions;
    private TermsService _service;
#nullable enable

    [TestInitialize]
    public async Task Init()
    {
        _testData = new TestData();
        await _testData.Init();
        _dbFactory = IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>();
        using (var db = _dbFactory.GetContext())
        {
            db.TermsOfUse.RemoveRange(db.TermsOfUse);
            db.DeviceTermsStates.RemoveRange(db.DeviceTermsStates);
            db.TermsAcceptances.RemoveRange(db.TermsAcceptances);
            await db.SaveChangesAsync();
        }

        _agentHub = new HubContextFixture<AgentHub, IAgentHubClient>();
        _agentHub.SingleClientProxyMock
            .Setup(x => x.ApplyTerms(It.IsAny<TermsNotice>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DeviceCommandResult.Ok("aplicado"));
        _sessions = new Mock<IAgentHubSessionCache>();
        _service = new TermsService(_dbFactory, _sessions.Object, _agentHub.HubContextMock.Object, Mock.Of<ILogger<TermsService>>());
    }

    private void Online(Device device, string platform = "Windows", bool capable = true)
    {
        device.Platform = platform;
        string? connectionId = "agent-" + device.ID;
        _sessions.Setup(x => x.GetAllDevices()).Returns(new List<Device> { device });
        _sessions.Setup(x => x.TryGetConnectionId(device.ID, out connectionId)).Returns(true);
        _sessions.Setup(x => x.HasCapability(device.ID, AgentCapabilities.Terms)).Returns(capable);
    }

    [TestMethod]
    public async Task Save_BumpsVersionOnlyWhenChanged()
    {
        var first = await _service.Save(_testData.Org1Id, true, "Termo", "Uso profissional.", "admin");
        Assert.IsTrue(first.IsSuccess, first.Reason);
        Assert.AreEqual(1, first.Value!.Version);

        var same = await _service.Save(_testData.Org1Id, true, " Termo ", "Uso profissional.\n", "admin");
        Assert.AreEqual(1, same.Value!.Version, "Só espaços e quebras: não é versão nova.");

        var changed = await _service.Save(_testData.Org1Id, true, "Termo", "Uso só profissional.", "admin");
        Assert.AreEqual(2, changed.Value!.Version);

        var invalid = await _service.Save(_testData.Org1Id, true, "", "x", "admin");
        Assert.IsFalse(invalid.IsSuccess);
        Assert.AreEqual(2, (await _service.Get(_testData.Org1Id)).Version);
    }

    [TestMethod]
    public async Task PushPending_SendsOnceToCapableWindowsAgents()
    {
        using (var db = _dbFactory.GetContext())
        {
            db.TermsOfUse.Add(new TermsOfUse { OrganizationID = _testData.Org1Id, Enabled = true, Title = "T", Text = "Texto", Version = 3, UpdatedAt = DateTimeOffset.Now });
            await db.SaveChangesAsync();
        }
        Online(_testData.Org1Device1);

        Assert.AreEqual(1, await _service.PushPending());
        _agentHub.SingleClientProxyMock.Verify(x => x.ApplyTerms(It.Is<TermsNotice>(n => n.Version == 3 && n.Enabled && n.Text == "Texto"), It.IsAny<CancellationToken>()), Times.Once);
        var state = (await _service.GetStates(_testData.Org1Id))[_testData.Org1Device1.ID];
        Assert.IsTrue(state.Success);
        Assert.AreEqual(3, state.Version);

        Assert.AreEqual(0, await _service.PushPending(), "Já está com a versão atual.");

        Online(_testData.Org1Device1, platform: "Linux");
        using (var db = _dbFactory.GetContext())
        {
            db.DeviceTermsStates.RemoveRange(db.DeviceTermsStates);
            await db.SaveChangesAsync();
        }
        Assert.AreEqual(0, await _service.PushPending(), "Linux não tem tela de termo.");

        Online(_testData.Org1Device1, capable: false);
        Assert.AreEqual(0, await _service.PushPending(), "Agente antigo.");
    }

    [TestMethod]
    public async Task RecordLogons_OncePerUserAndVersion()
    {
        await _service.Save(_testData.Org1Id, true, "Termo", "Texto", "admin");
        var device = _testData.Org1Device1;
        var now = DateTimeOffset.Now;

        Assert.IsTrue(await _service.RecordLogons(device,
        [
            new() { UserName = "EMPRESA\\ana", Version = 1, SeenAt = now },
            new() { UserName = "empresa\\ANA", Version = 1, SeenAt = now.AddMinutes(1) },
            new() { UserName = "EMPRESA\\bruno", Version = 1, SeenAt = now },
            new() { UserName = "EMPRESA\\carla", Version = 9, SeenAt = now },
            new() { UserName = "", Version = 1, SeenAt = now }
        ]));
        Assert.IsTrue(await _service.RecordLogons(device, [new() { UserName = "EMPRESA\\ana", Version = 1, SeenAt = now.AddHours(1) }]));

        var acceptances = await _service.GetAcceptances(_testData.Org1Id);
        CollectionAssert.AreEquivalent(new[] { "EMPRESA\\ana", "EMPRESA\\bruno" }, acceptances.Select(x => x.UserName).ToArray());
        Assert.IsTrue(acceptances.All(x => x.DeviceName == device.DeviceName && x.OrganizationID == _testData.Org1Id));
    }
}
