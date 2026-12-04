using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Server.Data;
using Remotely.Server.Hubs;
using Remotely.Server.Services;
using Remotely.Server.Services.Monitoring;
using Remotely.Server.Tests.Mocks;
using Remotely.Shared.Entities;
using Remotely.Shared.Interfaces;
using Remotely.Shared.Models.Monitoring;
using Remotely.Shared.Protocol;
using System;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace Remotely.Server.Tests;

[TestClass]
public class MonitoringTests
{
#nullable disable
    private TestData _testData;
    private MonitoringService _service;
    private IAppDbFactory _dbFactory;
#nullable enable

    [TestInitialize]
    public async Task Init()
    {
        _testData = new TestData();
        await _testData.Init();
        _dbFactory = IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>();

        using (var db = _dbFactory.GetContext())
        {
            db.MonitorRules.RemoveRange(db.MonitorRules);
            db.MonitorIncidents.RemoveRange(db.MonitorIncidents);
            db.MaintenanceWindows.RemoveRange(db.MaintenanceWindows);
            db.Alerts.RemoveRange(db.Alerts);
            await db.SaveChangesAsync();
        }

        _service = new MonitoringService(
            _dbFactory,
            IoCActivator.ServiceProvider.GetRequiredService<IServiceScopeFactory>(),
            Mock.Of<IHttpClientFactory>(),
            Mock.Of<IAgentHubSessionCache>(),
            new HubContextFixture<AgentHub, IAgentHubClient>().HubContextMock.Object,
            Mock.Of<ILogger<MonitoringService>>());
    }

    private async Task SetDevice(string deviceId, Action<Device> change)
    {
        using var db = _dbFactory.GetContext();
        var device = await db.Devices.FindAsync(deviceId);
        Assert.IsNotNull(device);
        change(device);
        await db.SaveChangesAsync();
    }

    private async Task<MonitorRule> AddRule(string kind, double threshold, int minutes, string? groupId = null)
    {
        var result = await _service.SaveRule(_testData.Org1.ID, new MonitorRule
        {
            Name = MonitorKinds.Label(kind),
            Kind = kind,
            Threshold = threshold,
            Minutes = minutes,
            DeviceGroupID = groupId,
            Severity = MonitorSeverities.Critical,
            CreateAlert = true,
            NotifyResolved = false
        }, "admin");
        Assert.IsTrue(result.IsSuccess, result.Reason);
        return result.Value;
    }

    private MonitorIncident[] Incidents()
    {
        using var db = _dbFactory.GetContext();
        return db.MonitorIncidents.ToArray();
    }

    [TestMethod]
    public void Validate_RequiresSensibleValues()
    {
        var rule = new MonitorRule { Name = "Disco", Kind = MonitorKinds.Disk, Threshold = 10, Severity = MonitorSeverities.Warning, CreateAlert = true };
        Assert.IsNull(MonitorLogic.Validate(rule));

        rule.Threshold = 0;
        Assert.IsNotNull(MonitorLogic.Validate(rule));
        rule.Threshold = 10;

        rule.CreateAlert = false;
        StringAssert.Contains(MonitorLogic.Validate(rule), "Escolha ao menos um aviso");

        rule.EmailTo = "ti@empresa.com, errado";
        StringAssert.Contains(MonitorLogic.Validate(rule), "errado");

        rule.EmailTo = null;
        rule.WebhookUrl = "ftp://n8n";
        StringAssert.Contains(MonitorLogic.Validate(rule), "http");

        rule.WebhookUrl = "https://n8n.empresa.com/webhook/x";
        Assert.IsNull(MonitorLogic.Validate(rule));

        var offline = new MonitorRule { Name = "Off", Kind = MonitorKinds.Offline, Minutes = 1, Severity = MonitorSeverities.Warning, CreateAlert = true };
        Assert.IsNotNull(MonitorLogic.Validate(offline));

        var service = new MonitorRule { Name = "Svc", Kind = MonitorKinds.Service, Severity = MonitorSeverities.Warning, CreateAlert = true };
        Assert.IsNotNull(MonitorLogic.Validate(service));
    }

