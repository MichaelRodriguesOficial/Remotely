using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Shared.Enums;
using Monitaris.Shared.Models.Deploy;
using System;
using System.Linq;

namespace Monitaris.Shared.Tests;

[TestClass]
public class DeployRulesTests
{
    [TestMethod]
    public void ParseSuccessCodes()
    {
        CollectionAssert.AreEquivalent(new[] { 0 }, DeployRules.ParseSuccessCodes(null)!.ToArray());
        CollectionAssert.AreEquivalent(new[] { 0, 3010 }, DeployRules.ParseSuccessCodes("0, 3010")!.ToArray());
        CollectionAssert.AreEquivalent(DeployRules.MsiSuccessCodes, DeployRules.ParseSuccessCodes("", DeployRules.MsiSuccessCodes)!.ToArray());
        Assert.IsNull(DeployRules.ParseSuccessCodes("0, abc"));
    }

    [TestMethod]
    [DataRow("1.10.2", "1.9", 1)]
    [DataRow("1.9", "1.10.2", -1)]
    [DataRow("2.0", "2.0.0", 0)]
    [DataRow("124.0.6367.91", "124.0.6367.91", 0)]
    [DataRow("10.0-beta", "10.0-alpha", 1)]
    public void CompareVersions(string left, string right, int expectedSign)
    {
        Assert.AreEqual(expectedSign, Math.Sign(DeployRules.CompareVersions(left, right)));
    }

    [TestMethod]
    public void HasSoftware()
    {
        (string, string?)[] installed = [("Google Chrome", "124.0.6367.91"), ("7-Zip 23.01 (x64)", "23.01")];

        Assert.IsTrue(DeployRules.HasSoftware(installed, "chrome", null));
        Assert.IsTrue(DeployRules.HasSoftware(installed, "Chrome", "120"));
        Assert.IsFalse(DeployRules.HasSoftware(installed, "Chrome", "125"));
        Assert.IsFalse(DeployRules.HasSoftware(installed, "Firefox", null));
        Assert.IsFalse(DeployRules.HasSoftware(installed, "", null));
    }

    [TestMethod]
    public void EvaluateCommand()
    {
        var codes = DeployRules.ParseSuccessCodes("0,3010")!;
        Assert.IsTrue(DeployRules.EvaluateCommand(3010, "ok", codes, null, null).Success);
        Assert.IsFalse(DeployRules.EvaluateCommand(1, "ok", codes, null, null).Success);
        Assert.IsTrue(DeployRules.EvaluateCommand(0, "Instalado com SUCESSO", codes, "sucesso", null).Success);
        Assert.IsFalse(DeployRules.EvaluateCommand(0, "falhou", codes, "sucesso", null).Success);
        Assert.IsFalse(DeployRules.EvaluateCommand(0, "Error: x", codes, null, "error").Success);
    }

    [TestMethod]
    [DataRow("10:00", null, null, true)]
    [DataRow("10:00", "08:00", "18:00", true)]
    [DataRow("19:00", "08:00", "18:00", false)]
    [DataRow("23:30", "22:00", "06:00", true)]
    [DataRow("03:00", "22:00", "06:00", true)]
    [DataRow("12:00", "22:00", "06:00", false)]
    [DataRow("12:00", "xx", "06:00", true)]
    public void IsInWindow(string now, string? start, string? end, bool expected)
    {
        Assert.AreEqual(expected, DeployRules.IsInWindow(TimeSpan.Parse(now), start, end));
    }

    [TestMethod]
    public void ExpandPath()
    {
        Assert.AreEqual(@"C:\Temp\pkg\setup.exe", DeployRules.ExpandPath(@"{pacote}\setup.exe", @"C:\Temp\pkg"));
        Assert.AreEqual("/opt/app", DeployRules.ExpandPath(" /opt/app ", "/tmp/pkg"));
    }

    [TestMethod]
    public void PlatformMatches()
    {
        Assert.IsTrue(DeployPlatforms.Matches(DeployPlatforms.Windows, "Windows 11"));
        Assert.IsFalse(DeployPlatforms.Matches(DeployPlatforms.Windows, "Linux"));
        Assert.IsTrue(DeployPlatforms.Matches(DeployPlatforms.Any, "Linux"));
    }

    [TestMethod]
    public void Validate_GoodPackage_HasNoErrors()
    {
        var definition = new DeployDefinition
        {
            Files = [new() { Name = "app.msi", Source = DeployFileSources.Upload, FileId = "1", Sha256 = new string('a', 64) }],
            Install = new DeployPhase
            {
                Checks = [new() { Type = DeployCheckTypes.SoftwareMissing, Name = "App", OnFail = DeployCheckFailBehaviors.Skip }],
                Actions = [new() { Type = DeployActionTypes.Msi, File = "app.msi" }]
            }
        };

        CollectionAssert.AreEqual(Array.Empty<string>(), DeployRules.Validate("App", DeployPlatforms.Windows, definition).ToArray());
    }

