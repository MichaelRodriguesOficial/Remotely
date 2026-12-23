using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Server.Services;
using Monitaris.Shared.Dtos;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Extensions;
using Monitaris.Shared.Enums;
using Monitaris.Shared.Models;
using Monitaris.Shared.Utilities;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Monitaris.Server.Tests;

[TestClass]
public class DataServiceTests
{
    private readonly string _newDeviceID = "NewDeviceName";
    private IDataService _dataService = null!;
    private TestData _testData = null!;

    [TestMethod]
    public async Task AddAlert()
    {
        await _dataService.AddAlert(_testData.Org1Device1.ID, _testData.Org1Id, "Test Message");

        var alerts = _dataService.GetAlerts(_testData.Org1Admin1.Id);

        Assert.AreEqual("Test Message", alerts.First().Message);
    }

    [TestMethod]
    public async Task AddOrUpdateDevice()
    {
        var storedDevice = (await _dataService.GetDevice(_newDeviceID)).Value;

        Assert.IsNull(storedDevice);

        var newDevice = new DeviceClientDto()
        {
            ID = _newDeviceID,
            OrganizationID = _testData.Org1Id,
            DeviceName = Environment.MachineName,
            Is64Bit = Environment.Is64BitOperatingSystem
        };

        var result = await _dataService.AddOrUpdateDevice(newDevice);
        Assert.IsTrue(result.IsSuccess);

        storedDevice = (await _dataService.GetDevice(_newDeviceID)).Value;

        Assert.AreEqual(_newDeviceID, storedDevice!.ID);
        Assert.AreEqual(Environment.MachineName, storedDevice.DeviceName);
        Assert.AreEqual(Environment.Is64BitOperatingSystem, storedDevice.Is64Bit);
    }

    [TestMethod]
    public async Task CreateDevice()
    {
        var deviceOptions = new DeviceSetupOptions()
        {
            DeviceID = Guid.NewGuid().ToString(),
            DeviceAlias = "Spare Laptop",
            OrganizationID = _testData.Org1Id
        };

        // First call should create and return device.
        var savedDevice = (await _dataService.CreateDevice(deviceOptions)).Value!;
        Assert.IsInstanceOfType(savedDevice, typeof(Device));

        // Second call with same DeviceUuid should fail.
        var secondSave = await _dataService.CreateDevice(deviceOptions);
        Assert.IsFalse(secondSave.IsSuccess);
    }

    [TestMethod]
    public async Task CreateDevice_RejectsUnknownOrganizationAndBadInput()
    {
        // Organização que não existe.
        var unknownOrg = await _dataService.CreateDevice(new DeviceSetupOptions
        {
            DeviceID = Guid.NewGuid().ToString(),
            OrganizationID = Guid.NewGuid().ToString()
        });
        Assert.IsFalse(unknownOrg.IsSuccess);

        // ID que não é GUID.
        var badId = await _dataService.CreateDevice(new DeviceSetupOptions
        {
            DeviceID = "qualquer-coisa",
            OrganizationID = _testData.Org1Id
        });
        Assert.IsFalse(badId.IsSuccess);

        // Apelido gigante.
        var longAlias = await _dataService.CreateDevice(new DeviceSetupOptions
        {
            DeviceID = Guid.NewGuid().ToString(),
            DeviceAlias = new string('x', 500),
            OrganizationID = _testData.Org1Id
        });
        Assert.IsFalse(longAlias.IsSuccess);
    }

    [TestMethod]
    public async Task ChangeUserIsAdmin_ProtectsSuperAdminAndLastAdmin()
    {
        // Administrador comum não tira o administrador de um SuperAdmin.
        var bySimpleAdmin = await _dataService.ChangeUserIsAdmin(_testData.Org1Id, _testData.Org1Admin1.Id, false, actorIsServerAdmin: false);
        Assert.IsFalse(bySimpleAdmin.IsSuccess);

        // A organização não fica sem administrador.
        var first = await _dataService.ChangeUserIsAdmin(_testData.Org2Id, _testData.Org2Admin2.Id, false);
        Assert.IsTrue(first.IsSuccess);
        var last = await _dataService.ChangeUserIsAdmin(_testData.Org2Id, _testData.Org2Admin1.Id, false);
        Assert.IsFalse(last.IsSuccess);

        // Outra organização: usuário não encontrado.
        var otherOrg = await _dataService.ChangeUserIsAdmin(_testData.Org1Id, _testData.Org2User1.Id, true);
        Assert.IsFalse(otherOrg.IsSuccess);
    }

