using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;
using Monitaris.Agent.Services.SystemTools;
using Monitaris.Shared.Models;
using System.Security.Principal;

namespace Monitaris.Windows.Tests;

/// <summary>
/// Ferramentas do agente que mexem no Windows de verdade. Cada teste cria o que precisa com nome aleatório
/// e apaga no fim. As máquinas do GitHub rodam como administrador; sem isso, os testes ficam inconclusivos.
/// </summary>
[TestClass]
public class SystemToolsTests
{
    public TestContext TestContext { get; set; } = null!;

    private static bool IsAdmin => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    [TestMethod]
    public void Registry_CreateEditRenameDelete()
    {
        RequireAdmin();
        var name = "MonitarisTest-" + Guid.NewGuid().ToString("N")[..8];
        var renamed = name + "-b";
        const string parent = @"HKLM\SOFTWARE";
        var keyPath = $@"HKEY_LOCAL_MACHINE\SOFTWARE\{name}";
        try
        {
            AssertOk(RegistryManager.Edit(new DeviceRegistryEdit { Operation = RegistryOperations.CreateKey, KeyPath = parent, Name = name }));
            AssertOk(RegistryManager.Edit(new DeviceRegistryEdit
            {
                Operation = RegistryOperations.SetValue,
                KeyPath = keyPath,
                Name = "Contador",
                Kind = RegistryValueKinds.DWord,
                Data = "42"
            }));
            AssertOk(RegistryManager.Edit(new DeviceRegistryEdit
            {
                Operation = RegistryOperations.SetValue,
                KeyPath = keyPath,
                Name = "Texto",
                Kind = RegistryValueKinds.String,
                Data = "olá"
            }));

            var listing = RegistryManager.List(keyPath);
            Assert.IsNull(listing.Error, listing.Error);
            Assert.AreEqual("42", listing.Values.Single(x => x.Name == "Contador").Data.Split(' ')[0]);
            Assert.AreEqual("olá", listing.Values.Single(x => x.Name == "Texto").Data);

            AssertOk(RegistryManager.Edit(new DeviceRegistryEdit
            {
                Operation = RegistryOperations.RenameValue,
                KeyPath = keyPath,
                Name = "Texto",
                NewName = "Texto2"
            }));
            AssertOk(RegistryManager.Edit(new DeviceRegistryEdit { Operation = RegistryOperations.RenameKey, KeyPath = keyPath, NewName = renamed }));

            using (var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\{renamed}"))
            {
                Assert.IsNotNull(key, "A chave não foi renomeada.");
                Assert.AreEqual("olá", key.GetValue("Texto2"));
                Assert.AreEqual(42, key.GetValue("Contador"));
            }

            var export = RegistryManager.Export($@"HKEY_LOCAL_MACHINE\SOFTWARE\{renamed}");
            Assert.IsNull(export.Error, export.Error);
            StringAssert.Contains(export.Content, "Texto2");

            AssertOk(RegistryManager.Edit(new DeviceRegistryEdit { Operation = RegistryOperations.DeleteKey, KeyPath = $@"HKEY_LOCAL_MACHINE\SOFTWARE\{renamed}" }));
            using var deleted = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\{renamed}");
            Assert.IsNull(deleted, "A chave não foi apagada.");
        }
        finally
        {
            Registry.LocalMachine.DeleteSubKeyTree($@"SOFTWARE\{name}", false);
            Registry.LocalMachine.DeleteSubKeyTree($@"SOFTWARE\{renamed}", false);
        }
    }

    [TestMethod]
    public void Registry_RefusesCurrentUserAndProtectedKeys()
    {
        var listing = RegistryManager.List(@"HKCU\Software");
        Assert.IsNotNull(listing.Error);

        var result = RegistryManager.Edit(new DeviceRegistryEdit
        {
            Operation = RegistryOperations.DeleteKey,
            KeyPath = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services"
        });
        Assert.IsFalse(result.Success, "Chave essencial do Windows não pode ser apagada.");
    }

    [TestMethod]
    public void Accounts_CreateUpdateDelete()
    {
        RequireAdmin();
        var info = AccountManager.GetInfo();
        Assert.IsNull(info.Error, info.Error);
        Assert.IsTrue(info.Users.Count > 0, "Nenhuma conta local listada.");
        TestContext.WriteLine($"Grupo de administradores: {info.AdminGroupName}; contas: {info.Users.Count}");

        var user = "rmt" + Guid.NewGuid().ToString("N")[..8];
        var password = "Rm!" + Guid.NewGuid().ToString("N")[..12] + "Aa9";
        try
        {
            AssertOk(AccountManager.Edit(new DeviceAccountEdit
            {
                Operation = AccountOperations.Create,
                UserName = user,
                FullName = "Teste Monitaris",
                Password = password,
                IsAdmin = false
            }));

            var created = AccountManager.GetInfo().Users.SingleOrDefault(x => x.Name.Equals(user, StringComparison.OrdinalIgnoreCase));
            Assert.IsNotNull(created, "A conta criada não aparece na lista.");
            Assert.IsFalse(created.IsAdmin);

            AssertOk(AccountManager.Edit(new DeviceAccountEdit { Operation = AccountOperations.Update, UserName = user, IsAdmin = true, Enabled = false }));
            var updated = AccountManager.GetInfo().Users.Single(x => x.Name.Equals(user, StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue(updated.IsAdmin, "Não entrou no grupo de administradores.");
            Assert.IsFalse(updated.Enabled, "Não foi desativada.");

            AssertOk(AccountManager.Edit(new DeviceAccountEdit { Operation = AccountOperations.Delete, UserName = user }));
            Assert.IsFalse(AccountManager.GetInfo().Users.Any(x => x.Name.Equals(user, StringComparison.OrdinalIgnoreCase)), "A conta não foi apagada.");
        }
        finally
        {
            AccountManager.Edit(new DeviceAccountEdit { Operation = AccountOperations.Delete, UserName = user });
        }
    }

    [TestMethod]
    public void Compliance_CollectsChecks()
    {
        var report = ComplianceManager.Collect(includeRecoveryKeys: false);
        foreach (var check in report.Checks)
        {
            TestContext.WriteLine($"{check.Key}: {check.Status} — {check.Detail}");
        }
        Assert.IsNull(report.Error, report.Error);
        Assert.IsTrue(report.Checks.Count >= 4, "Poucos itens de conformidade.");
        Assert.IsTrue(report.Checks.Any(x => x.Status != ComplianceStatuses.Unknown), "Nenhum item com dados.");
        Assert.IsTrue(report.Score is >= 0 and <= 100);
        Assert.IsTrue(report.Volumes.All(x => x.RecoveryKeys.All(k => k.Password is null)), "Senha de recuperação veio sem ser pedida.");
    }

    [TestMethod]
    public async Task Wipe_EmptiesFolderWithoutFollowingLinks()
    {
        var root = Path.Combine(Path.GetTempPath(), "rmt-wipe-" + Guid.NewGuid().ToString("N")[..8]);
        var target = Path.Combine(root, "apagar");
        var outside = Path.Combine(root, "fora");
        Directory.CreateDirectory(Path.Combine(target, "sub"));
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(target, "a.txt"), "a");
        File.WriteAllText(Path.Combine(target, "sub", "b.txt"), "b");
        var readOnly = Path.Combine(target, "c.txt");
        File.WriteAllText(readOnly, "c");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        File.WriteAllText(Path.Combine(outside, "fica.txt"), "não apagar");

        var linked = false;
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(target, "link"), outside);
            linked = true;
        }
        catch (Exception ex)
        {
            TestContext.WriteLine("Sem link simbólico neste Windows: " + ex.Message);
        }

        try
        {
            var result = await WipeManager.Run(new RemoteWipeRequest { RequestId = "t", Mode = WipeModes.Folders, Paths = [target] });
            foreach (var line in result.Details)
            {
                TestContext.WriteLine(line);
            }
            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual(3, result.FilesDeleted, result.Message);
            Assert.IsTrue(Directory.Exists(target), "A pasta escolhida fica (vazia).");
            Assert.AreEqual(0, Directory.EnumerateFileSystemEntries(target).Count(), "Sobrou coisa na pasta.");
            Assert.IsTrue(File.Exists(Path.Combine(outside, "fica.txt")), linked
                ? "O link foi seguido e apagou arquivo de fora!"
                : "Arquivo de fora sumiu.");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                Directory.Delete(root, true);
            }
        }
    }

    [TestMethod]
    public async Task Wipe_RefusesSystemFolders()
    {
        var result = await WipeManager.Run(new RemoteWipeRequest { RequestId = "t", Mode = WipeModes.Folders, Paths = [@"C:\Windows"] });
        Assert.IsFalse(result.Success);
        Assert.AreEqual(0, result.FilesDeleted);
    }

    [TestMethod]
    public void LegacyTermsCleanup_RemovesStateWithoutTouchingNotice()
    {
        RequireAdmin();
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Monitaris");
        var state = Path.Combine(folder, "terms.json");
        if (File.Exists(state))
        {
            Assert.Inconclusive("Já existe um estado do termo nesta máquina.");
        }

        const string noticeKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
        string? Caption()
        {
            using var key = Registry.LocalMachine.OpenSubKey(noticeKey);
            return key?.GetValue("legalnoticecaption") as string;
        }
        var before = Caption();

        Directory.CreateDirectory(folder);
        File.WriteAllText(state, """{"Enabled":false}""");
        LegacyTermsCleanup.Run();

        Assert.IsFalse(File.Exists(state), "O estado antigo do termo não foi apagado.");
        Assert.AreEqual(before, Caption(), "Com o termo desligado, o aviso do Windows não pode mudar.");
    }

    private static void RequireAdmin()
    {
        if (!IsAdmin)
        {
            Assert.Inconclusive("Precisa rodar como administrador.");
        }
    }

    private static void AssertOk(DeviceCommandResult result) => Assert.IsTrue(result.Success, result.Message);
}
