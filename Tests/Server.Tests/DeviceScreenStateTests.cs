using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Server.Services.Stores;
using System.Linq;

namespace Monitaris.Server.Tests;

/// <summary>Estado comum da tela Dispositivos: filtros dos três modos, janela do computador e seleção.</summary>
[TestClass]
public class DeviceScreenStateTests
{
    [TestMethod]
    public void ListState_GroupAndStatusFilters()
    {
        var state = new DeviceListState();
        Assert.IsTrue(state.MatchesGroup(null));
        Assert.IsTrue(state.MatchesGroup("g1"));
        Assert.IsTrue(state.MatchesStatus(false));

        state.GroupId = IDeviceListState.NoGroup;
        Assert.IsTrue(state.MatchesGroup(null));
        Assert.IsTrue(state.MatchesGroup(" "));
        Assert.IsFalse(state.MatchesGroup("g1"));

        state.GroupId = "g1";
        Assert.IsTrue(state.MatchesGroup("g1"));
        Assert.IsFalse(state.MatchesGroup("g2"));

        state.Status = "online";
        Assert.IsTrue(state.MatchesStatus(true));
        Assert.IsFalse(state.MatchesStatus(false));

        state.Status = "offline";
        Assert.IsFalse(state.MatchesStatus(true));
    }

    [TestMethod]
    public void ListState_RaisesChangedOnlyWhenValueChanges()
    {
        var state = new DeviceListState();
        var changes = 0;
        state.Changed += (_, _) => changes++;

        state.Search = "pc";
        state.Search = "pc";
        state.Status = "";
        state.GroupId = "g1";

        Assert.AreEqual(2, changes);
    }

    [TestMethod]
    public void ModalState_WalksTheListKeepingTheTab()
    {
        var modal = new DeviceModalState();
        modal.Open("b", "processes", ["a", "b", "c"]);

        Assert.AreEqual("2 de 3", modal.Position);
        Assert.IsTrue(modal.HasPrevious);
        Assert.IsTrue(modal.HasNext);

        modal.Next();
        Assert.AreEqual("c", modal.DeviceId);
        Assert.AreEqual("processes", modal.Tab);
        Assert.IsFalse(modal.HasNext);

        modal.Next();
        Assert.AreEqual("c", modal.DeviceId);

        modal.Previous();
        modal.Previous();
        Assert.AreEqual("a", modal.DeviceId);
        Assert.IsFalse(modal.HasPrevious);

        modal.Close();
        Assert.IsNull(modal.DeviceId);
    }

    [TestMethod]
    public void ModalState_OpenedAloneHasNoArrows()
    {
        var modal = new DeviceModalState();
        modal.Open("x");

        Assert.AreEqual(DeviceModalState.DefaultTab, modal.Tab);
        Assert.AreEqual(string.Empty, modal.Position);
        Assert.IsFalse(modal.HasPrevious);
        Assert.IsFalse(modal.HasNext);
    }

    [TestMethod]
    public void Selection_IsSharedThroughTheStore()
    {
        var store = new SelectedCardsStore();
        var notifications = 0;
        store.SelectedDevicesChanged += (_, _) => notifications++;

        var cards = new DeviceSelection(store);
        var inventory = new DeviceSelection(store);

        cards.Add("a");
        inventory.AddRange(["a", "b"]);
        Assert.AreEqual(2, inventory.Count);
        Assert.IsTrue(cards.Contains("b"));

        cards.Add("a");
        Assert.AreEqual(2, notifications);

        inventory.Clear();
        Assert.AreEqual(0, cards.Count);
    }
}