    [TestMethod]
    public async Task DeviceGroupPermissions()
    {
        var everyone = new[] { _testData.Org1Admin1, _testData.Org1Admin2, _testData.Org1User1, _testData.Org1User2, _testData.Org2User1 }
            .Select(x => x.Id)
            .ToArray();

        // Padrão: computador sem grupo aparece para todos da organização (para alocar num grupo).
        Assert.AreEqual(2, _dataService.GetDevicesForUser(_testData.Org1Admin1.UserName!).Length);
        Assert.AreEqual(2, _dataService.GetDevicesForUser(_testData.Org1User1.UserName!).Length);
        Assert.AreEqual(2, _dataService.GetDevicesForUser(_testData.Org1User2.UserName!).Length);
        // Org2User1 vê só os 2 computadores (sem grupo) da organização dele.
        Assert.AreEqual(2, _dataService.GetDevicesForUser(_testData.Org2User1.UserName!).Length);
        Assert.IsTrue(_dataService.DoesUserHaveAccessToDevice(_testData.Org1Device1.ID, _testData.Org1User1));
        Assert.IsFalse(_dataService.DoesUserHaveAccessToDevice(_testData.Org1Device1.ID, _testData.Org2User1));
        CollectionAssert.AreEquivalent(
            new[] { _testData.Org1Admin1.Id, _testData.Org1Admin2.Id, _testData.Org1User1.Id, _testData.Org1User2.Id },
            _dataService.FilterUsersByDevicePermission(everyone, _testData.Org1Device1.ID));

        // Perfil com "Ver computadores sem grupo" desligado: só os grupos da pessoa.
        await _dataService.SetSeeUngroupedDevices(_testData.Org1Id, [_testData.Org1User1.Id, _testData.Org1User2.Id], false);
        _testData.Org1User1.SeeUngroupedDevices = false;
        _testData.Org1User2.SeeUngroupedDevices = false;

        Assert.AreEqual(2, _dataService.GetDevicesForUser(_testData.Org1Admin2.UserName!).Length);
        Assert.AreEqual(0, _dataService.GetDevicesForUser(_testData.Org1User1.UserName!).Length);
        Assert.AreEqual(0, _dataService.GetDevicesForUser(_testData.Org1User2.UserName!).Length);
        Assert.IsTrue(_dataService.DoesUserHaveAccessToDevice(_testData.Org1Device1.ID, _testData.Org1Admin1));
        Assert.IsFalse(_dataService.DoesUserHaveAccessToDevice(_testData.Org1Device1.ID, _testData.Org1User1));
        CollectionAssert.AreEquivalent(
            new[] { _testData.Org1Admin1.Id, _testData.Org1Admin2.Id },
            _dataService.FilterUsersByDevicePermission(everyone, _testData.Org1Device1.ID));

        var groupID = _testData.Org1Group1.ID;
        _dataService.AddUserToDeviceGroup(_testData.Org1Id, groupID, _testData.Org1User1.UserName!, out _);
        _testData.Org1Device1.DeviceGroupID = groupID;
        await _dataService.UpdateDevice(_testData.Org1Device1.ID, "", "", groupID, "");

        Assert.AreEqual(2, _dataService.GetDevicesForUser(_testData.Org1Admin1.UserName!).Length);
        Assert.AreEqual(1, _dataService.GetDevicesForUser(_testData.Org1User1.UserName!).Length);
        Assert.AreEqual(0, _dataService.GetDevicesForUser(_testData.Org1User2.UserName!).Length);
        // Org2User1 vê só os 2 computadores (sem grupo) da organização dele.
        Assert.AreEqual(2, _dataService.GetDevicesForUser(_testData.Org2User1.UserName!).Length);
        Assert.IsTrue(_dataService.DoesUserHaveAccessToDevice(_testData.Org1Device1.ID, _testData.Org1User1));
        Assert.IsFalse(_dataService.DoesUserHaveAccessToDevice(_testData.Org1Device1.ID, _testData.Org1User2));

        var allDevices = _dataService.GetAllDevices(_testData.Org1Id).Select(x => x.ID).ToArray();
        Assert.AreEqual(2, _dataService.FilterDeviceIdsByUserPermission(allDevices, _testData.Org1Admin1).Length);
        Assert.AreEqual(1, _dataService.FilterDeviceIdsByUserPermission(allDevices, _testData.Org1User1).Length);
        Assert.AreEqual(0, _dataService.FilterDeviceIdsByUserPermission(allDevices, _testData.Org1User2).Length);
        Assert.AreEqual(0, _dataService.FilterDeviceIdsByUserPermission(allDevices, _testData.Org2User1).Length);

        CollectionAssert.AreEquivalent(
            new[] { _testData.Org1Admin1.Id, _testData.Org1Admin2.Id, _testData.Org1User1.Id },
            _dataService.FilterUsersByDevicePermission(everyone, _testData.Org1Device1.ID));

        // Mover em lote: quem não é administrador só coloca em grupos dos quais participa.
        var moveDenied = await _dataService.MoveDevicesToGroup(_testData.Org1User2, [_testData.Org1Device2.ID], groupID);
        Assert.IsFalse(moveDenied.IsSuccess);
        var moved = await _dataService.MoveDevicesToGroup(_testData.Org1Admin1, [_testData.Org1Device2.ID], groupID);
        Assert.IsTrue(moved.IsSuccess);
        Assert.AreEqual(1, moved.Value);
        Assert.AreEqual(2, _dataService.GetDevicesForUser(_testData.Org1User1.UserName!).Length);
    }

