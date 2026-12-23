using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Shared.Models;
using Monitaris.Shared.Utilities;
using System.Collections.Generic;
using System.Linq;

namespace Monitaris.Shared.Tests;

[TestClass]
public class AccountRulesTests
{
    private static List<DeviceLocalUser> Users() =>
    [
        new() { Name = "Administrador", Enabled = false, IsAdmin = true, IsBuiltIn = true },
        new() { Name = "twbrandsit", Enabled = true, IsAdmin = true, PasswordNeverExpires = true },
        new() { Name = "maria", Enabled = true },
    ];

    [TestMethod]
    public void WindowsNames()
    {
        Assert.IsTrue(AccountRules.IsValidWindowsName("suporte.ti", out _));
        Assert.IsFalse(AccountRules.IsValidWindowsName("nome-com-mais-de-vinte-letras", out _));
        Assert.IsFalse(AccountRules.IsValidWindowsName("a/b", out _));
        Assert.IsFalse(AccountRules.IsValidWindowsName("maria@empresa", out _));
        Assert.IsFalse(AccountRules.IsValidWindowsName("...", out _));
        Assert.IsFalse(AccountRules.IsValidWindowsName("", out _));
    }

    [TestMethod]
    public void LinuxNames()
    {
        Assert.IsTrue(AccountRules.IsValidLinuxName("maria.silva", out _));
        Assert.IsFalse(AccountRules.IsValidLinuxName("Maria", out _));
        Assert.IsFalse(AccountRules.IsValidLinuxName("1maria", out _));
        Assert.IsFalse(AccountRules.IsValidLinuxName("maria;rm", out _));
    }

    [TestMethod]
    public void Passwords()
    {
        Assert.IsTrue(AccountRules.IsValidPassword("S3nha!forte", out _));
        Assert.IsFalse(AccountRules.IsValidPassword("", out _));
        Assert.IsFalse(AccountRules.IsValidPassword("a\nb", out _));
        Assert.IsFalse(AccountRules.IsValidPassword(new string('x', 128), out _));
    }

    [TestMethod]
    public void Safety_KeepsOneEnabledAdmin()
    {
        var users = Users();
        StringAssert.Contains(AccountRules.CheckSafety(new DeviceAccountEdit { Operation = AccountOperations.Update, UserName = "twbrandsit", Enabled = false }, users), "único administrador");
        StringAssert.Contains(AccountRules.CheckSafety(new DeviceAccountEdit { Operation = AccountOperations.Update, UserName = "twbrandsit", IsAdmin = false }, users), "único administrador");
        StringAssert.Contains(AccountRules.CheckSafety(new DeviceAccountEdit { Operation = AccountOperations.Delete, UserName = "twbrandsit" }, users), "único administrador");

        users[0].Enabled = true;
        Assert.IsNull(AccountRules.CheckSafety(new DeviceAccountEdit { Operation = AccountOperations.Update, UserName = "twbrandsit", Enabled = false }, users));
    }

    [TestMethod]
    public void Safety_LinuxRootAlwaysThere()
    {
        var users = Users();
        Assert.IsNull(AccountRules.CheckSafety(new DeviceAccountEdit { Operation = AccountOperations.Update, UserName = "twbrandsit", Enabled = false }, users, isWindows: false));
        Assert.IsNull(AccountRules.CheckSafety(new DeviceAccountEdit { Operation = AccountOperations.Update, UserName = "twbrandsit", MustChangePassword = true }, users, isWindows: false));
    }

    [TestMethod]
    public void LinuxParser_SkipsServiceAccountsAndUsesLoginDefs()
    {
        var passwd = "nixbld1:x:30001:30000:Nix build user 1:/var/empty:/sbin/nologin\n" +
                     "ana:x:30033:30033:Ana:/home/ana:/bin/bash\n" +
                     "maria:x:1000:1000:Maria:/home/maria:/bin/bash\n";
        var range = LinuxAccountParser.ReadUidRange("# comentário\nUID_MIN\t\t 1000\nUID_MAX 60000\n");
        Assert.AreEqual((1000, 60000), range);
        var users = LinuxAccountParser.Parse(passwd, "", null, range.Min, range.Max);
        CollectionAssert.AreEqual(new[] { "ana", "maria" }, users.Select(x => x.Name).ToArray());
    }

