using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Server.Services;
using Monitaris.Shared.Entities;

namespace Monitaris.Server.Tests;

[TestClass]
public class DeviceSearchTests
{
    private static Device NewDevice() => new()
    {
        ID = "d1",
        OrganizationID = "org",
        DeviceName = "PC-FINANCEIRO",
        Location = "Recepção",
        SerialNumber = "SN-12345",
        Notes = "Trocar teclado"
    };

    [TestMethod]
    [DataRow("financeiro")]
    [DataRow("recepcao")]
    [DataRow("RECEPÇÃO")]
    [DataRow("sn-123")]
    [DataRow("teclado")]
    public void Matches_FindsAnyDeviceField_IgnoringCaseAndAccents(string term)
    {
        Assert.IsTrue(DeviceSearch.Matches(NewDevice(), term));
    }

    [TestMethod]
    public void Matches_ChecksExtraValues()
    {
        Assert.IsFalse(DeviceSearch.Matches(NewDevice(), "vendas"));
        Assert.IsTrue(DeviceSearch.Matches(NewDevice(), "vendas", ["Grupo Vendas"]));
    }

    [TestMethod]
    public void Matches_BlankTermMatchesEverything()
    {
        var device = new Device { ID = "d2", OrganizationID = "org", DeviceName = "PC01" };
        Assert.IsTrue(DeviceSearch.Matches(device, ""));
        Assert.IsTrue(DeviceSearch.Matches(device, "   "));
    }

    [TestMethod]
    public void Matches_IgnoresSurroundingSpaces()
    {
        Assert.IsTrue(DeviceSearch.Matches(NewDevice(), "  financeiro "));
    }
}
