using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Monitaris.Server.Data;
using Monitaris.Server.Hubs;
using Monitaris.Server.Services;
using Monitaris.Server.Services.Compliance;
using Monitaris.Server.Services.Dashboard;
using Monitaris.Server.Tests.Mocks;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Models;
using Monitaris.Shared.Protocol;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Monitaris.Server.Tests;

[TestClass]
public class ComplianceTests
{
    private const string Password = "111111-222222-333333-444444-555555-666666-777777-888888";

#nullable disable
    private TestData _testData;
    private IAppDbFactory _dbFactory;
    private HubContextFixture<AgentHub, IAgentHubClient> _agentHub;
    private Mock<IAgentHubSessionCache> _sessions;
    private ComplianceService _service;
#nullable enable

    [TestInitialize]
    public async Task Init()
    {
        _testData = new TestData();
        await _testData.Init();
        _dbFactory = IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>();
        using (var db = _dbFactory.GetContext())
        {
            db.DeviceCompliance.RemoveRange(db.DeviceCompliance);
            db.BitLockerKeys.RemoveRange(db.BitLockerKeys);
            await db.SaveChangesAsync();
        }

        _agentHub = new HubContextFixture<AgentHub, IAgentHubClient>();
        _sessions = new Mock<IAgentHubSessionCache>();
        var device = _testData.Org1Device1;
        Device? found = device;
        string? connectionId = "agent-1";
        _sessions.Setup(x => x.TryGetByDeviceId(device.ID, out found)).Returns(true);
        _sessions.Setup(x => x.TryGetConnectionId(device.ID, out connectionId)).Returns(true);
        _sessions.Setup(x => x.HasCapability(device.ID, AgentCapabilities.Compliance)).Returns(true);

        _service = new ComplianceService(
            _dbFactory,
            _sessions.Object,
            _agentHub.HubContextMock.Object,
            IoCActivator.ServiceProvider.GetRequiredService<IServiceScopeFactory>(),
            new EphemeralDataProtectionProvider(),
            Mock.Of<ILogger<ComplianceService>>());
    }

    private static DeviceComplianceReport Report(string firewall = ComplianceStatuses.Ok) => new()
    {
        CollectedAt = DateTimeOffset.Now,
        Checks =
        [
            new() { Key = ComplianceKeys.BitLocker, Label = "BitLocker", Status = ComplianceStatuses.Ok },
            new() { Key = ComplianceKeys.Firewall, Label = "Firewall", Status = firewall }
        ],
        Volumes =
        [
            new()
            {
                Drive = "C:",
                ProtectionOn = true,
                IsSystem = true,
                RecoveryKeys = [new() { KeyId = "{ABCDEF12-0000-0000-0000-000000000001}", Password = Password }]
            }
        ]
    };

