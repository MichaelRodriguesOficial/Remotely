using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Server.Data;
using Remotely.Server.Hubs;
using Remotely.Server.Services;
using Remotely.Server.Services.Deploy;
using Remotely.Server.Tests.Mocks;
using Remotely.Shared.Entities;
using Remotely.Shared.Interfaces;
using Remotely.Shared.Models.Deploy;
using Remotely.Shared.Protocol;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Remotely.Server.Tests;

[TestClass]
public class DeployTests
{
#nullable disable
    private TestData _testData;
    private DeployService _service;
    private string _contentRoot;
#nullable enable

    [TestInitialize]
    public async Task Init()
    {
        _testData = new TestData();
        await _testData.Init();

        _contentRoot = Path.Combine(Path.GetTempPath(), "remotely-deploy-tests-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.Setup(x => x.ContentRootPath).Returns(_contentRoot);
        _service = new DeployService(
            IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>(),
            environment.Object,
            Mock.Of<ILogger<DeployService>>());
    }

    [TestCleanup]
    public void Cleanup()
    {
        try
        {
            Directory.Delete(_contentRoot, recursive: true);
        }
        catch
        {
            // Temp.
        }
    }

    private async Task<DeployPackage> CreatePackage(string organizationId, string? fileId = null)
    {
        var definition = new DeployDefinition
        {
            Install = new DeployPhase
            {
                Actions = [new() { Type = DeployActionTypes.CreateDirectory, Path = "/tmp/remotely-test" }]
            }
        };
        if (fileId is not null)
        {
            definition.Files.Add(new DeployPackageFile { Name = "app.bin", Source = DeployFileSources.Upload, FileId = fileId, Sha256 = new string('0', 64) });
        }

        var result = await _service.SavePackage(organizationId, new DeployPackage
        {
            Name = "Pacote de teste",
            Platform = DeployPlatforms.Any,
            Definition = JsonSerializer.Serialize(definition, DeployService.Json)
        }, "tester");
        Assert.IsTrue(result.IsSuccess, result.Reason);
        return result.Value!;
    }

    private async Task<DeployJob> CreateJob(DeployPackage package, int maxAttempts = 2)
    {
        var result = await _service.CreateJob(_testData.Org1Id, new DeployJobRequest
        {
            PackageId = package.ID,
            Targets = new DeployTargets { DeviceIds = [_testData.Org1Device1.ID] },
            MaxAttempts = maxAttempts,
            RetryMinutes = 10
        }, _testData.Org1Admin1);
        Assert.IsTrue(result.IsSuccess, result.Reason);
        return result.Value!;
    }

    [TestMethod]
    public async Task StoreFile_ComputesHashAndFillsPackage()
    {
        var bytes = Encoding.UTF8.GetBytes("instalador");
        var file = await _service.StoreFile(_testData.Org1Id, "app.bin", new MemoryStream(bytes), "tester", null, CancellationToken.None);

        Assert.AreEqual(bytes.Length, file.Size);
        Assert.AreEqual(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant(), file.Sha256);

        var package = await CreatePackage(_testData.Org1Id, file.ID);
        var definition = DeployService.ReadDefinition(package.Definition);
        Assert.AreEqual(file.Sha256, definition.Files[0].Sha256);

        var download = await _service.GetFileForDownload(file.ID);
        Assert.IsNotNull(download);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(download.Value.Path));
    }

    [TestMethod]
    public async Task SavePackage_FileFromOtherOrganization_IsRefused()
    {
        var file = await _service.StoreFile(_testData.Org2Id, "app.bin", new MemoryStream([1, 2, 3]), "tester", null, CancellationToken.None);

        var definition = new DeployDefinition
        {
            Files = [new() { Name = "app.bin", Source = DeployFileSources.Upload, FileId = file.ID, Sha256 = file.Sha256 }],
            Install = new DeployPhase { Actions = [new() { Type = DeployActionTypes.CreateDirectory, Path = "/tmp/x" }] }
        };
        var result = await _service.SavePackage(_testData.Org1Id, new DeployPackage
        {
            Name = "Outro",
            Platform = DeployPlatforms.Any,
            Definition = JsonSerializer.Serialize(definition, DeployService.Json)
        }, "tester");

        Assert.IsFalse(result.IsSuccess);
    }

