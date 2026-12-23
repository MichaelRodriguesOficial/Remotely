using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Shared.Utilities;

namespace Monitaris.Shared.Tests;

[TestClass]
public class DeviceTagsTests
{
    [TestMethod]
    public void Parse_SplitsTrimsAndRemovesDuplicatesIgnoringCase()
    {
        var tags = DeviceTags.Parse(" Financeiro,notebook ;  financeiro,, Térreo  ");
        CollectionAssert.AreEqual(new[] { "Financeiro", "notebook", "Térreo" }, tags);
    }

    [TestMethod]
    public void Normalize_CollapsesSpacesAndCutsLongTags()
    {
        Assert.AreEqual("Sala de reunião", DeviceTags.Normalize("  Sala   de\treunião "));
        Assert.AreEqual(DeviceTags.MaxTagLength, DeviceTags.Normalize(new string('x', 80)).Length);
    }

    [TestMethod]
    public void AddAndRemove_KeepTheOtherTags()
    {
        var tags = DeviceTags.Add("Financeiro, Notebook", ["notebook", "Térreo"]);
        Assert.AreEqual("Financeiro, Notebook, Térreo", tags);
        Assert.AreEqual("Financeiro, Térreo", DeviceTags.Remove(tags, ["NOTEBOOK"]));
        Assert.IsNull(DeviceTags.Remove("A", ["a"]));
    }

    [TestMethod]
    public void Join_StopsBeforeTheFieldLimit()
    {
        var many = Enumerable.Range(1, 50).Select(x => $"Tag número {x}");
        var joined = DeviceTags.Join(many);
        Assert.IsNotNull(joined);
        Assert.IsTrue(joined.Length <= DeviceTags.MaxTotalLength);
        Assert.IsFalse(joined.EndsWith(","));
    }

    [TestMethod]
    public void ColorIndex_IsStableAndIgnoresCase()
    {
        Assert.AreEqual(DeviceTags.ColorIndex("Financeiro"), DeviceTags.ColorIndex("financeiro "));
        Assert.IsTrue(DeviceTags.ColorIndex("Qualquer") is >= 0 and < 8);
    }
}
