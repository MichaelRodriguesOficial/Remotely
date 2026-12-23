using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Shared.Models.Diagnostics;

namespace Monitaris.Shared.Tests;

[TestClass]
public class DiagnosticRepairTargetTests
{
    [TestMethod]
    public void StartupItemRef_RoundTrips_AndRejectsBadInput()
    {
        var item = new StartupItemRef(StartupItemRef.UserRun, "S-1-5-21-1111111111-2222222222-3333333333-1001", "OneDrive (Pessoal)");
        Assert.IsTrue(StartupItemRef.TryDecode(item.Encode(), out var decoded));
        Assert.AreEqual(item, decoded);

        var folder = new StartupItemRef(StartupItemRef.CommonFolder, null, "Atalho.lnk");
        Assert.IsTrue(StartupItemRef.TryDecode(folder.Encode(), out _));

        // Caminho na pasta, local desconhecido, SID faltando ou texto que não é base64url.
        Assert.IsFalse(StartupItemRef.TryDecode(new StartupItemRef(StartupItemRef.CommonFolder, null, @"..\..\x.lnk").Encode(), out _));
        Assert.IsFalse(StartupItemRef.TryDecode(new StartupItemRef("hklm-services", null, "x").Encode(), out _));
        Assert.IsFalse(StartupItemRef.TryDecode(new StartupItemRef(StartupItemRef.UserRun, null, "x").Encode(), out _));
        Assert.IsFalse(StartupItemRef.TryDecode("não é base64!", out _));
    }

    [TestMethod]
    public void PackageTarget_AcceptsWingetIds_AndAll()
    {
        var repair = DiagnosticRepairs.Get(DiagnosticRepairs.ProgramsUpdate)!;
        Assert.AreEqual("Notepad++.Notepad++", DiagnosticRepairs.NormalizeTarget(repair, "Notepad++.Notepad++"));
        Assert.AreEqual(DiagnosticRepairs.AllPackages, DiagnosticRepairs.NormalizeTarget(repair, "ALL"));
        Assert.IsNull(DiagnosticRepairs.NormalizeTarget(repair, "x & calc.exe"));
        Assert.IsNull(DiagnosticRepairs.NormalizeTarget(repair, "--source msstore"));
        Assert.AreEqual("todos", DiagnosticRepairs.DescribeTarget(repair, DiagnosticRepairs.AllPackages));
    }

    [TestMethod]
    public void QuickTests_LeaveOutHeavyAndSlow()
    {
        Assert.IsTrue(DiagnosticTests.Quick.Any(x => x.Id == DiagnosticTests.Health));
        Assert.IsFalse(DiagnosticTests.Quick.Any(x => x.Heavy || x.Id is DiagnosticTests.Software or DiagnosticTests.Drivers));
    }
}
