using Monitaris.Shared.Entities;
using Monitaris.Shared.Models;

namespace Monitaris.Shared.Tests;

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

    [TestMethod]
    public void ChatWelcome_EmptyMeansNoMessage()
    {
        Assert.IsNull(BrandingTexts.ChatWelcome(null, "Ana", "CAV SUL", "PC-01"));
        Assert.IsNull(BrandingTexts.ChatWelcome(new BrandingInfo { ChatWelcomeMessage = "   " }, "Ana", "CAV SUL", "PC-01"));
        Assert.AreEqual("Olá! Aqui é Ana, da CAV SUL, no PC-01.",
            BrandingTexts.ChatWelcome(new BrandingInfo { ChatWelcomeMessage = " Olá! Aqui é {tecnico}, da {empresa}, no {computador}. " }, "Ana", "CAV SUL", "PC-01"));
    }

    [TestMethod]
    public void LostModeAndPanel_Defaults()
    {
        Assert.AreEqual(BrandingTexts.DefaultLostModeMessage, BrandingTexts.LostModeMessage(new BrandingInfo()));
        Assert.AreEqual("Devolver à TI", BrandingTexts.LostModeMessage(new BrandingInfo { LostModeMessage = "Devolver à TI" }));

        Assert.AreEqual("CAV SUL", BrandingTexts.PanelName(new BrandingInfo(), "CAV SUL"));
        Assert.AreEqual("Monitaris", BrandingTexts.PanelName(null, " "));
        Assert.AreEqual("Suporte TI", BrandingTexts.PanelName(new BrandingInfo { PanelName = "Suporte TI" }, "CAV SUL"));
        Assert.AreEqual(BrandingTexts.DefaultPanelTagline, BrandingTexts.PanelTagline(null));
    }

    [TestMethod]
    public void PanelLogo_NeedsIconAndOption()
    {
        Assert.IsFalse(BrandingTexts.HasPanelLogo(new BrandingInfo { PanelShowLogo = true }));
        Assert.IsFalse(BrandingTexts.HasPanelLogo(new BrandingInfo { Icon = [1, 2, 3] }));
        Assert.IsTrue(BrandingTexts.HasPanelLogo(new BrandingInfo { Icon = [1, 2, 3], PanelShowLogo = true }));
    }

    [TestMethod]
    [DataRow(null, null)]
    [DataRow(0, null)]
    [DataRow(-5, null)]
    [DataRow(2, 5)]
    [DataRow(45, 45)]
    [DataRow(1000, 300)]
    public void AutoAcceptSeconds_Normalized(int? value, int? expected)
    {
        Assert.AreEqual(expected, BrandingTexts.NormalizeAutoAcceptSeconds(value));
    }

    [TestMethod]
    public void Validate_RejectsLongTexts()
    {
        Assert.IsNotNull(BrandingTexts.Validate(new BrandingInfo { ChatWelcomeMessage = new string('a', 601) }));
        Assert.IsNotNull(BrandingTexts.Validate(new BrandingInfo { LostModeMessage = new string('a', LocationRules.MaxMessageLength + 1) }));
    }
}
