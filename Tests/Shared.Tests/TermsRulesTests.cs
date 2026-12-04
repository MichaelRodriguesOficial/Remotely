using Remotely.Shared.Models;
using System.Collections.Generic;

namespace Remotely.Shared.Tests;

[TestClass]
public class TermsRulesTests
{
    [TestMethod]
    public void Validate_OnlyWhenEnabled()
    {
        Assert.IsNull(TermsRules.Validate(false, null, null));
        Assert.IsNotNull(TermsRules.Validate(true, "", "texto"));
        Assert.IsNotNull(TermsRules.Validate(true, "Título", " "));
        Assert.IsNotNull(TermsRules.Validate(true, "Título", new string('a', TermsRules.MaxText + 1)));
        Assert.IsNull(TermsRules.Validate(true, "Título", "Uso só profissional."));
    }

    [TestMethod]
    public void NormalizeText_UsesWindowsLineBreaks()
    {
        Assert.AreEqual("Linha 1\r\nLinha 2", TermsRules.NormalizeText("  \nLinha 1   \r\nLinha 2\n\n"));
    }

    [TestMethod]
    public void NewSessions_CountsOnlyNewLogons()
    {
        var known = new List<string> { "2|EMPRESA\\ana" };

        // Ana continua na mesma sessão; Bruno entrou depois do termo.
        var added = TermsRules.NewSessions(known, ["2|EMPRESA\\ana", "3|EMPRESA\\bruno"]);
        CollectionAssert.AreEqual(new[] { "3|EMPRESA\\bruno" }, added);

        // Ana saiu; quando entrar de novo (mesmo número de sessão) conta outra vez.
        Assert.AreEqual(0, TermsRules.NewSessions(known, ["3|EMPRESA\\bruno"]).Count);
        CollectionAssert.AreEqual(new[] { "2|EMPRESA\\ana" }, TermsRules.NewSessions(known, ["2|EMPRESA\\ana", "3|EMPRESA\\bruno"]));

        Assert.AreEqual("EMPRESA\\ana", TermsRules.UserFromKey("2|EMPRESA\\ana"));
        Assert.AreEqual("EMPRESA\\ana", TermsRules.UserLabel("EMPRESA", "ana"));
        Assert.AreEqual("ana", TermsRules.UserLabel(null, "ana"));
    }
}