    [TestMethod]
    public async Task CreateJob_DeviceFromOtherOrganization_IsRefused()
    {
        var package = await CreatePackage(_testData.Org1Id);
        var result = await _service.CreateJob(_testData.Org1Id, new DeployJobRequest
        {
            PackageId = package.ID,
            Targets = new DeployTargets { DeviceIds = [_testData.Org2Device1.ID] }
        }, _testData.Org1Admin1);

        Assert.IsFalse(result.IsSuccess);
    }

    [TestMethod]
    public async Task CreateJob_ExpandsGroupsAndDevices()
    {
        var dataService = IoCActivator.ServiceProvider.GetRequiredService<IDataService>();
        await dataService.UpdateDevice(_testData.Org1Device2.ID, null, null, _testData.Org1Group1.ID, null);

        var package = await CreatePackage(_testData.Org1Id);
        var result = await _service.CreateJob(_testData.Org1Id, new DeployJobRequest
        {
            PackageId = package.ID,
            Targets = new DeployTargets
            {
                DeviceIds = [_testData.Org1Device1.ID],
                GroupIds = [_testData.Org1Group1.ID]
            }
        }, _testData.Org1Admin1);
        Assert.IsTrue(result.IsSuccess, result.Reason);

        var targets = await _service.GetTargets(_testData.Org1Id, result.Value!.ID);
        CollectionAssert.AreEquivalent(
            new[] { _testData.Org1Device1.ID, _testData.Org1Device2.ID },
            targets.Select(x => x.DeviceID).ToArray());
        Assert.IsTrue(targets.All(x => x.Status == DeployTargetStatuses.Pending));
    }

    [TestMethod]
    public async Task ApplyReport_Failure_RetriesUntilMaxAttempts()
    {
        var package = await CreatePackage(_testData.Org1Id);
        var job = await CreateJob(package, maxAttempts: 2);
        var target = (await _service.GetTargets(_testData.Org1Id, job.ID)).Single();

        await SetAttempts(target.ID, 1);
        Assert.IsTrue(await _service.ApplyReport(_testData.Org1Device1.ID, new DeployReport { TargetId = target.ID, Status = DeployTargetStatuses.Failed, Message = "erro" }));
        target = (await _service.GetTargets(_testData.Org1Id, job.ID)).Single();
        Assert.AreEqual(DeployTargetStatuses.Retrying, target.Status);
        Assert.IsNotNull(target.NextAttemptAt);

        await SetAttempts(target.ID, 2);
        await _service.ApplyReport(_testData.Org1Device1.ID, new DeployReport { TargetId = target.ID, Status = DeployTargetStatuses.Failed, Message = "erro" });
        target = (await _service.GetTargets(_testData.Org1Id, job.ID)).Single();
        Assert.AreEqual(DeployTargetStatuses.Failed, target.Status);
    }

    [TestMethod]
    public async Task ApplyReport_FromAnotherDevice_IsIgnored()
    {
        var package = await CreatePackage(_testData.Org1Id);
        var job = await CreateJob(package);
        var target = (await _service.GetTargets(_testData.Org1Id, job.ID)).Single();

        await _service.ApplyReport(_testData.Org1Device2.ID, new DeployReport { TargetId = target.ID, Status = DeployTargetStatuses.Succeeded });

        target = (await _service.GetTargets(_testData.Org1Id, job.ID)).Single();
        Assert.AreEqual(DeployTargetStatuses.Pending, target.Status);
    }

    [TestMethod]
    public async Task Dispatcher_SendsToOnlineDeviceWithCapability()
    {
        var package = await CreatePackage(_testData.Org1Id);
        var job = await CreateJob(package);

        var agentHub = new HubContextFixture<AgentHub, IAgentHubClient>();
        var sessions = new Mock<IAgentHubSessionCache>();
        var connectionId = "agent-1";
        sessions.Setup(x => x.TryGetConnectionId(_testData.Org1Device1.ID, out connectionId)).Returns(true);
        sessions.Setup(x => x.HasCapability(_testData.Org1Device1.ID, AgentCapabilities.Deploy)).Returns(true);
        var tokens = new Mock<IExpiringTokenService>();
        tokens.Setup(x => x.GetToken(It.IsAny<DateTimeOffset>())).Returns("token");

        var dispatcher = new DeployDispatcher(
            IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>(),
            sessions.Object,
            agentHub.HubContextMock.Object,
            tokens.Object,
            _service,
            Mock.Of<ILogger<DeployDispatcher>>());

        var sent = await dispatcher.RunOnce(DateTimeOffset.Now);

        Assert.AreEqual(1, sent);
        agentHub.SingleClientProxyMock.Verify(x => x.RunDeployment(It.Is<DeployInstruction>(i =>
            i.PackageName == package.Name && i.DownloadToken == "token" && i.Phase.Actions.Count == 1)), Times.Once);
        var target = (await _service.GetTargets(_testData.Org1Id, job.ID)).Single();
        Assert.AreEqual(DeployTargetStatuses.Sent, target.Status);
        Assert.AreEqual(1, target.Attempts);

        // Já enviado: a próxima rodada não manda de novo.
        Assert.AreEqual(0, await dispatcher.RunOnce(DateTimeOffset.Now));
    }

