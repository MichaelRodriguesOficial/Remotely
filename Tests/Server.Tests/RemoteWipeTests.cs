using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Monitaris.Server.Data;
using Monitaris.Server.Hubs;
using Monitaris.Server.Services;
using Monitaris.Server.Services.Wipe;
using Monitaris.Server.Tests.Mocks;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Models;
using Monitaris.Shared.Protocol;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Monitaris.Server.Tests;

[TestClass]
public class RemoteWipeTests
{
#nullable disable
    private TestData _testData;
    private IAppDbFactory _dbFactory;
    private HubContextFixture<AgentHub, IAgentHubClient> _agentHub;
    private Mock<IAgentHubSessionCache> _sessions;
    private RemoteWipeService _service;
#nullable enable

    [TestInitialize]
    public async Task Init()
    {
        _testData = new TestData();
        await _testData.Init();
        _dbFactory = IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>();
        using (var db = _dbFactory.GetContext())
        {
            db.RemoteWipeJobs.RemoveRange(db.RemoteWipeJobs);
            await db.SaveChangesAsync();
        }
        _agentHub = new HubContextFixture<AgentHub, IAgentHubClient>();
        _agentHub.SingleClientProxyMock
            .Setup(x => x.WipeDevice(It.IsAny<RemoteWipeRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RemoteWipeResult { Success = true, Message = "12 arquivo(s) apagados." });
        _sessions = new Mock<IAgentHubSessionCache>();
        _service = new RemoteWipeService(_dbFactory, _sessions.Object, _agentHub.HubContextMock.Object, Mock.Of<ILogger<RemoteWipeService>>());
        _testData.Org1Device1.Platform = "Windows";
    }

    private void Online(Device device)
    {
        Device? found = device;
        string? connectionId = "agent-1";
        _sessions.Setup(x => x.TryGetByDeviceId(device.ID, out found)).Returns(true);
        _sessions.Setup(x => x.TryGetConnectionId(device.ID, out connectionId)).Returns(true);
        _sessions.Setup(x => x.HasCapability(device.ID, AgentCapabilities.Wipe)).Returns(true);
    }

    private static RemoteWipeRequest Folders() => new() { Mode = WipeModes.Folders, UserFiles = true };

    [TestMethod]
    public async Task Request_OnlyAdministratorsOfTheSameOrganization()
    {
        var notAdmin = await _service.Request(_testData.Org1User1, _testData.Org1Device1, Folders());
        Assert.IsFalse(notAdmin.IsSuccess);

        var otherOrg = await _service.Request(_testData.Org2Admin1, _testData.Org1Device1, Folders());
        Assert.IsFalse(otherOrg.IsSuccess);

        var invalid = await _service.Request(_testData.Org1Admin1, _testData.Org1Device1, new RemoteWipeRequest { Mode = WipeModes.Folders, Paths = [@"C:\Windows"] });
        Assert.IsFalse(invalid.IsSuccess);
    }

    [TestMethod]
    public async Task Offline_WaitsThenRunsWhenOnline()
    {
        var job = await _service.Request(_testData.Org1Admin1, _testData.Org1Device1, Folders());
        Assert.IsTrue(job.IsSuccess, job.Reason);

        Assert.AreEqual(0, await _service.Dispatch(), "Offline: espera.");
        Assert.AreEqual(WipeStatuses.Pending, (await _service.GetJobs(_testData.Org1Id, _testData.Org1Device1.ID)).Single().Status);

        var second = await _service.Request(_testData.Org1Admin1, _testData.Org1Device1, Folders());
        Assert.IsFalse(second.IsSuccess, "Um pedido em aberto por computador.");

        Online(_testData.Org1Device1);
        Assert.AreEqual(1, await _service.Dispatch());
        _agentHub.SingleClientProxyMock.Verify(x => x.WipeDevice(It.Is<RemoteWipeRequest>(r => r.RequestId == job.Value!.ID && r.UserFiles), It.IsAny<CancellationToken>()), Times.Once);

        var done = (await _service.GetJobs(_testData.Org1Id, _testData.Org1Device1.ID)).Single();
        Assert.AreEqual(WipeStatuses.Done, done.Status);
        StringAssert.Contains(done.Result, "12 arquivo");

        Assert.AreEqual(0, await _service.Dispatch(), "Não reenvia.");
    }

    [TestMethod]
    public async Task Cancel_OnlyWhilePending()
    {
        var job = await _service.Request(_testData.Org1Admin1, _testData.Org1Device1, Folders());
        Assert.IsTrue((await _service.Cancel(_testData.Org1Admin1, job.Value!.ID)).IsSuccess);

        Online(_testData.Org1Device1);
        Assert.AreEqual(0, await _service.Dispatch(), "Cancelado não vai.");
        var saved = (await _service.GetJobs(_testData.Org1Id, _testData.Org1Device1.ID)).Single();
        Assert.AreEqual(WipeStatuses.Canceled, saved.Status);
        Assert.IsFalse((await _service.Cancel(_testData.Org1Admin1, job.Value.ID)).IsSuccess);
    }
}
