using Monitaris.Shared.Entities;

namespace Monitaris.Shared.Tests;

[TestClass]
public class DeviceTests
{
    [TestMethod]
    public void ApplyAgentState_CopiesAgentFields_KeepsPanelEdits()
    {
        var shown = new Device
        {
            ID = "d1",
            OrganizationID = "org",
            Alias = "Editado no painel",
            Notes = "Observação em edição",
            IsOnline = false,
            CpuUtilization = 0.1
        };
        var fromAgent = new Device
        {
            ID = "d1",
            OrganizationID = "org",
            Alias = "Antigo",
            Notes = null,
            IsOnline = true,
            CpuUtilization = 0.9,
            CurrentUser = "maria"
        };

        shown.ApplyAgentState(fromAgent);

        Assert.IsTrue(shown.IsOnline);
        Assert.AreEqual(0.9, shown.CpuUtilization);
        Assert.AreEqual("maria", shown.CurrentUser);
        Assert.AreEqual("Editado no painel", shown.Alias);
        Assert.AreEqual("Observação em edição", shown.Notes);
    }
}
