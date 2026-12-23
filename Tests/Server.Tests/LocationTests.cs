using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Monitaris.Server.Data;
using Monitaris.Server.Hubs;
using Monitaris.Server.Services;
using Monitaris.Server.Services.Location;
using Monitaris.Server.Tests.Mocks;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Models;
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Monitaris.Server.Tests;

[TestClass]
public class LocationTests
{
#nullable disable
    private TestData _testData;
    private LocationService _service;
    private IAppDbFactory _dbFactory;
    private StubHandler _handler;
#nullable enable

    /// <summary>Responde como o ipwho.is e falha no Nominatim (testes não saem para a internet).</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            if (request.RequestUri!.Host == "ipwho.is")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"success":true,"latitude":-23.55,"longitude":-46.63,"city":"São Paulo","region":"SP","country":"Brasil","connection":{"isp":"Provedor"}}""")
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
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
            db.DeviceLocations.RemoveRange(db.DeviceLocations);
            db.DeviceLostModes.RemoveRange(db.DeviceLostModes);
            await db.SaveChangesAsync();
        }
        _handler = new StubHandler();
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(_handler, false));
        _service = new LocationService(
            _dbFactory,
            factory.Object,
            IoCActivator.ServiceProvider.GetRequiredService<IServiceScopeFactory>(),
            Mock.Of<IAgentHubSessionCache>(),
            new HubContextFixture<AgentHub, IAgentHubClient>().HubContextMock.Object,
            Mock.Of<ILogger<LocationService>>());
    }

    [TestMethod]
    public async Task Record_WindowsReading_IsSaved()
    {
        var device = _testData.Org1Device1;
        device.PublicIP = "177.10.20.30";

        var result = await _service.Record(device,
            new DeviceLocationReading { Ok = true, Latitude = -7.43, Longitude = -34.91, AccuracyMeters = 14 }, "admin");

        Assert.IsTrue(result.IsSuccess, result.Reason);
        Assert.IsNull(result.Value.Note);
        var history = await _service.GetHistory(device.OrganizationID, device.ID);
        Assert.AreEqual(1, history.Count);
        Assert.AreEqual(LocationSources.Windows, history[0].Source);
        Assert.AreEqual("admin", history[0].RequestedBy);
        Assert.AreEqual(-7.43, (await _service.GetLatest(device.OrganizationID))[device.ID].Latitude, 1e-9);
    }

    [TestMethod]
    public async Task Record_WithoutReading_UsesPublicIp()
    {
        var device = _testData.Org1Device1;
        device.PublicIP = "177.10.20.30";

        var result = await _service.Record(device, new DeviceLocationReading { Error = "desligada" }, "admin");

        Assert.IsTrue(result.IsSuccess, result.Reason);
        Assert.AreEqual(LocationSources.Ip, result.Value.Location.Source);
        StringAssert.Contains(result.Value.Note, "IP");
        StringAssert.Contains(result.Value.Location.Address, "São Paulo");
    }

    [TestMethod]
    public async Task Record_PrivateIp_Fails_WithoutCallingInternet()
    {
        var device = _testData.Org1Device1;
        device.PublicIP = "192.168.0.15";

        var result = await _service.Record(device, null, "admin");

        Assert.IsFalse(result.IsSuccess);
        StringAssert.Contains(result.Reason, "IP interno");
        Assert.AreEqual(0, _handler.Calls);
    }

    [TestMethod]
    public async Task LostMode_SaveAndRemove()
    {
        var device = _testData.Org1Device1;
        await _service.SaveLostMode(device, new LostModeRequest { Enabled = true, Message = "Achou? Ligue.", Phone = "4000" }, "admin");
        var lost = await _service.GetLostModes(device.OrganizationID);
        Assert.AreEqual("Achou? Ligue.", lost[device.ID].Message);

        await _service.SaveLostMode(device, new LostModeRequest { Enabled = false }, "admin");
        Assert.AreEqual(0, (await _service.GetLostModes(device.OrganizationID)).Count);
    }
}
