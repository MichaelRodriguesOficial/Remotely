using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Monitaris.Server.Data;
using Monitaris.Server.Services.Reports;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Models;
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Monitaris.Server.Tests;

[TestClass]
public class ReportScheduleTests
{
#nullable disable
    private TestData _testData;
    private IAppDbFactory _dbFactory;
    private ReportScheduleService _service;
    private StubHandler _handler;
#nullable enable

    private sealed class StubHandler : HttpMessageHandler
    {
        public string? LastBody;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [TestInitialize]
    public async Task Init()
    {
        _testData = new TestData();
        await _testData.Init();
        _dbFactory = IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>();
        using (var db = _dbFactory.GetContext())
        {
            db.ReportSchedules.RemoveRange(db.ReportSchedules);
            db.RemoteControlSessionLogs.RemoveRange(db.RemoteControlSessionLogs);
            await db.SaveChangesAsync();
        }
        _handler = new StubHandler();
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(_handler, false));
        _service = new ReportScheduleService(
            _dbFactory,
            IoCActivator.ServiceProvider.GetRequiredService<IServiceScopeFactory>(),
            factory.Object,
            Mock.Of<ILogger<ReportScheduleService>>());
    }

    private ReportSchedule NewSchedule(string kind) => new()
    {
        ID = string.Empty,
        Name = ReportKinds.Label(kind),
        Kind = kind,
        Frequency = ReportFrequencies.Daily,
        Hour = 8,
        Enabled = true,
        EmailTo = "ti@empresa.com.br"
    };

    [TestMethod]
    public async Task Save_SetsNextRun_AndInventoryListsOrganizationDevicesOnly()
    {
        var saved = await _service.Save(_testData.Org1Id, NewSchedule(ReportKinds.Inventory), "admin");
        Assert.IsTrue(saved.IsSuccess, saved.Reason);
        Assert.IsNotNull(saved.Value!.NextRunAt);
        Assert.IsTrue(saved.Value.NextRunAt > DateTimeOffset.Now);

        var table = await _service.Build(saved.Value, DateTimeOffset.Now);
        var names = table.Rows.Select(x => x[0]).ToList();
        CollectionAssert.Contains(names, _testData.Org1Device1.DeviceName);
        CollectionAssert.DoesNotContain(names, _testData.Org2Device1.DeviceName);
        Assert.AreEqual(table.Columns.Length, table.Rows[0].Length);
    }

    [TestMethod]
    public async Task RunDue_SendsAndSchedulesNext()
    {
        var schedule = NewSchedule(ReportKinds.Sessions);
        schedule.EmailTo = null;
        schedule.WebhookUrl = "https://automacao.empresa.com.br/webhook/relatorios";
        var saved = (await _service.Save(_testData.Org1Id, schedule, "admin")).Value!;
        using (var db = _dbFactory.GetContext())
        {
            db.RemoteControlSessionLogs.Add(new RemoteControlSessionLog
            {
                OrganizationID = _testData.Org1Id,
                DeviceID = _testData.Org1Device1.ID,
                DeviceName = _testData.Org1Device1.DeviceName,
                RequesterName = "EMPRESA\\ana",
                Mode = "Unattended",
                StartedAt = DateTimeOffset.Now.AddHours(-2),
                EndedAt = DateTimeOffset.Now.AddHours(-1)
            });
            var row = db.ReportSchedules.Single(x => x.ID == saved.ID);
            row.NextRunAt = DateTimeOffset.Now.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        var now = DateTimeOffset.Now;
        Assert.AreEqual(1, await _service.RunDue(now));

        var after = (await _service.GetSchedules(_testData.Org1Id)).Single();
        Assert.IsTrue(after.LastSuccess, after.LastResult);
        StringAssert.Contains(after.LastResult, "1 linha");
        StringAssert.Contains(_handler.LastBody, "EMPRESA\\\\ana");
        Assert.IsTrue(after.NextRunAt > now);

        Assert.AreEqual(0, await _service.RunDue(now.AddSeconds(5)), "Não reenvia antes da hora.");
    }

    [TestMethod]
    public async Task Save_RejectsGroupOfOtherOrganization()
    {
        var schedule = NewSchedule(ReportKinds.Compliance);
        schedule.DeviceGroupID = "grupo-que-nao-existe";
        Assert.IsFalse((await _service.Save(_testData.Org1Id, schedule, "admin")).IsSuccess);
    }
}