    [TestMethod]
    public async Task GetPendingScriptRuns_GivenMultipleRunsQueued_ReturnsOnlyLatest()
    {
        var now = Time.Now;

        var savedScript = new SavedScript()
        {
            Content = "Get-ChildItem",
            Creator = _testData.Org1Admin1,
            CreatorId = _testData.Org1Admin1.Id,
            Name = "GCI",
            Organization = _testData.Org1Admin1.Organization,
            OrganizationID = _testData.Org1Id,
            Shell = ScriptingShell.PSCore
        };

        await _dataService.AddOrUpdateSavedScript(savedScript, _testData.Org1Admin1.Id);

        var scriptRun = new ScriptRun()
        {
            Devices = new() { _testData.Org1Device1 },
            InputType = ScriptInputType.ScheduledScript,
            SavedScriptId = savedScript.Id,
            Initiator = _testData.Org1Admin1.UserName,
            RunAt = now,
            OrganizationID = _testData.Org1Id,
            Organization = _testData.Org1Admin1.Organization,
            RunOnNextConnect = true
        };

        await _dataService.AddScriptRun(scriptRun);

        scriptRun.Id = 0;
        scriptRun.RunAt = now.AddMinutes(1);

        await _dataService.AddScriptRun(scriptRun);

        Time.Adjust(TimeSpan.FromMinutes(2));

        var pendingRuns = await _dataService.GetPendingScriptRuns(_testData.Org1Device1.ID);

        Assert.AreEqual(1, pendingRuns.Count());
        Assert.AreEqual(2, pendingRuns.First().Id);

        var dto = new ScriptResultDto()
        {
            DeviceID = _testData.Org1Device1.ID,
            InputType = ScriptInputType.ScheduledScript,
            SavedScriptId = savedScript.Id,
            ScriptRunId = scriptRun.Id,
            Shell = ScriptingShell.PSCore,
            ScriptInput = "echo test"
        };

        var scriptResult = (await _dataService.AddScriptResult(dto)).Value!;

        await _dataService.AddScriptResultToScriptRun(scriptResult.ID, scriptRun.Id);

        pendingRuns = await _dataService.GetPendingScriptRuns(_testData.Org1Device1.ID);

        Assert.AreEqual(0, pendingRuns.Count());
    }


    [TestCleanup]
    public void TestCleanup()
    {
        _testData.ClearData();
    }

    [TestInitialize]
    public async Task TestInit()
    {
        _testData = new TestData();
        await _testData.Init();
        _dataService = IoCActivator.ServiceProvider.GetRequiredService<IDataService>();
    }

    [TestMethod]
    public async Task UpdateOrganizationName()
    {
        Assert.AreEqual("Org1", _testData.Org1Admin1.Organization!.OrganizationName);
        await _dataService.UpdateOrganizationName(_testData.Org1Id, "Test Org");
        var updatedOrg = (await _dataService.GetOrganizationById(_testData.Org1Id)).Value;
        Assert.AreEqual("Test Org", updatedOrg!.OrganizationName);
    }