    [TestMethod]
    public async Task Dispatcher_OldAgent_WaitsWithMessage()
    {
        var package = await CreatePackage(_testData.Org1Id);
        var job = await CreateJob(package);

        var sessions = new Mock<IAgentHubSessionCache>();
        var connectionId = "agent-1";
        sessions.Setup(x => x.TryGetConnectionId(_testData.Org1Device1.ID, out connectionId)).Returns(true);
        var agentHub = new HubContextFixture<AgentHub, IAgentHubClient>();

        var dispatcher = new DeployDispatcher(
            IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>(),
            sessions.Object,
            agentHub.HubContextMock.Object,
            Mock.Of<IExpiringTokenService>(),
            _service,
            Mock.Of<ILogger<DeployDispatcher>>());

        Assert.AreEqual(0, await dispatcher.RunOnce(DateTimeOffset.Now));
        var target = (await _service.GetTargets(_testData.Org1Id, job.ID)).Single();
        Assert.AreEqual(DeployTargetStatuses.Pending, target.Status);
        Assert.AreEqual(DeployDispatcher.OldAgentMessage, target.Message);
    }

    [TestMethod]
    public async Task Dispatcher_FinishesJobWhenAllDevicesDone()
    {
        var package = await CreatePackage(_testData.Org1Id);
        var job = await CreateJob(package);
        var target = (await _service.GetTargets(_testData.Org1Id, job.ID)).Single();
        await SetAttempts(target.ID, 1);
        await _service.ApplyReport(_testData.Org1Device1.ID, new DeployReport { TargetId = target.ID, Status = DeployTargetStatuses.Succeeded });

        var dispatcher = new DeployDispatcher(
            IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>(),
            Mock.Of<IAgentHubSessionCache>(),
            new HubContextFixture<AgentHub, IAgentHubClient>().HubContextMock.Object,
            Mock.Of<IExpiringTokenService>(),
            _service,
            Mock.Of<ILogger<DeployDispatcher>>());
        await dispatcher.RunOnce(DateTimeOffset.Now);

        Assert.AreEqual(DeployJobStatuses.Finished, (await _service.GetJob(_testData.Org1Id, job.ID))!.Job.Status);

        // "Tentar de novo" reabre.
        Assert.AreEqual(1, await _service.RetryTargets(_testData.Org1Id, job.ID, [target.ID]));
        Assert.AreEqual(DeployJobStatuses.Active, (await _service.GetJob(_testData.Org1Id, job.ID))!.Job.Status);
    }

    private DeployDispatcher CreateDispatcher() => new(
        IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>(),
        Mock.Of<IAgentHubSessionCache>(),
        new HubContextFixture<AgentHub, IAgentHubClient>().HubContextMock.Object,
        Mock.Of<IExpiringTokenService>(),
        _service,
        Mock.Of<ILogger<DeployDispatcher>>());

    [TestMethod]
    public async Task CreateJob_TypedCommand_BecomesOneActionPackage()
    {
        var result = await _service.CreateJob(_testData.Org1Id, new DeployJobRequest
        {
            Kind = DeployJobKinds.Script,
            ScriptName = "Limpar temp",
            Shell = Remotely.Shared.Enums.ScriptingShell.Bash,
            ScriptContent = "rm -rf /tmp/x",
            Targets = new DeployTargets { DeviceIds = [_testData.Org1Device1.ID] }
        }, _testData.Org1Admin1);

        Assert.IsTrue(result.IsSuccess, result.Reason);
        Assert.AreEqual(DeployJobKinds.Script, result.Value!.Kind);
        Assert.AreEqual(DeployPlatforms.Linux, result.Value.Platform);
        var action = DeployService.ReadDefinition(result.Value.Definition).Install.Actions.Single();
        Assert.AreEqual("rm -rf /tmp/x", action.Script);
    }

