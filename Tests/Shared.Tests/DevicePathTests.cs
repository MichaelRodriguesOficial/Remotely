using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Shared.Protocol;
using Monitaris.Shared.Utilities;
using System.Linq;

namespace Monitaris.Shared.Tests;

[TestClass]
public class DevicePathTests
{
    [TestMethod]
    public void Breadcrumbs_Windows()
    {
        var crumbs = DevicePath.Breadcrumbs(@"c:\Users\ana\Downloads");

        CollectionAssert.AreEqual(new[] { "C:", "Users", "ana", "Downloads" }, crumbs.Select(x => x.Name).ToArray());
        CollectionAssert.AreEqual(
            new[] { @"C:\", @"C:\Users", @"C:\Users\ana", @"C:\Users\ana\Downloads" },
            crumbs.Select(x => x.Path).ToArray());
    }

    [TestMethod]
    public void Breadcrumbs_WindowsDriveRoot()
    {
        var crumbs = DevicePath.Breadcrumbs(@"D:\");

        Assert.AreEqual(1, crumbs.Count);
        Assert.AreEqual(@"D:\", crumbs[0].Path);
    }

    [TestMethod]
    public void Breadcrumbs_Unc()
    {
        var crumbs = DevicePath.Breadcrumbs(@"\\srv\share\pasta");

        CollectionAssert.AreEqual(new[] { @"\\srv\share", "pasta" }, crumbs.Select(x => x.Name).ToArray());
        Assert.AreEqual(@"\\srv\share\pasta", crumbs[1].Path);
    }

    [TestMethod]
    public void Breadcrumbs_Linux()
    {
        var crumbs = DevicePath.Breadcrumbs("/home/ana/");

        CollectionAssert.AreEqual(new[] { "/", "home", "ana" }, crumbs.Select(x => x.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "/", "/home", "/home/ana" }, crumbs.Select(x => x.Path).ToArray());
    }

    [TestMethod]
    public void Breadcrumbs_Empty()
    {
        Assert.AreEqual(0, DevicePath.Breadcrumbs("").Count);
        Assert.AreEqual(0, DevicePath.Breadcrumbs(null).Count);
    }

    [TestMethod]
    public void Icon_ByExtension()
    {
        Assert.AreEqual("fa-solid fa-folder", DevicePath.Icon("x.pdf", isDirectory: true));
        Assert.AreEqual("fa-regular fa-file-pdf", DevicePath.Icon("Nota.PDF", isDirectory: false));
        Assert.AreEqual("fa-regular fa-file", DevicePath.Icon(".bashrc", isDirectory: false));
    }

    [TestMethod]
    [DataRow("relatorio.pdf", true)]
    [DataRow("Nova pasta", true)]
    [DataRow("", false)]
    [DataRow("   ", false)]
    [DataRow("..", false)]
    [DataRow("a/b", false)]
    [DataRow(@"a\b", false)]
    [DataRow("a:b", false)]
    [DataRow("a*b", false)]
    [DataRow("a?b", false)]
    [DataRow("a|b", false)]
    public void IsValidName(string name, bool expected)
    {
        Assert.AreEqual(expected, FileManagerLimits.IsValidName(name, out var error));
        Assert.AreEqual(expected, string.IsNullOrEmpty(error));
    }
}
