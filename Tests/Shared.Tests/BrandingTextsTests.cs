using Remotely.Shared.Entities;
using Remotely.Shared.Models;

namespace Remotely.Shared.Tests;

[TestClass]
public class BrandingTextsTests
{
    [TestMethod]
    public void Defaults_WhenEmpty()
    {
        var branding = new BrandingInfo { PromptTitle = "  ", AccentColor = "azul" };
        Assert.AreEqual(BrandingTexts.DefaultPromptTitle, BrandingTexts.PromptTitle(branding));
        Assert.AreEqual(BrandingTexts.DefaultAllowText, BrandingTexts.AllowText(null));
        Assert.AreEqual(BrandingTexts.DefaultAccentColor, BrandingTexts.AccentColor(branding));
        StringAssert.Contains(BrandingTexts.PromptMessage(null, "Ana", "CAV SUL", "PC-01"), "Ana (CAV SUL)");
    }

    [TestMethod]
    public void PromptMessage_ReplacesPlaceholders()
    {
        var branding = new BrandingInfo
        {
            PromptMessage = "{TECNICO}, da {empresa}, quer acessar o {computador}. {técnico} vai ajudar.",
            AccentColor = "#0f766e"
        };
        Assert.AreEqual("Bruno, da CAV SUL, quer acessar o NB-22. Bruno vai ajudar.",
            BrandingTexts.PromptMessage(branding, "Bruno", "CAV SUL", "NB-22"));
        Assert.AreEqual("#0F766E", BrandingTexts.AccentColor(branding));
        Assert.IsNull(BrandingTexts.Validate(branding));
        Assert.IsNotNull(BrandingTexts.Validate(new BrandingInfo { AccentColor = "#12" }));
    }
}