    [TestMethod]
    public void Validate_FindsProblems()
    {
        var definition = new DeployDefinition
        {
            Files = [new() { Name = "a/b.exe", Source = DeployFileSources.Url, Url = "ftp://x" }],
            Install = new DeployPhase
            {
                Checks = [new() { Type = DeployCheckTypes.RegistryKeyExists, Path = @"HKLM\SOFTWARE\X" }],
                Actions =
                [
                    new() { Type = DeployActionTypes.Reboot },
                    new() { Type = DeployActionTypes.Command, Shell = ScriptingShell.CMD, Script = "echo" },
                    new() { Type = DeployActionTypes.Msi, File = "nao-existe.msi", SuccessCodes = "x" },
                ]
            }
        };

        var errors = DeployRules.Validate("", DeployPlatforms.Linux, definition);

        Assert.IsTrue(errors.Any(x => x.Contains("nome ao pacote")));
        Assert.IsTrue(errors.Any(x => x.Contains("nome inválido")));
        Assert.IsTrue(errors.Any(x => x.Contains("link http")));
        Assert.IsTrue(errors.Any(x => x.Contains("só funciona em pacotes de Windows")));
        Assert.IsTrue(errors.Any(x => x.Contains("último passo")));
        Assert.IsTrue(errors.Any(x => x.Contains("Bash ou PowerShell Core")));
        Assert.IsTrue(errors.Any(x => x.Contains("não está no pacote")));
        Assert.IsTrue(errors.Any(x => x.Contains("códigos de sucesso")));
    }

    [TestMethod]
    public void FilesForPhase_OnlyWhatThePhaseUses()
    {
        var definition = new DeployDefinition
        {
            Files =
            [
                new() { Name = "app.msi" },
                new() { Name = "config.xml" },
                new() { Name = "remover.ps1" },
            ],
            Install = new DeployPhase
            {
                Actions = [new() { Type = DeployActionTypes.Msi, File = "app.msi", Arguments = @"/qn CONFIG=""{pacote}\config.xml""" }]
            },
            Uninstall = new DeployPhase
            {
                Actions = [new() { Type = DeployActionTypes.Command, Script = @"& ""$env:MONITARIS_PACKAGE_DIR\remover.ps1""" }]
            }
        };

        CollectionAssert.AreEquivalent(new[] { "app.msi", "config.xml" },
            DeployRules.FilesForPhase(definition, definition.Install).Select(x => x.Name).ToArray());
        CollectionAssert.AreEquivalent(new[] { "remover.ps1" },
            DeployRules.FilesForPhase(definition, definition.Uninstall).Select(x => x.Name).ToArray());
    }

    [TestMethod]
    public void RepeatNext_KeepsTimeAndSkipsPast()
    {
        var anchor = new DateTimeOffset(2026, 12, 6, 3, 0, 0, TimeSpan.FromHours(-3));
        var now = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(-3));

