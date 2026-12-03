using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Server.Hubs;
using Remotely.Server.Models;
using Remotely.Server.Services;
using Remotely.Server.Services.Stores;
using Remotely.Server.Tests.Mocks;
using Remotely.Shared.Entities;
using Remotely.Shared.Interfaces;
using Remotely.Shared.Models;
using Remotely.Shared.Protocol;
using System.Threading;
using System.Threading.Tasks;
using Bitbound.SimpleMessenger;

namespace Remotely.Server.Tests;

/// <summary>Abas Processos e Serviços: quem pode pedir e quando o pedido chega ao agente.</summary>
[TestClass]
public class SystemToolsTests
{
#nullable disable
    private TestData _testData;
    private HubContextFixture<AgentHub, IAgentHubClient> _agentHub;
    private Mock<IAgentHubSessionCache> _agentSessionCache;
    private Mock<IAccessProfileService> _accessProfiles;
    private Mock<IToastService> _toastService;
    private CircuitConnection _circuit;
#nullable enable

    [TestInitialize]
    public async Task Init()
    {
        _testData = new TestData();
        await _testData.Init();

        _agentHub = new HubContextFixture<AgentHub, IAgentHubClient>();
        _agentSessionCache = new Mock<IAgentHubSessionCache>();
        _accessProfiles = new Mock<IAccessProfileService>();
        _toastService = new Mock<IToastService>();
        _accessProfiles
            .Setup(x => x.GetPermissions(It.IsAny<RemotelyUser?>()))
            .Returns(UserPermissions.Full);

        var device = _testData.Org1Device1;
        var connectionId = "agent-connection";
        _agentSessionCache.Setup(x => x.TryGetByDeviceId(device.ID, out device)).Returns(true);
        _agentSessionCache.Setup(x => x.TryGetConnectionId(device.ID, out connectionId)).Returns(true);

        _circuit = new CircuitConnection(
            new Mock<IAuthService>().Object,
            IoCActivator.ServiceProvider.GetRequiredService<IDataService>(),
            new Mock<ISelectedCardsStore>().Object,
            _agentHub.HubContextMock.Object,
            new Mock<ICircuitManager>().Object,
            _toastService.Object,
            new Mock<IExpiringTokenService>().Object,
            _agentSessionCache.Object,
            new Mock<IMessenger>().Object,
            _accessProfiles.Object,
            new Mock<IRemoteControlLauncher>().Object,
            new Mock<IAgentUpdater>().Object,
            new Mock<IAgentScriptRunner>().Object,
            new Mock<ILogger<CircuitConnection>>().Object)
        {
            User = _testData.Org1Admin1
        };
    }

    [TestMethod]
    public async Task GetProcesses_OldAgent_AsksToUpdate()
    {
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.SystemTools)).Returns(false);

        var result = await _circuit.GetProcesses(_testData.Org1Device1.ID);

        Assert.IsFalse(result.IsSuccess);
        StringAssert.Contains(result.Reason, "Atualizar agente");
        _agentHub.SingleClientProxyMock.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task GetProcesses_ReturnsWhatTheAgentSends()
    {
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.SystemTools)).Returns(true);
        var list = new DeviceProcessList { Processes = [new() { Id = 42, Name = "notepad" }] };
        _agentHub.SingleClientProxyMock
            .Setup(x => x.GetProcesses(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(list);

        var result = await _circuit.GetProcesses(_testData.Org1Device1.ID);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("notepad", result.Value.Processes[0].Name);
    }

    [TestMethod]
    public async Task KillProcess_RepairsProfileIsEnough_WithoutWarningToast()
    {
        _accessProfiles
            .Setup(x => x.GetPermissions(It.IsAny<RemotelyUser?>()))
            .Returns(new UserPermissions(false, false, false, true, "Suporte"));
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.SystemTools)).Returns(true);
        _agentHub.SingleClientProxyMock
            .Setup(x => x.KillProcess(42, "notepad", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(DeviceCommandResult.Ok("encerrado"));

        var result = await _circuit.KillProcess(_testData.Org1Device1.ID, 42, "notepad", false);

        Assert.IsTrue(result.IsSuccess);
        Assert.IsTrue(result.Value.Success);
        _toastService.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task ControlService_WithoutPermission_DoesNotReachAgent()
    {
        _accessProfiles
            .Setup(x => x.GetPermissions(It.IsAny<RemotelyUser?>()))
            .Returns(new UserPermissions(true, true, false, false, "Somente acesso"));
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.SystemTools)).Returns(true);

        var result = await _circuit.ControlService(_testData.Org1Device1.ID, "Spooler", ServiceActions.Stop);

        Assert.IsFalse(result.IsSuccess);
        _agentHub.SingleClientProxyMock.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task ControlService_UnknownAction_IsRefused()
    {
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.SystemTools)).Returns(true);

        var result = await _circuit.ControlService(_testData.Org1Device1.ID, "Spooler", "delete");

        Assert.IsFalse(result.IsSuccess);
        _agentHub.SingleClientProxyMock.VerifyNoOtherCalls();
    }
}
