using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Monitaris.Server.Data;
using Monitaris.Server.Services.Deploy;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Models.Deploy;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Monitaris.Server.Tests;

[TestClass]
public class PolicyTests
{
#nullable disable
    private TestData _testData;
    private DeployService _deploy;
    private PolicyService _policies;
    private Mock<IDeployDispatcher> _dispatcher;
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
            db.GroupPolicies.RemoveRange(db.GroupPolicies);
            db.DeployJobTargets.RemoveRange(db.DeployJobTargets);
            db.DeployJobs.RemoveRange(db.DeployJobs);
            db.DeployPackages.RemoveRange(db.DeployPackages);
            await db.SaveChangesAsync();
        }

        var environment = new Mock<IWebHostEnvironment>();
        environment.Setup(x => x.ContentRootPath).Returns(Path.Combine(Path.GetTempPath(), "monitaris-policy-tests"));
        _deploy = new DeployService(_dbFactory, environment.Object, Mock.Of<ILogger<DeployService>>());
        _dispatcher = new Mock<IDeployDispatcher>();
        _policies = new PolicyService(_dbFactory, _deploy, _dispatcher.Object, Mock.Of<ILogger<PolicyService>>());
    }

    private async Task<DeployPackage> Package(string name)
    {
        var definition = new DeployDefinition
        {
            Install = new DeployPhase { Actions = [new() { Type = DeployActionTypes.Winget, PackageId = name }] },
            Uninstall = new DeployPhase { Actions = [new() { Type = DeployActionTypes.Winget, PackageId = name, WingetMode = WingetModes.Uninstall }] }
        };
        var result = await _deploy.SavePackage(_testData.Org1Id, new DeployPackage
        {
            Name = name,
            Platform = DeployPlatforms.Windows,
            Definition = JsonSerializer.Serialize(definition, DeployService.Json)
        }, "admin");
        Assert.IsTrue(result.IsSuccess, result.Reason);
        return result.Value!;
    }

    private DeployJob[] Jobs()
    {
        using var db = _dbFactory.GetContext();
        return db.DeployJobs.ToArray();
    }

    [TestMethod]
    public void Validate_CatchesCommonMistakes()
    {
        var item = new PolicyItem { Kind = DeployJobKinds.Package, SourceId = "a", Name = "A" };
        Assert.AreEqual(0, PolicyRules.Validate("P", ["g"], [item], 24, null, null).Count);
        Assert.IsTrue(PolicyRules.Validate("", ["g"], [item], 24, null, null).Any());
        Assert.IsTrue(PolicyRules.Validate("P", [], [item], 24, null, null).Any(x => x.Contains("grupo")));
        Assert.IsTrue(PolicyRules.Validate("P", ["g"], [], 24, null, null).Any(x => x.Contains("item")));
        Assert.IsTrue(PolicyRules.Validate("P", ["g"], [item, item], 24, null, null).Any(x => x.Contains("duas vezes")));
        var remove = new PolicyItem { Kind = DeployJobKinds.Package, SourceId = "a", Name = "A", Operation = DeployOperations.Uninstall };
        Assert.IsTrue(PolicyRules.Validate("P", ["g"], [item, remove], 24, null, null).Any(x => x.Contains("instalado e desinstalado")));
        Assert.IsTrue(PolicyRules.Validate("P", ["g"], [item], 24, "12:00", null).Any(x => x.Contains("Janela")));
        Assert.AreEqual(0, PolicyRules.Validate("P", ["g"], [item], 24, "12:00", "13:00").Count);
    }

    [TestMethod]
    public async Task Save_CreatesOneKeptJobPerItem_ForTheGroups()
    {
        var chrome = await Package("Google.Chrome");
        var zip = await Package("7zip.7zip");

        var result = await _policies.Save(_testData.Org1Id, new GroupPolicy { ID = "", Name = "Padrão", ReapplyHours = 24, WindowStart = "12:00", WindowEnd = "13:00" },
            [_testData.Org1Group1.ID],
            [
                new PolicyItem { Kind = DeployJobKinds.Package, SourceId = chrome.ID, Name = "x" },
                new PolicyItem { Kind = DeployJobKinds.Package, SourceId = zip.ID, Operation = DeployOperations.Uninstall, Name = "y" }
            ],
            _testData.Org1Admin1);

        Assert.IsTrue(result.IsSuccess, result.Reason);
        var jobs = Jobs();
        Assert.AreEqual(2, jobs.Length);
        Assert.IsTrue(jobs.All(x => x.PolicyID == result.Value.ID && x.ReapplyHours == 24 && x.WindowStart == "12:00" && x.Status == DeployJobStatuses.Active));
        Assert.IsTrue(jobs.All(x => DeployService.ReadTargets(x.Targets).GroupIds.SequenceEqual(new[] { _testData.Org1Group1.ID })));
        Assert.IsTrue(jobs.Any(x => x.Operation == DeployOperations.Uninstall && x.Name.Contains("7zip.7zip")));
        Assert.AreEqual("Google.Chrome", PolicyService.ReadItems(result.Value.Items)[0].Name, "O nome vem da biblioteca.");
        _dispatcher.Verify(x => x.Kick(), Times.Once);
    }

    [TestMethod]
    public async Task Disable_StopsJobs_AndEnableRecreates()
    {
        var chrome = await Package("Google.Chrome");
        var saved = await _policies.Save(_testData.Org1Id, new GroupPolicy { ID = "", Name = "P", ReapplyHours = 24 },
            [_testData.Org1Group1.ID], [new PolicyItem { Kind = DeployJobKinds.Package, SourceId = chrome.ID, Name = "c" }], _testData.Org1Admin1);
        Assert.IsTrue(saved.IsSuccess, saved.Reason);

        Assert.IsTrue((await _policies.SetEnabled(_testData.Org1Id, saved.Value.ID, false, _testData.Org1Admin1)).IsSuccess);
        Assert.IsTrue(Jobs().All(x => x.Status == DeployJobStatuses.Canceled));

        Assert.IsTrue((await _policies.SetEnabled(_testData.Org1Id, saved.Value.ID, true, _testData.Org1Admin1)).IsSuccess);
        Assert.AreEqual(1, Jobs().Count(x => x.Status == DeployJobStatuses.Active));
    }

    [TestMethod]
    public async Task SaveWithoutChanges_DoesNotRecreateJobs()
    {
        var chrome = await Package("Google.Chrome");
        var items = new[] { new PolicyItem { Kind = DeployJobKinds.Package, SourceId = chrome.ID, Name = "Google.Chrome" } };
        var saved = await _policies.Save(_testData.Org1Id, new GroupPolicy { ID = "", Name = "P", ReapplyHours = 24 },
            [_testData.Org1Group1.ID], items, _testData.Org1Admin1);
        Assert.IsTrue(saved.IsSuccess, saved.Reason);

        var again = await _policies.Save(_testData.Org1Id, new GroupPolicy { ID = saved.Value.ID, Name = "P", Description = "nova descrição", ReapplyHours = 24, Enabled = true },
            [_testData.Org1Group1.ID], items, _testData.Org1Admin1);
        Assert.IsTrue(again.IsSuccess, again.Reason);
        Assert.AreEqual(1, Jobs().Length);

        var reapplied = await _policies.Reapply(_testData.Org1Id, saved.Value.ID, _testData.Org1Admin1);
        Assert.AreEqual(1, reapplied.Value);
        Assert.AreEqual(1, Jobs().Count(x => x.Status == DeployJobStatuses.Active));
        Assert.AreEqual(1, Jobs().Count(x => x.Status == DeployJobStatuses.Canceled));
    }

    [TestMethod]
    public async Task Save_GroupFromOtherOrganization_IsRefused()
    {
        var chrome = await Package("Google.Chrome");
        var result = await _policies.Save(_testData.Org1Id, new GroupPolicy { ID = "", Name = "P", ReapplyHours = 24 },
            [_testData.Org2Group1.ID], [new PolicyItem { Kind = DeployJobKinds.Package, SourceId = chrome.ID, Name = "c" }], _testData.Org1Admin1);

        Assert.IsFalse(result.IsSuccess);
        Assert.AreEqual(0, Jobs().Length);
    }

    [TestMethod]
    public async Task Delete_StopsJobs()
    {
        var chrome = await Package("Google.Chrome");
        var saved = await _policies.Save(_testData.Org1Id, new GroupPolicy { ID = "", Name = "P", ReapplyHours = 24 },
            [_testData.Org1Group1.ID], [new PolicyItem { Kind = DeployJobKinds.Package, SourceId = chrome.ID, Name = "c" }], _testData.Org1Admin1);

        Assert.IsTrue((await _policies.Delete(_testData.Org1Id, saved.Value!.ID)).IsSuccess);
        Assert.IsTrue(Jobs().All(x => x.Status == DeployJobStatuses.Canceled));
        Assert.AreEqual(0, (await _policies.GetPolicies(_testData.Org1Id)).Count);
    }
}
