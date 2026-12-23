using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Monitaris.Server.Hubs;
using Monitaris.Server.Models;
using Monitaris.Server.Services;
using Monitaris.Server.Services.Stores;
using Monitaris.Server.Tests.Mocks;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Models;
using Monitaris.Shared.Protocol;
using Microsoft.AspNetCore.Http;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Bitbound.SimpleMessenger;

namespace Monitaris.Server.Tests;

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
            .Setup(x => x.GetPermissions(It.IsAny<MonitarisUser?>()))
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
            .Setup(x => x.GetPermissions(It.IsAny<MonitarisUser?>()))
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
            .Setup(x => x.GetPermissions(It.IsAny<MonitarisUser?>()))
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

    [TestMethod]
    public async Task ListDirectory_OldAgent_AsksToUpdate()
    {
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Files)).Returns(false);

        var result = await _circuit.ListDirectory(_testData.Org1Device1.ID, "/home");

        Assert.IsFalse(result.IsSuccess);
        StringAssert.Contains(result.Reason, "Atualizar agente");
        _agentHub.SingleClientProxyMock.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task ListDirectory_RepairsOnlyProfile_IsRefused()
    {
        _accessProfiles
            .Setup(x => x.GetPermissions(It.IsAny<MonitarisUser?>()))
            .Returns(new UserPermissions(false, false, false, true, "Suporte"));
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Files)).Returns(true);

        var result = await _circuit.ListDirectory(_testData.Org1Device1.ID, "/home");

        Assert.IsFalse(result.IsSuccess);
        _agentHub.SingleClientProxyMock.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task ListDirectory_ReturnsWhatTheAgentSends()
    {
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Files)).Returns(true);
        _agentHub.SingleClientProxyMock
            .Setup(x => x.ListDirectory("/home", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeviceDirectoryListing { Path = "/home", Entries = [new() { Name = "ana", IsDirectory = true }] });

        var result = await _circuit.ListDirectory(_testData.Org1Device1.ID, "/home");

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("ana", result.Value.Entries[0].Name);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("..")]
    [DataRow("a/b")]
    [DataRow(@"..\..\Windows")]
    public async Task CreateFolder_InvalidName_DoesNotReachAgent(string name)
    {
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Files)).Returns(true);

        var result = await _circuit.CreateFolder(_testData.Org1Device1.ID, "/home", name);

        Assert.IsFalse(result.IsSuccess);
        _agentHub.SingleClientProxyMock.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task DeletePaths_TooMany_IsRefused()
    {
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Files)).Returns(true);
        var paths = Enumerable.Range(0, CircuitConnection.MaxDeleteItems + 1).Select(x => $"/tmp/{x}").ToArray();

        var result = await _circuit.DeletePaths(_testData.Org1Device1.ID, paths);

        Assert.IsFalse(result.IsSuccess);
        _agentHub.SingleClientProxyMock.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task PrepareDownload_FileUploadedByAgent_BelongsToUserOrganization()
    {
        var dataService = IoCActivator.ServiceProvider.GetRequiredService<IDataService>();
        var bytes = Encoding.UTF8.GetBytes("conteudo");
        var formFile = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "relatorio.txt")
        {
            Headers = new HeaderDictionary(),
            ContentType = "text/plain"
        };
        // O agente envia só com o token: o arquivo chega sem organização.
        var fileId = await dataService.AddSharedFile(formFile, string.Empty);

        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Files)).Returns(true);
        _agentHub.SingleClientProxyMock
            .Setup(x => x.UploadPathToServer("/tmp/relatorio.txt", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeviceFileDownload { Success = true, FileId = fileId, FileName = "relatorio.txt", Size = bytes.Length });

        var result = await _circuit.PrepareDownload(_testData.Org1Device1.ID, "/tmp/relatorio.txt");

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(fileId, result.Value.FileId);
        var stored = await dataService.GetSharedFiled(fileId);
        Assert.AreEqual(_testData.Org1Admin1.OrganizationID, stored.Value?.OrganizationID);
    }

    [TestMethod]
    public async Task GetRegistryKey_OldAgent_AsksToUpdate()
    {
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Registry)).Returns(false);

        var result = await _circuit.GetRegistryKey(_testData.Org1Device1.ID, "HKLM");

        Assert.IsFalse(result.IsSuccess);
        StringAssert.Contains(result.Reason, "Atualizar agente");
        _agentHub.SingleClientProxyMock.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task GetRegistryKey_RepairsProfileIsNotEnough()
    {
        _accessProfiles
            .Setup(x => x.GetPermissions(It.IsAny<MonitarisUser?>()))
            .Returns(new UserPermissions(false, false, false, true, "Suporte"));
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Registry)).Returns(true);

        var result = await _circuit.GetRegistryKey(_testData.Org1Device1.ID, "HKLM");

        Assert.IsFalse(result.IsSuccess);
        _agentHub.SingleClientProxyMock.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task EditRegistry_ProtectedKey_DoesNotReachAgent()
    {
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Registry)).Returns(true);

        var result = await _circuit.EditRegistry(_testData.Org1Device1.ID,
            new DeviceRegistryEdit { Operation = RegistryOperations.DeleteKey, KeyPath = @"HKLM\SOFTWARE\Microsoft" });

        Assert.IsFalse(result.IsSuccess);
        StringAssert.Contains(result.Reason, "essencial");
        _agentHub.SingleClientProxyMock.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task EditRegistry_InvalidData_DoesNotReachAgent()
    {
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Registry)).Returns(true);

        var result = await _circuit.EditRegistry(_testData.Org1Device1.ID, new DeviceRegistryEdit
        {
            Operation = RegistryOperations.SetValue,
            KeyPath = @"HKLM\SOFTWARE\Contoso",
            Name = "Count",
            Kind = RegistryValueKinds.DWord,
            Data = "muito"
        });

        Assert.IsFalse(result.IsSuccess);
        _agentHub.SingleClientProxyMock.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task EditRegistry_SendsNormalizedPathToAgent()
    {
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Registry)).Returns(true);
        DeviceRegistryEdit? sent = null;
        _agentHub.SingleClientProxyMock
            .Setup(x => x.EditRegistry(It.IsAny<DeviceRegistryEdit>(), It.IsAny<CancellationToken>()))
            .Callback<DeviceRegistryEdit, CancellationToken>((edit, _) => sent = edit)
            .ReturnsAsync(DeviceCommandResult.Ok("Valor salvo."));

        var result = await _circuit.EditRegistry(_testData.Org1Device1.ID, new DeviceRegistryEdit
        {
            Operation = RegistryOperations.SetValue,
            KeyPath = @"hklm\SOFTWARE\Contoso\",
            Name = "Count",
            Kind = RegistryValueKinds.DWord,
            Data = "0x10"
        });

        Assert.IsTrue(result.IsSuccess);
        Assert.IsTrue(result.Value.Success);
        Assert.AreEqual(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", sent?.KeyPath);
    }

    [TestMethod]
    public async Task EditAccount_DropsPasswordWhenNotNeeded_AndForwards()
    {
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Accounts)).Returns(true);
        DeviceAccountEdit? sent = null;
        _agentHub.SingleClientProxyMock
            .Setup(x => x.EditAccount(It.IsAny<DeviceAccountEdit>(), It.IsAny<CancellationToken>()))
            .Callback<DeviceAccountEdit, CancellationToken>((edit, _) => sent = edit)
            .ReturnsAsync(DeviceCommandResult.Ok("ok"));

        var result = await _circuit.EditAccount(_testData.Org1Device1.ID,
            new DeviceAccountEdit { Operation = AccountOperations.Update, UserName = "maria", Enabled = false, Password = "nao-devia-ir" });

        Assert.IsTrue(result.IsSuccess);
        Assert.IsNull(sent?.Password);
    }

    [TestMethod]
    public async Task EditAccount_EmptyPassword_DoesNotReachAgent()
    {
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Accounts)).Returns(true);

        var result = await _circuit.EditAccount(_testData.Org1Device1.ID,
            new DeviceAccountEdit { Operation = AccountOperations.SetPassword, UserName = "maria", Password = "" });

        Assert.IsFalse(result.IsSuccess);
        _agentHub.SingleClientProxyMock.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task GetAccounts_RepairsProfileIsNotEnough()
    {
        _accessProfiles
            .Setup(x => x.GetPermissions(It.IsAny<MonitarisUser?>()))
            .Returns(new UserPermissions(false, false, false, true, "Suporte"));
        _agentSessionCache.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Accounts)).Returns(true);

        var result = await _circuit.GetAccounts(_testData.Org1Device1.ID);

        Assert.IsFalse(result.IsSuccess);
        _agentHub.SingleClientProxyMock.VerifyNoOtherCalls();
    }
}
