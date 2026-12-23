using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Shared.Models;
using System;
using System.Linq;

namespace Monitaris.Shared.Tests;

[TestClass]
public class RegistryRulesTests
{
    [TestMethod]
    [DataRow(@"HKLM\Software\Microsoft", @"HKEY_LOCAL_MACHINE\Software\Microsoft")]
    [DataRow(@"Computador\HKEY_LOCAL_MACHINE\SOFTWARE\", @"HKEY_LOCAL_MACHINE\SOFTWARE")]
    [DataRow(@"Computer\HKEY_USERS\.DEFAULT", @"HKEY_USERS\.DEFAULT")]
    [DataRow(@"  ""hkcr\.txt""  ", @"HKEY_CLASSES_ROOT\.txt")]
    [DataRow(@"HKLM//SYSTEM\\Setup", @"HKEY_LOCAL_MACHINE\SYSTEM\Setup")]
    [DataRow("", "")]
    [DataRow("Computador", "")]
    public void TryNormalize_AcceptsShortAndRegeditPaths(string input, string expected)
    {
        Assert.IsTrue(RegistryRules.TryNormalize(input, out var normalized, out var error), error);
        Assert.AreEqual(expected, normalized);
    }

    [TestMethod]
    public void TryNormalize_RefusesUnknownRootAndCurrentUser()
    {
        Assert.IsFalse(RegistryRules.TryNormalize(@"C:\Windows", out _, out var error));
        StringAssert.Contains(error, "raiz");
        Assert.IsFalse(RegistryRules.TryNormalize(@"HKCU\Software", out _, out error));
        StringAssert.Contains(error, "HKEY_USERS");
    }

    [TestMethod]
    public void ParentAndBreadcrumbs()
    {
        Assert.AreEqual(@"HKEY_LOCAL_MACHINE\SOFTWARE", RegistryRules.Parent(@"HKEY_LOCAL_MACHINE\SOFTWARE\X"));
        Assert.AreEqual("", RegistryRules.Parent("HKEY_LOCAL_MACHINE"));
        Assert.IsNull(RegistryRules.Parent(""));

        var crumbs = RegistryRules.Breadcrumbs(@"HKEY_LOCAL_MACHINE\SOFTWARE");
        CollectionAssert.AreEqual(new[] { "Computador", "HKEY_LOCAL_MACHINE", "SOFTWARE" }, crumbs.Select(x => x.Name).ToArray());
        Assert.AreEqual(@"HKEY_LOCAL_MACHINE\SOFTWARE", crumbs[^1].Path);
    }

    [TestMethod]
    [DataRow("", true)]
    [DataRow("HKEY_LOCAL_MACHINE", true)]
    [DataRow(@"HKEY_LOCAL_MACHINE\SOFTWARE", true)]
    [DataRow(@"HKEY_LOCAL_MACHINE\software\microsoft", true)]
    [DataRow(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services", true)]
    [DataRow(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", false)]
    [DataRow(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Spooler", false)]
    [DataRow(@"HKEY_USERS\S-1-5-21-1\Software\App", false)]
    public void IsProtectedKey(string path, bool expected)
    {
        Assert.AreEqual(expected, RegistryRules.IsProtectedKey(path));
    }

    [TestMethod]
    public void IsValidKeyName()
    {
        Assert.IsTrue(RegistryRules.IsValidKeyName("Contoso App", out _));
        Assert.IsFalse(RegistryRules.IsValidKeyName(" ", out _));
        Assert.IsFalse(RegistryRules.IsValidKeyName(@"a\b", out _));
        Assert.IsFalse(RegistryRules.IsValidKeyName(new string('x', 256), out _));
    }

    [TestMethod]
    public void TryParseData_Numbers()
    {
        Assert.IsTrue(RegistryRules.TryParseData(RegistryValueKinds.DWord, "10", out var value, out _));
        Assert.AreEqual(10, value);
        Assert.IsTrue(RegistryRules.TryParseData(RegistryValueKinds.DWord, "0xFFFFFFFF", out value, out _));
        Assert.AreEqual(-1, value, "DWORD grava como int com os mesmos bits.");
        Assert.IsFalse(RegistryRules.TryParseData(RegistryValueKinds.DWord, "4294967296", out _, out _));
        Assert.IsFalse(RegistryRules.TryParseData(RegistryValueKinds.DWord, "-1", out _, out _));
        Assert.IsFalse(RegistryRules.TryParseData(RegistryValueKinds.DWord, "abc", out _, out _));

        Assert.IsTrue(RegistryRules.TryParseData(RegistryValueKinds.QWord, "0x10", out value, out _));
        Assert.AreEqual(16L, value);
    }

    [TestMethod]
    public void TryParseData_BinaryAndMultiString()
    {
        Assert.IsTrue(RegistryRules.TryParseData(RegistryValueKinds.Binary, "01 0a,FF", out var value, out _));
        CollectionAssert.AreEqual(new byte[] { 1, 10, 255 }, (byte[])value);
        Assert.IsFalse(RegistryRules.TryParseData(RegistryValueKinds.Binary, "0", out _, out _));
        Assert.IsFalse(RegistryRules.TryParseData(RegistryValueKinds.Binary, "zz", out _, out _));

        Assert.IsTrue(RegistryRules.TryParseData(RegistryValueKinds.MultiString, "a\r\n\nb", out value, out _));
        CollectionAssert.AreEqual(new[] { "a", "b" }, (string[])value);

        Assert.IsFalse(RegistryRules.TryParseData(RegistryValueKinds.None, "", out _, out _));
    }

    [TestMethod]
    public void FormatData_AndDisplayNumber()
    {
        Assert.AreEqual("4294967295", RegistryRules.FormatData(RegistryValueKinds.DWord, -1));
        Assert.AreEqual("01 0A", RegistryRules.FormatData(RegistryValueKinds.Binary, new byte[] { 1, 10 }));
        Assert.AreEqual("a\nb", RegistryRules.FormatData(RegistryValueKinds.MultiString, new[] { "a", "b" }));
        Assert.AreEqual("0x0000000a (10)", RegistryRules.DisplayNumber(RegistryValueKinds.DWord, "10"));
        Assert.AreEqual("0x0000000000000010 (16)", RegistryRules.DisplayNumber(RegistryValueKinds.QWord, "16"));
    }

    [TestMethod]
    public void RegFileWriter_MatchesRegeditFormat()
    {
        var writer = new RegFileWriter();
        writer.Key(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso");
        writer.Value("", RegistryValueKinds.String, @"C:\Program Files\Contoso ""x""");
        writer.Value("Count", RegistryValueKinds.DWord, 10);
        writer.Value("Big", RegistryValueKinds.QWord, 1L);
        writer.Value("Path", RegistryValueKinds.ExpandString, "%A%");
        writer.Value("List", RegistryValueKinds.MultiString, new[] { "a", "b" });
        writer.Value("Bin", RegistryValueKinds.Binary, new byte[] { 0xAB, 0x01 });

        var lines = writer.ToString().Split("\r\n");

        Assert.AreEqual("Windows Registry Editor Version 5.00", lines[0]);
        Assert.AreEqual("", lines[1]);
        Assert.AreEqual(@"[HKEY_LOCAL_MACHINE\SOFTWARE\Contoso]", lines[2]);
        Assert.AreEqual(@"@=""C:\\Program Files\\Contoso \""x\""""", lines[3]);
        Assert.AreEqual(@"""Count""=dword:0000000a", lines[4]);
        Assert.AreEqual(@"""Big""=hex(b):01,00,00,00,00,00,00,00", lines[5]);
        Assert.AreEqual(@"""Path""=hex(2):25,00,41,00,25,00,00,00", lines[6]);
        Assert.AreEqual(@"""List""=hex(7):61,00,00,00,62,00,00,00,00,00", lines[7]);
        Assert.AreEqual(@"""Bin""=hex:ab,01", lines[8]);
    }
}
