using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using Monitaris.Server.Hubs;
using Monitaris.Server.Models;
using Monitaris.Server.Services;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Models.Dtos;
using Monitaris.Shared.Protocol;

namespace Monitaris.Server.Tests;

[TestClass]
public class RemoteControlPolicyTests
{
    [TestMethod]
    public void Resolve_UsesServerDefault_AutoAccept()
    {
        var settings = new SettingsModel();
        var (require, seconds, mode) = RemoteControlPolicy.Resolve(settings, null);
        Assert.IsTrue(require);
        Assert.AreEqual(30, seconds);
        Assert.AreEqual(ConsentModes.AutoAccept, mode);
    }

    [TestMethod]
    public void Resolve_LegacyEnforceAttendedAccess_IsAsk()
    {
        // A configuração lida do banco passa por Normalize (AppDbExtensions.GetAppSettings).
        var settings = new SettingsModel { EnforceAttendedAccess = true }.Normalize();
        var (require, seconds, _) = RemoteControlPolicy.Resolve(settings, null);
        Assert.IsTrue(require);
        Assert.AreEqual(0, seconds);
    }

    [TestMethod]
    public void Resolve_GroupOverridesServer()
    {
        var settings = new SettingsModel { RemoteControlConsent = ConsentModes.Ask };
        var group = new DeviceGroup { Name = "Servidores", RemoteControlConsent = ConsentModes.Never };
        var (require, seconds, mode) = RemoteControlPolicy.Resolve(settings, group);
        Assert.IsFalse(require);
        Assert.AreEqual(0, seconds);
        Assert.AreEqual(ConsentModes.Never, mode);
    }

    [TestMethod]
    public void Resolve_ClampsAutoAcceptSeconds()
    {
        var settings = new SettingsModel { RemoteControlConsentSeconds = 1 }.Normalize();
        Assert.AreEqual(5, RemoteControlPolicy.Resolve(settings, null).AutoAcceptSeconds);
    }

    [TestMethod]
    public void Resolve_GroupSeconds_OverrideServerSeconds()
    {
        var settings = new SettingsModel { RemoteControlConsentSeconds = 30 };
        var group = new DeviceGroup { Name = "Loja", RemoteControlConsentSeconds = 10 };
        Assert.AreEqual(10, RemoteControlPolicy.Resolve(settings, group).AutoAcceptSeconds);

        // Grupo no modo do servidor (aceitar sozinho) também usa o tempo dele.
        group.RemoteControlConsent = null;
        Assert.AreEqual(10, RemoteControlPolicy.Resolve(settings, group).AutoAcceptSeconds);

        // Sem tempo próprio: o do servidor. Fora dos limites: ajustado.
        Assert.AreEqual(30, RemoteControlPolicy.Resolve(settings, new DeviceGroup { Name = "X" }).AutoAcceptSeconds);
        Assert.AreEqual(300, RemoteControlPolicy.Resolve(settings, new DeviceGroup { Name = "X", RemoteControlConsentSeconds = 9999 }).AutoAcceptSeconds);
    }

    [TestMethod]
    public void Resolve_GroupSeconds_IgnoredWhenAsking()
    {
        var settings = new SettingsModel();
        var group = new DeviceGroup { Name = "Diretoria", RemoteControlConsent = ConsentModes.Ask, RemoteControlConsentSeconds = 10 };
        Assert.AreEqual(0, RemoteControlPolicy.Resolve(settings, group).AutoAcceptSeconds);
    }

    [TestMethod]
    public void Normalize_UnknownValue_IsAutoAccept()
    {
        Assert.AreEqual(ConsentModes.AutoAccept, RemoteControlPolicy.Normalize("qualquer"));
    }

    [TestMethod]
    [DataRow(DtoType.MouseMove)]
    [DataRow(DtoType.KeyDown)]
    [DataRow(DtoType.CtrlAltDel)]
    [DataRow(DtoType.ClipboardText)]
    public void ViewOnly_BlocksInput(DtoType type)
    {
        Assert.IsFalse(ViewerHub.IsDtoAllowed(type, RemoteControlPermissions.Full, viewOnly: true));
    }

