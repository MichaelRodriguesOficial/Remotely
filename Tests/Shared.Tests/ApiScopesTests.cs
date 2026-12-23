using Monitaris.Shared.Models;

namespace Monitaris.Shared.Tests;

[TestClass]
public class ApiScopesTests
{
    [TestMethod]
    public void OldKeys_WithoutScopes_CanDoEverything()
    {
        Assert.IsTrue(ApiScopes.Allows(null, [ApiScopes.ScriptsRun]));
        Assert.IsNull(ApiScopes.Parse(null));
    }

    [TestMethod]
    public void Scopes_AreChecked()
    {
        var granted = ApiScopes.Format([ApiScopes.DevicesRead, ApiScopes.ReportsRead, "inventado"]);
        Assert.AreEqual("devices.read,reports.read", granted, "Permissão desconhecida não é gravada.");

        Assert.IsTrue(ApiScopes.Allows(granted, [ApiScopes.DevicesRead]));
        Assert.IsFalse(ApiScopes.Allows(granted, [ApiScopes.ScriptsRun]));
        Assert.IsTrue(ApiScopes.Allows(granted, [ApiScopes.ScriptsRun, ApiScopes.ReportsRead]), "Basta uma das pedidas.");
        Assert.IsTrue(ApiScopes.Allows(granted, []), "Endpoint sem permissão definida.");
        Assert.IsFalse(ApiScopes.Allows(string.Empty, [ApiScopes.DevicesRead]), "Chave nova sem nenhuma permissão não pode nada.");
    }
}
