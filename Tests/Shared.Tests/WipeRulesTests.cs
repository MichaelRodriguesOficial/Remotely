using Monitaris.Shared.Models;

namespace Monitaris.Shared.Tests;

[TestClass]
public class WipeRulesTests
{
    [TestMethod]
    public void PathError_RefusesSystemFolders()
    {
        Assert.IsNull(WipeRules.PathError(@"D:\Empresa", true));
        Assert.IsNull(WipeRules.PathError(@"C:\Users\ana\Documents", true));
        Assert.IsNotNull(WipeRules.PathError(@"C:\", true));
        Assert.IsNotNull(WipeRules.PathError(@"D:\", true));
        Assert.IsNotNull(WipeRules.PathError(@"C:\Windows\System32", true));
        Assert.IsNotNull(WipeRules.PathError(@"c:\program files (x86)\app", true));
        Assert.IsNotNull(WipeRules.PathError(@"C:\Users", true));
        Assert.IsNotNull(WipeRules.PathError(@"Empresa", true));
        Assert.IsNotNull(WipeRules.PathError(@"D:\Empresa\..\..", true));
        Assert.IsNotNull(WipeRules.PathError(@"D:\*", true));

        Assert.IsNull(WipeRules.PathError("/srv/empresa", false));
        Assert.IsNull(WipeRules.PathError("/home/ana/Documentos", false));
        Assert.IsNotNull(WipeRules.PathError("/", false));
        Assert.IsNotNull(WipeRules.PathError("/home", false));
        Assert.IsNotNull(WipeRules.PathError("/etc/ssh", false));
        Assert.IsNotNull(WipeRules.PathError("/usr", false));
        Assert.IsNotNull(WipeRules.PathError("srv/empresa", false));
    }

    [TestMethod]
    public void Validate_NeedsSomethingAndFactoryResetIsWindowsOnly()
    {
        Assert.IsNotNull(WipeRules.Validate(new RemoteWipeRequest { Mode = WipeModes.Folders }, true));
        Assert.IsNull(WipeRules.Validate(new RemoteWipeRequest { Mode = WipeModes.Folders, BrowserData = true }, false));
        Assert.IsNull(WipeRules.Validate(new RemoteWipeRequest { Mode = WipeModes.FactoryReset }, true));
        Assert.IsNotNull(WipeRules.Validate(new RemoteWipeRequest { Mode = WipeModes.FactoryReset }, false));
        Assert.IsNotNull(WipeRules.Validate(new RemoteWipeRequest { Mode = WipeModes.Folders, Paths = [@"C:\Windows"] }, true));
        Assert.IsNotNull(WipeRules.Validate(new RemoteWipeRequest { Mode = "outro" }, true));
    }

    [TestMethod]
    public void Describe_And_SplitPaths()
    {
        var text = WipeRules.Describe(new RemoteWipeRequest { Mode = WipeModes.Folders, UserFiles = true, Paths = [@"D:\Empresa"] });
        StringAssert.Contains(text, "arquivos dos usuários");
        StringAssert.Contains(text, @"D:\Empresa");
        StringAssert.Contains(WipeRules.Describe(new RemoteWipeRequest { Mode = WipeModes.FactoryReset }), "de fábrica");
        CollectionAssert.AreEqual(new[] { @"D:\A", @"D:\B" }, WipeRules.SplitPaths(" D:\\A \r\n\r\nD:\\B;d:\\a"));
    }
}