    [TestMethod]
    public void Permissions_BlockEachKind()
    {
        var noFiles = RemoteControlPermissions.Full with { Files = false };
        Assert.IsFalse(ViewerHub.IsDtoAllowed(DtoType.File, noFiles, false));
        Assert.IsFalse(ViewerHub.IsDtoAllowed(DtoType.FolderListRequest, noFiles, false));
        Assert.IsFalse(ViewerHub.IsDtoAllowed(DtoType.DownloadFilesRequest, noFiles, false));
        Assert.IsTrue(ViewerHub.IsDtoAllowed(DtoType.MouseMove, noFiles, false));

        var noClipboard = RemoteControlPermissions.Full with { Clipboard = false };
        Assert.IsFalse(ViewerHub.IsDtoAllowed(DtoType.TextTransfer, noClipboard, false));

        var noSystem = RemoteControlPermissions.Full with { SystemActions = false };
        Assert.IsFalse(ViewerHub.IsDtoAllowed(DtoType.ToggleBlockInput, noSystem, false));
        Assert.IsTrue(ViewerHub.IsDtoAllowed(DtoType.KeyDown, noSystem, false));
        Assert.IsFalse(ViewerHub.IsDtoAllowed(DtoType.TogglePrivacyScreen, noSystem, false));
    }

    [TestMethod]
    public void OnlyOnWifi_WhenNoCableIsConnected()
    {
        static Monitaris.Shared.Models.Inventory.DeviceInventory Inv(params (string Type, bool Connected)[] ports) => new()
        {
            NetworkPorts = ports.Select(p => new Monitaris.Shared.Models.Inventory.InventoryNetworkPort { Type = p.Type, Connected = p.Connected }).ToList()
        };

        Assert.IsTrue(ViewerHub.IsOnlyOnWifi(Inv(("Wi-Fi", true), ("Ethernet", false))));
        Assert.IsFalse(ViewerHub.IsOnlyOnWifi(Inv(("Wi-Fi", true), ("Ethernet", true))));
        Assert.IsFalse(ViewerHub.IsOnlyOnWifi(Inv(("Ethernet", true))));
        Assert.IsFalse(ViewerHub.IsOnlyOnWifi(Inv(("Wi-Fi", false))));
        Assert.IsFalse(ViewerHub.IsOnlyOnWifi(null));
    }

    [TestMethod]
    public void PrivacyScreen_NeedsControl()
    {
        Assert.IsTrue(ViewerHub.IsDtoAllowed(DtoType.TogglePrivacyScreen, RemoteControlPermissions.Full, false));
        Assert.IsFalse(ViewerHub.IsDtoAllowed(DtoType.TogglePrivacyScreen, RemoteControlPermissions.Full, viewOnly: true));
        Assert.IsFalse(ViewerHub.IsDtoAllowed(DtoType.TogglePrivacyScreen, RemoteControlPermissions.Full with { Input = false }, false));
    }

    [TestMethod]
    [DataRow(null, "Allow")]
    [DataRow("", "Allow")]
    [DataRow("auto", "Auto")]
    [DataRow("Deny", "Deny")]
    [DataRow("qualquer", "Allow")]
    public void NormalizePrivacy_FallsBackToAllow(string? value, string expected)
    {
        Assert.AreEqual(expected, RemoteControlPolicy.NormalizePrivacy(value));
    }

    [TestMethod]
    public void AlwaysAllowed_ScreenAndMetrics()
    {
        Assert.IsTrue(ViewerHub.IsDtoAllowed(DtoType.FrameReceived, RemoteControlPermissions.None, true));
        Assert.IsTrue(ViewerHub.IsDtoAllowed(DtoType.SelectScreen, RemoteControlPermissions.None, true));
    }
}
