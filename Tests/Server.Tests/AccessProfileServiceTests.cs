using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Server.Data;
using Monitaris.Server.Models;
using Monitaris.Server.Services;
using System.Linq;
using System.Threading.Tasks;

namespace Monitaris.Server.Tests;

[TestClass]
public class AccessProfileServiceTests
{
    private TestData _testData = null!;
    private AccessProfileService _service = null!;

    [TestInitialize]
    public async Task TestInit()
    {
        _testData = new TestData();
        await _testData.Init();
        _service = new AccessProfileService(
            IoCActivator.ServiceProvider.GetRequiredService<IAppDbFactory>(),
            NullLogger<AccessProfileService>.Instance);
    }

    [TestMethod]
    public void BuiltInProfiles_AlwaysExist()
    {
        var profiles = _service.GetProfiles(_testData.Org1Id);
        CollectionAssert.AreEqual(
            new[] { BuiltInProfiles.SupportN1Id, BuiltInProfiles.SupportN2Id, BuiltInProfiles.TechnicianId, BuiltInProfiles.ReadOnlyId },
            profiles.Take(4).Select(x => x.Id).ToArray());
        Assert.IsTrue(profiles.Take(4).All(x => x.IsBuiltIn));
    }

    [TestMethod]
    public async Task UserWithoutProfile_IsTechnician_AndReadOnlyCannotDoAnything()
    {
        var user = _testData.Org1User1;
        var permissions = _service.GetPermissions(user);
        Assert.IsTrue(permissions.RemoteControl && permissions.Scripts && permissions.ManageDevices && permissions.Repairs);
        Assert.AreEqual("Suporte N3", permissions.ProfileName);

        Assert.IsTrue((await _service.AssignUser(_testData.Org1Id, user.Id, BuiltInProfiles.SupportN1Id)).IsSuccess);
        permissions = _service.GetPermissions(user);
        Assert.IsTrue(permissions.RemoteControl);
        Assert.IsFalse(permissions.Scripts || permissions.ManageDevices || permissions.Repairs);
        Assert.IsFalse(_service.GetRemoteControlPermissions(user).SystemActions);
        Assert.IsTrue(_service.GetProfileForUser(user)!.ShowUngroupedDevices);

        Assert.IsTrue((await _service.AssignUser(_testData.Org1Id, user.Id, BuiltInProfiles.SupportN2Id)).IsSuccess);
        permissions = _service.GetPermissions(user);
        Assert.IsTrue(permissions.RemoteControl && permissions.ManageDevices && permissions.Repairs);
        Assert.IsFalse(permissions.Scripts);

        Assert.IsTrue((await _service.AssignUser(_testData.Org1Id, user.Id, BuiltInProfiles.ReadOnlyId)).IsSuccess);
        permissions = _service.GetPermissions(user);
        Assert.IsFalse(permissions.RemoteControl || permissions.Scripts || permissions.ManageDevices || permissions.Repairs);
        Assert.AreEqual(RemoteControlPermissions.None, _service.GetRemoteControlPermissions(user));
    }

    [TestMethod]
    public async Task BuiltInProfiles_KeepFactoryPermissions_AndCannotBeDeleted()
    {
        var readOnly = _service.GetProfiles(_testData.Org1Id).First(x => x.Id == BuiltInProfiles.ReadOnlyId);
        readOnly.AllowScripts = true;
        readOnly.Name = "Outro nome";
        readOnly.UserIds.Add(_testData.Org1User2.Id);

        var saved = await _service.SaveProfile(_testData.Org1Id, readOnly);
        Assert.IsTrue(saved.IsSuccess);
        Assert.IsFalse(saved.Value.AllowScripts);
        Assert.AreEqual("Somente leitura", saved.Value.Name);
        CollectionAssert.Contains(saved.Value.UserIds, _testData.Org1User2.Id);

        Assert.IsFalse((await _service.DeleteProfile(_testData.Org1Id, BuiltInProfiles.TechnicianId)).IsSuccess);
    }

    [TestMethod]
    public async Task Administrator_IsRemovedFromProfiles()
    {
        var admin = _testData.Org1Admin2;
        Assert.IsTrue((await _service.AssignUser(_testData.Org1Id, admin.Id, null)).IsSuccess);
        Assert.IsNull(_service.GetProfileForUser(admin));
    }
}