        Assert.AreEqual(new DateTimeOffset(2026, 12, 21, 3, 0, 0, TimeSpan.FromHours(-3)), DeployRepeat.Next(anchor, DeployRepeat.Daily, now));
        Assert.AreEqual(new DateTimeOffset(2026, 12, 27, 3, 0, 0, TimeSpan.FromHours(-3)), DeployRepeat.Next(anchor, DeployRepeat.Weekly, now));
        Assert.AreEqual(new DateTimeOffset(2027, 1, 6, 3, 0, 0, TimeSpan.FromHours(-3)), DeployRepeat.Next(anchor, DeployRepeat.Monthly, now));
        Assert.IsNull(DeployRepeat.Next(anchor, null, now));
    }

    [TestMethod]
    public void ScriptBecomesOneActionPackage()
    {
        var definition = DeployRules.DefinitionForScript(ScriptingShell.Bash, "echo oi");

        Assert.AreEqual(DeployPlatforms.Linux, DeployRules.PlatformForShell(ScriptingShell.Bash));
        Assert.AreEqual(DeployPlatforms.Windows, DeployRules.PlatformForShell(ScriptingShell.CMD));
        Assert.AreEqual(DeployPlatforms.Any, DeployRules.PlatformForShell(ScriptingShell.PSCore));
        Assert.AreEqual(1, definition.Install.Actions.Count);
        Assert.AreEqual(0, DeployRules.Validate("x", DeployPlatforms.Linux, definition).Count);
    }

    [TestMethod]
    public void WingetArguments_PerMode()
    {
        var install = new DeployAction { Type = DeployActionTypes.Winget, PackageId = "Google.Chrome" };
        Assert.AreEqual("install --id Google.Chrome --exact --accept-source-agreements --disable-interactivity --silent --accept-package-agreements --scope machine",
            DeployRules.WingetArguments(install));

        var upgrade = new DeployAction { Type = DeployActionTypes.Winget, PackageId = "7zip.7zip", WingetMode = WingetModes.Upgrade, Version = "24.08" };
        StringAssert.StartsWith(DeployRules.WingetArguments(upgrade), "upgrade --id 7zip.7zip --exact");
        StringAssert.Contains(DeployRules.WingetArguments(upgrade), "--version 24.08");

        var uninstall = new DeployAction { Type = DeployActionTypes.Winget, PackageId = "Mozilla.Firefox", WingetMode = WingetModes.Uninstall, Version = "1" };
        Assert.IsFalse(DeployRules.WingetArguments(uninstall).Contains("--version"));
        StringAssert.StartsWith(DeployRules.WingetArguments(uninstall), "uninstall ");
    }

    [TestMethod]
    public void WingetResult_TreatsAlreadyDoneAsSuccess()
    {
        Assert.IsTrue(DeployRules.WingetResult(WingetModes.Install, 0).Ok);
        Assert.IsTrue(DeployRules.WingetResult(WingetModes.Install, DeployRules.WingetPackageAlreadyInstalled).Ok);
        Assert.IsTrue(DeployRules.WingetResult(WingetModes.Upgrade, DeployRules.WingetUpdateNotApplicable).Ok);
        Assert.IsTrue(DeployRules.WingetResult(WingetModes.Uninstall, DeployRules.WingetNoApplicationsFound).Ok);
        Assert.IsFalse(DeployRules.WingetResult(WingetModes.Install, DeployRules.WingetNoApplicationsFound).Ok);
        Assert.IsTrue(DeployRules.WingetResult(WingetModes.Install, DeployRules.WingetRebootRequiredToFinish).Reboot);
        Assert.IsFalse(DeployRules.WingetResult(WingetModes.Install, 1).Ok);
        Assert.AreEqual(unchecked((int)0x8A150014), DeployRules.WingetNoApplicationsFound);
    }

    [TestMethod]
    public void WingetId_RejectsArgumentInjection()
    {
        Assert.IsTrue(DeployRules.IsWingetId("Microsoft.VisualStudioCode"));
        Assert.IsTrue(DeployRules.IsWingetId("Notepad++.Notepad++"));
        Assert.IsFalse(DeployRules.IsWingetId("Google.Chrome --override x"));
        Assert.IsFalse(DeployRules.IsWingetId("a\"b"));
        Assert.IsFalse(DeployRules.IsWingetId("-x"));
        Assert.IsFalse(DeployRules.IsWingetId(""));
    }

    [TestMethod]
    public void Validate_NewStepTypes()
    {
        var definition = new DeployDefinition
        {
            Install = new DeployPhase
            {
                Checks = [new() { Type = DeployCheckTypes.WingetMissing, Name = "Google.Chrome", OnFail = DeployCheckFailBehaviors.Skip }],
                Actions =
                [
                    new() { Type = DeployActionTypes.Winget, PackageId = "Google.Chrome" },
                    new() { Type = DeployActionTypes.WindowsUpdate, UpdateCategories = WindowsUpdateCategories.All },
                    new() { Type = DeployActionTypes.Registry, Path = @"HKLM\SOFTWARE\Empresa", ValueName = "X", ValueKind = Monitaris.Shared.Models.RegistryValueKinds.DWord, ValueData = "1" },
                ]
            }
        };
        CollectionAssert.AreEqual(Array.Empty<string>(), DeployRules.Validate("App", DeployPlatforms.Windows, definition).ToArray());

        definition.Install.Actions[0].PackageId = "x y";
        definition.Install.Actions[2].ValueData = "abc";
        definition.Install.Checks[0].Name = null;
        var errors = DeployRules.Validate("App", DeployPlatforms.Windows, definition);
        Assert.IsTrue(errors.Any(x => x.Contains("passo 1") && x.Contains("winget")), string.Join(" | ", errors));
        Assert.IsTrue(errors.Any(x => x.Contains("passo 3")), string.Join(" | ", errors));
        Assert.IsTrue(errors.Any(x => x.Contains("condição 1")), string.Join(" | ", errors));

        var deleteSystem = new DeployDefinition
        {
            Install = new DeployPhase { Actions = [new() { Type = DeployActionTypes.Registry, RegistryMode = RegistryActionModes.DeleteKey, Path = @"HKLM\SOFTWARE\Microsoft" }] }
        };
        Assert.IsTrue(DeployRules.Validate("App", DeployPlatforms.Windows, deleteSystem).Any(x => x.Contains("essencial")));

        var linux = new DeployDefinition { Install = new DeployPhase { Actions = [new() { Type = DeployActionTypes.Winget, PackageId = "x" }] } };
        Assert.IsTrue(DeployRules.Validate("App", DeployPlatforms.Linux, linux).Any(x => x.Contains("Windows")));
    }

    [TestMethod]
    public void WindowsUpdateScript_UsesChosenCategory()
    {
        StringAssert.Contains(DeployRules.WindowsUpdateScript(WindowsUpdateCategories.Critical, false), "$categoria = 'critical'");
        StringAssert.Contains(DeployRules.WindowsUpdateScript(null, true), "$drivers = $true");
        StringAssert.Contains(DeployRules.WindowsUpdateScript(null, false), "exit 3010");
    }
}