    [TestMethod]
    public async Task UpdateServerAdmins()
    {
        var currentAdmins = _dataService.GetServerAdmins();

        Assert.AreEqual(1, currentAdmins.Count);

        await _dataService.SetIsServerAdmin(_testData.Org1Admin2.Id, true, _testData.Org1Admin1.Id);

        currentAdmins = _dataService.GetServerAdmins();
        Assert.AreEqual(2, currentAdmins.Count);
        Assert.IsTrue(currentAdmins.Contains(_testData.Org1Admin1.UserName!));
        Assert.IsTrue(currentAdmins.Contains(_testData.Org1Admin2.UserName!));

        // Shouldn't be able to change themselves.
        await _dataService.SetIsServerAdmin(_testData.Org1Admin2.Id, false, _testData.Org1Admin2.Id);
        currentAdmins = _dataService.GetServerAdmins();
        Assert.AreEqual(2, currentAdmins.Count);

        // Non-admins shouldn't be able to change admins.
        await _dataService.SetIsServerAdmin(_testData.Org1User1.Id, false, _testData.Org1Admin2.Id);
        currentAdmins = _dataService.GetServerAdmins();
        Assert.AreEqual(2, currentAdmins.Count);

        await _dataService.SetIsServerAdmin(_testData.Org1Admin2.Id, false, _testData.Org1Admin1.Id);
        currentAdmins = _dataService.GetServerAdmins();
        Assert.AreEqual(1, currentAdmins.Count);
        Assert.AreEqual(_testData.Org1Admin1.UserName, currentAdmins[0]);
    }