    [TestMethod]
    public void Evaluate_EachKind()
    {
        var now = DateTimeOffset.Now;
        var online = new MonitorSnapshot(true, now, 95, 50, 5, ServiceStates.Stopped);

        Assert.IsTrue(MonitorLogic.Evaluate(new MonitorRule { Kind = MonitorKinds.Cpu, Threshold = 90 }, online, now)!.Breached);
        Assert.IsFalse(MonitorLogic.Evaluate(new MonitorRule { Kind = MonitorKinds.Memory, Threshold = 90 }, online, now)!.Breached);
        Assert.IsTrue(MonitorLogic.Evaluate(new MonitorRule { Kind = MonitorKinds.Disk, Threshold = 10 }, online, now)!.Breached);
        var service = MonitorLogic.Evaluate(new MonitorRule { Kind = MonitorKinds.Service, Target = "Spooler" }, online, now)!;
        Assert.IsTrue(service.Breached);
        StringAssert.Contains(service.Message, "parado");

        var offline = new MonitorSnapshot(false, now.AddMinutes(-45), 0, null, null, null);
        Assert.IsNull(MonitorLogic.Evaluate(new MonitorRule { Kind = MonitorKinds.Cpu, Threshold = 90 }, offline, now), "Sem dados frescos: não avalia.");
        Assert.IsTrue(MonitorLogic.Evaluate(new MonitorRule { Kind = MonitorKinds.Offline, Minutes = 30 }, offline, now)!.Breached);
        Assert.IsFalse(MonitorLogic.Evaluate(new MonitorRule { Kind = MonitorKinds.Offline, Minutes = 60 }, offline, now)!.Breached);
    }

    [TestMethod]
    public void ActiveMaintenance_DeviceOrGroup()
    {
        var now = DateTimeOffset.Now;
        var windows = new[]
        {
            new MaintenanceWindow { DeviceID = "a", StartsAt = now.AddHours(-1), EndsAt = now.AddHours(1) },
            new MaintenanceWindow { DeviceGroupID = "g", StartsAt = now.AddHours(-1) },
            new MaintenanceWindow { DeviceID = "b", StartsAt = now.AddHours(-2), EndsAt = now.AddHours(-1) },
        };

        Assert.IsNotNull(MonitorLogic.ActiveMaintenance(windows, "a", null, now));
        Assert.IsNotNull(MonitorLogic.ActiveMaintenance(windows, "x", "g", now));
        Assert.IsNull(MonitorLogic.ActiveMaintenance(windows, "b", null, now), "Já terminou.");
        Assert.IsNull(MonitorLogic.ActiveMaintenance(windows, "x", null, now));
    }

    [TestMethod]
    public void Sign_IsHmacSha256()
    {
        Assert.AreEqual("sha256=7d2cf68cb0c5f75d25c77269533413c838c15de63392c53cab229c392f95f855",
            MonitorLogic.Sign("segredo", "{\"event\":\"test\"}"));
    }

    [TestMethod]
    public async Task Offline_OpensIncidentAndAlert_ThenResolves()
    {
        await AddRule(MonitorKinds.Offline, 0, 10);
        await SetDevice(_testData.Org1Device1.ID, x => { x.IsOnline = false; x.LastOnline = DateTimeOffset.Now.AddHours(-2); });
        await SetDevice(_testData.Org1Device2.ID, x => { x.IsOnline = true; x.LastOnline = DateTimeOffset.Now; });

        // O offline conta a partir de quando o serviço subiu: 30 minutos depois, passa dos 10.
        var later = DateTimeOffset.Now.AddMinutes(30);
        await _service.RunOnce(later);

        var incident = Incidents().Single();
        Assert.AreEqual(_testData.Org1Device1.ID, incident.DeviceID);
        Assert.IsNotNull(incident.OpenedAt);
        Assert.IsNull(incident.ResolvedAt);

        var alerts = IoCActivator.ServiceProvider.GetRequiredService<IDataService>().GetAlerts(_testData.Org1Admin1.Id);
        Assert.AreEqual(1, alerts.Count(x => x.DeviceID == _testData.Org1Device1.ID));

        // Rodar de novo não duplica.
        await _service.RunOnce(later.AddMinutes(1));
        Assert.AreEqual(1, Incidents().Length);

        await SetDevice(_testData.Org1Device1.ID, x => x.IsOnline = true);
        await _service.RunOnce(later.AddMinutes(2));
        Assert.IsNotNull(Incidents().Single().ResolvedAt);
    }