    [TestMethod]
    public async Task CreateJob_ScriptFromLibrary_RespectsVisibility()
    {
        var dataService = IoCActivator.ServiceProvider.GetRequiredService<IDataService>();
        var script = new SavedScript
        {
            Id = Guid.NewGuid(),
            Name = "Privado do admin 2",
            Content = "echo oi",
            Shell = Remotely.Shared.Enums.ScriptingShell.Bash,
            IsPublic = false,
            CreatorId = _testData.Org1Admin2.Id,
            OrganizationID = _testData.Org1Id
        };
        await dataService.AddOrUpdateSavedScript(script, _testData.Org1Admin2.Id);

        var request = new DeployJobRequest
        {
            Kind = DeployJobKinds.Script,
            ScriptId = script.Id,
            Targets = new DeployTargets { DeviceIds = [_testData.Org1Device1.ID] }
        };

        Assert.IsFalse((await _service.CreateJob(_testData.Org1Id, request, _testData.Org1Admin1)).IsSuccess);
        Assert.IsTrue((await _service.CreateJob(_testData.Org1Id, request, _testData.Org1Admin2)).IsSuccess);
    }

    [TestMethod]
    public async Task Dispatcher_Repeat_ResetsFinishedTargets()
    {
        var package = await CreatePackage(_testData.Org1Id);
        var start = DateTimeOffset.Now.AddDays(-1).AddMinutes(-5);
        var result = await _service.CreateJob(_testData.Org1Id, new DeployJobRequest
        {
            PackageId = package.ID,
            Targets = new DeployTargets { DeviceIds = [_testData.Org1Device1.ID] },
            StartAt = start,
            Repeat = DeployRepeat.Daily
        }, _testData.Org1Admin1);
        Assert.IsTrue(result.IsSuccess, result.Reason);
        var target = (await _service.GetTargets(_testData.Org1Id, result.Value!.ID)).Single();
        await SetAttempts(target.ID, 1);
        await _service.ApplyReport(_testData.Org1Device1.ID, new DeployReport { TargetId = target.ID, Status = DeployTargetStatuses.Succeeded });

        await CreateDispatcher().RunOnce(DateTimeOffset.Now);

        target = (await _service.GetTargets(_testData.Org1Id, result.Value.ID)).Single();
        Assert.AreEqual(DeployTargetStatuses.Pending, target.Status);
        var job = (await _service.GetJob(_testData.Org1Id, result.Value.ID))!.Job;
        Assert.AreEqual(DeployJobStatuses.Active, job.Status);
        Assert.IsTrue(job.NextRunAt > DateTimeOffset.Now);
    }

    [TestMethod]
    public async Task MigrateLegacySchedules_CreatesRepeatingScriptJob()
    {
        var dataService = IoCActivator.ServiceProvider.GetRequiredService<IDataService>();
        var script = new SavedScript
        {
            Id = Guid.NewGuid(),
            Name = "Limpeza",
            Content = "echo limpa",
            Shell = Remotely.Shared.Enums.ScriptingShell.Bash,
            IsPublic = true,
            CreatorId = _testData.Org1Admin1.Id,
            OrganizationID = _testData.Org1Id
        };
        await dataService.AddOrUpdateSavedScript(script, _testData.Org1Admin1.Id);
        await dataService.AddOrUpdateScriptSchedule(new ScriptSchedule
        {
            Name = "Limpeza semanal",
            CreatorId = _testData.Org1Admin1.Id,
            OrganizationID = _testData.Org1Id,
            SavedScriptId = script.Id,
            Interval = Remotely.Shared.Enums.RepeatInterval.Weekly,
            StartAt = DateTimeOffset.Now.AddDays(-10),
            NextRun = DateTimeOffset.Now.AddDays(-3),
            Devices = [_testData.Org1Device1]
        });

        Assert.AreEqual(1, await _service.MigrateLegacySchedules(dataService));

        var job = (await _service.GetJobs(_testData.Org1Id)).Single().Job;
        Assert.AreEqual(DeployJobKinds.Script, job.Kind);
        Assert.AreEqual(DeployRepeat.Weekly, job.RepeatInterval);
        Assert.IsTrue(job.StartAt > DateTimeOffset.Now);
        Assert.AreEqual(0, await _service.MigrateLegacySchedules(dataService));
    }

    private static async Task SetAttempts(string targetId, int attempts)
    {
        using var db = IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>().GetContext();
        var target = db.DeployJobTargets.Single(x => x.ID == targetId);
        target.Attempts = attempts;
        target.Status = DeployTargetStatuses.Running;
        await db.SaveChangesAsync();
    }
}