    [TestMethod]
    public async Task VerifyInitialData()
    {
        Assert.IsNotNull((await _dataService.GetUserByName(_testData.Org1Admin1.UserName!)).Value);
        Assert.IsNotNull((await _dataService.GetUserByName(_testData.Org1Admin2.UserName!)).Value);
        Assert.IsNotNull((await _dataService.GetUserByName(_testData.Org1User1.UserName!)).Value);
        Assert.IsNotNull((await _dataService.GetUserByName(_testData.Org1User2.UserName!)).Value);
        Assert.AreEqual(2, _dataService.GetOrganizationCount());

        var devices1 = _dataService.GetAllDevices(_testData.Org1Id);
        Assert.AreEqual(2, devices1.Length);
        Assert.IsTrue(devices1.Any(x => x.ID == "Org1Device1"));
        Assert.IsTrue(devices1.Any(x => x.ID == "Org1Device2"));

        var devices2 = _dataService.GetAllDevices(_testData.Org2Id);
        Assert.AreEqual(2, devices2.Length);
        Assert.IsTrue(devices2.Any(x => x.ID == "Org2Device1"));
        Assert.IsTrue(devices2.Any(x => x.ID == "Org2Device2"));

        var org1Ids = new string[]
        {
            _testData.Org1Group1.OrganizationID,
            _testData.Org1Group2.OrganizationID,
            _testData.Org1Admin1.OrganizationID,
            _testData.Org1Admin2.OrganizationID,
            _testData.Org1User1.OrganizationID,
            _testData.Org1User2.OrganizationID,
            _testData.Org1Device1.OrganizationID,
            _testData.Org1Device2.OrganizationID
        };

        Assert.IsTrue(org1Ids.All(x => x == _testData.Org1Id));

        var org2Ids = new string[]
{
            _testData.Org2Group1.OrganizationID,
            _testData.Org2Group2.OrganizationID,
            _testData.Org2Admin1.OrganizationID,
            _testData.Org2Admin2.OrganizationID,
            _testData.Org2User1.OrganizationID,
            _testData.Org2User2.OrganizationID,
            _testData.Org2Device1.OrganizationID,
            _testData.Org2Device2.OrganizationID
};

        Assert.IsTrue(org2Ids.All(x => x == _testData.Org2Id));
    }
    [TestMethod]
    public async Task TagCatalog_OnlyCatalogTagsReachDevices()
    {
        // Cadastro vazio e computador com tag antiga: a tag entra sozinha no cadastro.
        using (var db = IoCActivator.ServiceProvider.GetRequiredService<Monitaris.Server.Data.IAppDbFactory>().GetContext())
        {
            var stored = await db.Devices.FindAsync(_testData.Org1Device1.ID);
            stored!.Tags = "Antiga";
            await db.SaveChangesAsync();
        }
        var seeded = await _dataService.GetOrganizationTags(_testData.Org1Id);
        Assert.AreEqual(1, seeded.Count);
        Assert.AreEqual("Antiga", seeded[0].Name);

        var created = await _dataService.SaveOrganizationTag(_testData.Org1Id, new OrganizationTag { Name = "Financeiro", Color = 3 });
        Assert.IsTrue(created.IsSuccess);
        Assert.IsFalse((await _dataService.SaveOrganizationTag(_testData.Org1Id, new OrganizationTag { Name = "financeiro" })).IsSuccess);
        Assert.IsFalse((await _dataService.SaveOrganizationTag(_testData.Org1Id, new OrganizationTag { Name = "Sala's" })).IsSuccess);

        // Só tags do cadastro, com a grafia do cadastro.
        var kept = await _dataService.KeepCatalogTags(_testData.Org1Id, ["financeiro", "Inventada"]);
        CollectionAssert.AreEqual(new[] { "Financeiro" }, kept);

        // Instalação com tags: a inventada é ignorada.
        var dto = _testData.Org1Device1.ToDto();
        dto.EnrollTags = "financeiro, Inventada";
        await _dataService.AddOrUpdateDevice(dto);
        var device = (await _dataService.GetDevice(_testData.Org1Device1.ID)).Value!;
        Assert.AreEqual("Antiga, Financeiro", device.Tags);

        // Renomear troca nos computadores; excluir tira deles.
        var tag = created.Value;
        tag.Name = "Finanças";
        Assert.IsTrue((await _dataService.SaveOrganizationTag(_testData.Org1Id, tag)).IsSuccess);
        device = (await _dataService.GetDevice(_testData.Org1Device1.ID)).Value!;
        Assert.AreEqual("Antiga, Finanças", device.Tags);

        var deleted = await _dataService.DeleteOrganizationTag(_testData.Org1Id, tag.ID);
        Assert.AreEqual(1, deleted.Value);
        device = (await _dataService.GetDevice(_testData.Org1Device1.ID)).Value!;
        Assert.AreEqual("Antiga", device.Tags);

        // Só administradores mudam tags em lote.
        var denied = await _dataService.ChangeDeviceTags(_testData.Org1User1, [_testData.Org1Device1.ID], ["Antiga"], []);
        Assert.IsFalse(denied.IsSuccess);
    }
    [TestMethod]
    public async Task DeleteOrganization_RemovesEverythingOfThatOrganizationOnly()
    {
        var org1Devices = _dataService.GetAllDevices(_testData.Org1Id).Length;
        await _dataService.SaveOrganizationTag(_testData.Org2Id, new OrganizationTag { Name = "Some" });
        Assert.IsTrue(_dataService.GetAllDevices(_testData.Org2Id).Length > 0);

        var result = await _dataService.DeleteOrganization(_testData.Org2Id);
        Assert.IsTrue(result.IsSuccess, result.Reason);

        Assert.AreEqual(0, _dataService.GetAllDevices(_testData.Org2Id).Length);
        Assert.IsFalse((await _dataService.GetOrganizationById(_testData.Org2Id)).IsSuccess);
        Assert.AreEqual(0, (await _dataService.GetOrganizationTags(_testData.Org2Id)).Count);
        Assert.AreEqual(0, (await _dataService.GetAllUsersInOrganization(_testData.Org2Id)).Count());
        Assert.AreEqual(org1Devices, _dataService.GetAllDevices(_testData.Org1Id).Length);
    }

    [TestMethod]
    public async Task CheckUserDeletion_Rules()
    {
        // Ninguém exclui a si mesmo; não administrador não exclui ninguém.
        Assert.IsFalse((await _dataService.CheckUserDeletion(_testData.Org1Id, _testData.Org1Admin1.Id, _testData.Org1Admin1.Id)).IsSuccess);
        Assert.IsFalse((await _dataService.CheckUserDeletion(_testData.Org1Id, _testData.Org1User1.Id, _testData.Org1User2.Id)).IsSuccess);
        Assert.IsTrue((await _dataService.CheckUserDeletion(_testData.Org1Id, _testData.Org1Admin1.Id, _testData.Org1User1.Id)).IsSuccess);
    }
}