    [TestMethod]
    public async Task Offline_RightAfterServerStart_DoesNotAlert()
    {
        await AddRule(MonitorKinds.Offline, 0, 10);
        await SetDevice(_testData.Org1Device1.ID, x => { x.IsOnline = false; x.LastOnline = DateTimeOffset.Now.AddDays(-3); });

        await _service.RunOnce(DateTimeOffset.Now);

        Assert.IsFalse(Incidents().Any(x => x.OpenedAt is not null));
    }

    [TestMethod]
    public async Task Maintenance_SuppressesIncidents()
    {
        await AddRule(MonitorKinds.Offline, 0, 10);
        await SetDevice(_testData.Org1Device1.ID, x => { x.IsOnline = false; x.LastOnline = DateTimeOffset.Now.AddHours(-2); });
        var window = await _service.StartMaintenance(_testData.Org1.ID, _testData.Org1Device1.ID, null, null, "troca de HD", "admin");
        Assert.IsTrue(window.IsSuccess, window.Reason);

        await _service.RunOnce(DateTimeOffset.Now.AddMinutes(30));
        Assert.IsFalse(Incidents().Any(x => x.DeviceID == _testData.Org1Device1.ID));

        Assert.IsTrue((await _service.EndMaintenance(_testData.Org1.ID, window.Value.ID)).IsSuccess);
        await _service.RunOnce(DateTimeOffset.Now.AddMinutes(31));
        Assert.IsTrue(Incidents().Any(x => x.DeviceID == _testData.Org1Device1.ID && x.OpenedAt is not null));
    }

    [TestMethod]
    public async Task Cpu_WaitsForMinimumTime()
    {
        await AddRule(MonitorKinds.Cpu, 80, 10);
        await SetDevice(_testData.Org1Device1.ID, x => { x.IsOnline = true; x.CpuUtilization = 0.95; });
        await SetDevice(_testData.Org1Device2.ID, x => { x.IsOnline = true; x.CpuUtilization = 0.10; });
        var now = DateTimeOffset.Now;

        await _service.RunOnce(now);
        var pending = Incidents().Single();
        Assert.IsNull(pending.OpenedAt, "Ainda observando.");

        await _service.RunOnce(now.AddMinutes(11));
        Assert.IsNotNull(Incidents().Single().OpenedAt);

        await SetDevice(_testData.Org1Device1.ID, x => x.CpuUtilization = 0.2);
        await _service.RunOnce(now.AddMinutes(12));
        Assert.IsNotNull(Incidents().Single().ResolvedAt);
    }

    [TestMethod]
    public async Task Cpu_PendingThatGoesAway_LeavesNoTrace()
    {
        await AddRule(MonitorKinds.Cpu, 80, 10);
        await SetDevice(_testData.Org1Device1.ID, x => { x.IsOnline = true; x.CpuUtilization = 0.95; });
        var now = DateTimeOffset.Now;

        await _service.RunOnce(now);
        Assert.AreEqual(1, Incidents().Length);

        await SetDevice(_testData.Org1Device1.ID, x => x.CpuUtilization = 0.1);
        await _service.RunOnce(now.AddMinutes(2));
        Assert.AreEqual(0, Incidents().Length);
    }

    [TestMethod]
    public async Task DisablingRule_ClosesItsIncidents()
    {
        var rule = await AddRule(MonitorKinds.Offline, 0, 10);
        await SetDevice(_testData.Org1Device1.ID, x => { x.IsOnline = false; x.LastOnline = DateTimeOffset.Now.AddHours(-2); });
        await _service.RunOnce(DateTimeOffset.Now.AddMinutes(30));
        Assert.IsNull(Incidents().Single().ResolvedAt);

        Assert.IsTrue((await _service.SetRuleEnabled(_testData.Org1.ID, rule.ID, false)).IsSuccess);

        Assert.IsNotNull(Incidents().Single().ResolvedAt);
    }

    [TestMethod]
    public async Task SaveRule_OtherOrganizationGroup_IsRefused()
    {
        var result = await _service.SaveRule(_testData.Org1.ID, new MonitorRule
        {
            Name = "x",
            Kind = MonitorKinds.Offline,
            Minutes = 10,
            Severity = MonitorSeverities.Warning,
            CreateAlert = true,
            DeviceGroupID = "grupo-de-outra-org"
        }, "admin");

        Assert.IsFalse(result.IsSuccess);
    }
}