    private void AgentReturns(DeviceComplianceReport report) =>
        _agentHub.SingleClientProxyMock
            .Setup(x => x.GetCompliance(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(report);

    [TestMethod]
    public async Task Collect_SavesReportWithoutPasswords_AndEscrowsKey()
    {
        AgentReturns(Report(ComplianceStatuses.Fail));

        var result = await _service.Collect(_testData.Org1Id, _testData.Org1Device1.ID);

        Assert.IsTrue(result.IsSuccess, result.Reason);
        _agentHub.SingleClientProxyMock.Verify(x => x.GetCompliance(true, It.IsAny<CancellationToken>()), Times.Once);

        var saved = await _service.GetReport(_testData.Org1Id, _testData.Org1Device1.ID);
        Assert.IsNotNull(saved);
        Assert.AreEqual(ComplianceStatuses.Fail, saved.Overall);
        Assert.AreEqual(50, saved.Score);
        Assert.IsNull(saved.Volumes.Single().RecoveryKeys.Single().Password);

        var records = await _service.GetRecords(_testData.Org1Id);
        Assert.AreEqual(50, records[_testData.Org1Device1.ID].Score);

        using (var db = _dbFactory.GetContext())
        {
            var raw = db.DeviceCompliance.Single();
            Assert.IsFalse(raw.Report.Contains(Password), "O relatório guardado não pode ter a senha.");
            var key = db.BitLockerKeys.Single();
            Assert.AreNotEqual(Password, key.ProtectedPassword);
            Assert.IsFalse(key.ProtectedPassword.Contains(Password));
        }

        var keys = await _service.GetKeys(_testData.Org1Id, _testData.Org1Device1.ID);
        var revealed = await _service.RevealKey(_testData.Org1Id, keys.Single().ID, "admin");
        Assert.IsTrue(revealed.IsSuccess);
        Assert.AreEqual(Password, revealed.Value);

        // Outra organização não abre a chave.
        var other = await _service.RevealKey(_testData.Org2Id, keys.Single().ID, "intruso");
        Assert.IsFalse(other.IsSuccess);
    }

    [TestMethod]
    public async Task Collect_Twice_UpdatesKeyInsteadOfDuplicating()
    {
        AgentReturns(Report());
        await _service.Collect(_testData.Org1Id, _testData.Org1Device1.ID);
        AgentReturns(Report());
        await _service.Collect(_testData.Org1Id, _testData.Org1Device1.ID);

        using var db = _dbFactory.GetContext();
        Assert.AreEqual(1, db.BitLockerKeys.Count());
        Assert.AreEqual(1, db.DeviceCompliance.Count());
        Assert.AreEqual(ComplianceStatuses.Ok, db.DeviceCompliance.Single().Overall);
    }

    [TestMethod]
    public async Task Collect_EscrowOff_DoesNotStoreKeys()
    {
        var dataService = IoCActivator.ServiceProvider.GetRequiredService<IDataService>();
        var settings = await dataService.GetSettings();
        settings.EscrowBitLockerKeys = false;
        await dataService.SaveSettings(settings);
        try
        {
            AgentReturns(Report());
            var result = await _service.Collect(_testData.Org1Id, _testData.Org1Device1.ID);

            Assert.IsTrue(result.IsSuccess);
            _agentHub.SingleClientProxyMock.Verify(x => x.GetCompliance(false, It.IsAny<CancellationToken>()), Times.Once);
            using var db = _dbFactory.GetContext();
            Assert.AreEqual(0, db.BitLockerKeys.Count());
        }
        finally
        {
            settings.EscrowBitLockerKeys = true;
            await dataService.SaveSettings(settings);
        }
    }

    [TestMethod]
    public async Task Collect_OfflineOrOldAgent_Fails()
    {
        var offline = await _service.Collect(_testData.Org1Id, _testData.Org1Device2.ID);
        Assert.IsFalse(offline.IsSuccess);

        _sessions.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Compliance)).Returns(false);
        var old = await _service.Collect(_testData.Org1Id, _testData.Org1Device1.ID);
        Assert.IsFalse(old.IsSuccess);
        StringAssert.Contains(old.Reason, "versão antiga");

        // Outra organização não pede o relatório do computador.
        _sessions.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Compliance)).Returns(true);
        var foreign = await _service.Collect(_testData.Org2Id, _testData.Org1Device1.ID);
        Assert.IsFalse(foreign.IsSuccess);
    }

    [TestMethod]
    public void Dashboard_ComplianceSlices()
    {
        var devices = new List<Device>
        {
            new() { ID = "a", DeviceName = "A", IsOnline = true, LastOnline = DateTimeOffset.Now },
            new() { ID = "b", DeviceName = "B", IsOnline = true, LastOnline = DateTimeOffset.Now },
            new() { ID = "c", DeviceName = "C", IsOnline = true, LastOnline = DateTimeOffset.Now },
        };
        var compliance = new Dictionary<string, (string Overall, int Score)>
        {
            ["a"] = (ComplianceStatuses.Ok, 100),
            ["b"] = (ComplianceStatuses.Fail, 40)
        };

        var data = DashboardService.Compose(devices, [], [], DateTimeOffset.Now, _ => false, compliance);

        Assert.AreEqual(1, data.Compliance.Single(x => x.Css == "ok").Value);
        Assert.AreEqual(1, data.Compliance.Single(x => x.Css == "fail").Value);
        Assert.AreEqual(0, data.Compliance.Single(x => x.Css == "wait").Value);
        Assert.AreEqual(1, data.Compliance.Single(x => x.Css == "c0").Value);
        Assert.AreEqual(70, data.ComplianceAverage);
        Assert.IsTrue(data.Issues.Any(x => x.DeviceId == "b" && x.Text.Contains("nota 40")));
    }
}