    [TestMethod]
    public void Safety_Other()
    {
        var users = Users();
        Assert.IsNotNull(AccountRules.CheckSafety(new DeviceAccountEdit { Operation = AccountOperations.Delete, UserName = "Administrador" }, users), "Conta do sistema.");
        Assert.IsNotNull(AccountRules.CheckSafety(new DeviceAccountEdit { Operation = AccountOperations.Create, UserName = "MARIA" }, users), "Já existe.");
        Assert.IsNotNull(AccountRules.CheckSafety(new DeviceAccountEdit { Operation = AccountOperations.Update, UserName = "ninguem" }, users));
        Assert.IsNotNull(AccountRules.CheckSafety(new DeviceAccountEdit { Operation = AccountOperations.Update, UserName = "twbrandsit", MustChangePassword = true }, users), "Nunca expira + trocar no logon.");
        Assert.IsNull(AccountRules.CheckSafety(new DeviceAccountEdit { Operation = AccountOperations.Update, UserName = "twbrandsit", MustChangePassword = true, PasswordNeverExpires = false }, users));
        Assert.IsNull(AccountRules.CheckSafety(new DeviceAccountEdit { Operation = AccountOperations.Delete, UserName = "maria" }, users));
    }

    [TestMethod]
    public void Describe_NeverShowsPassword()
    {
        var text = new DeviceAccountEdit { Operation = AccountOperations.SetPassword, UserName = "maria", Password = "Segredo123!" }.Describe();
        Assert.IsFalse(text.Contains("Segredo123!"));
        StringAssert.Contains(text, "(oculta)");
    }

    [TestMethod]
    public void LinuxParser_ReadsPeopleAndFlags()
    {
        var passwd = "root:x:0:0:root:/root:/bin/bash\n" +
                     "daemon:x:1:1:daemon:/usr/sbin:/usr/sbin/nologin\n" +
                     "maria:x:1000:1000:Maria Silva,,,:/home/maria:/bin/bash\n" +
                     "joao:x:1001:1001::/home/joao:/bin/bash\n" +
                     "nobody:x:65534:65534:nobody:/nonexistent:/usr/sbin/nologin\n";
        var group = "root:x:0:\nsudo:x:27:maria\nmaria:x:1000:\njoao:x:1001:\n";
        var shadow = "root:*:19000:0:99999:7:::\n" +
                     "maria:$y$hash:20000:0:99999:7:::\n" +
                     "joao:!$y$hash:0:0:90:7:::\n";

        var users = LinuxAccountParser.Parse(passwd, group, shadow);

        CollectionAssert.AreEqual(new[] { "joao", "maria", "root" }, users.Select(x => x.Name).ToArray());
        var maria = users.Single(x => x.Name == "maria");
        Assert.AreEqual("Maria Silva", maria.FullName);
        Assert.IsTrue(maria.IsAdmin);
        Assert.IsTrue(maria.Enabled);
        Assert.IsTrue(maria.PasswordNeverExpires);
        var joao = users.Single(x => x.Name == "joao");
        Assert.IsFalse(joao.Enabled);
        Assert.IsTrue(joao.MustChangePassword);
        Assert.IsFalse(joao.PasswordNeverExpires);
        Assert.IsTrue(users.Single(x => x.Name == "root").IsBuiltIn);
    }

    [TestMethod]
    public void LinuxParser_Loginctl()
    {
        var output = "     2 1000 maria seat0 tty2\n   c5 1001 joao\n     7 1001 joao       pts/1\n";
        var sessions = LinuxAccountParser.ParseLoginctl(output);
        Assert.AreEqual(2, sessions.Count);
        Assert.IsTrue(sessions[0].IsConsole);
        Assert.AreEqual("tty2", sessions[0].Station);
        Assert.AreEqual("pts/1", sessions[1].Station);
    }
}
