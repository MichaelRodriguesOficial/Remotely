using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Server.Services;
using System.Linq;

namespace Monitaris.Server.Tests;

[TestClass]
public class LogEntryParserTests
{
    [TestMethod]
    public void Parse_SplitsLevelSourceMessageAndProperties()
    {
        var entries = LogEntryParser.Parse(new[]
        {
            "2026-12-07 10:38:18.270 -03:00 [INF] Now listening on: http://127.0.0.1:5080 { EventId: { Id: 14, Name: \"ListeningOnAddress\" }, SourceContext: \"Microsoft.Hosting.Lifetime\", ThreadId: 1 }",
            "2026-12-07 10:40:00.000 -03:00 [ERR] Falhou ao salvar { SourceContext: \"Monitaris.Server.Hubs.AgentHub\", ThreadId: 3 }",
            "System.InvalidOperationException: boom",
            "   at Monitaris.X.Y()",
            "",
            "2026-12-07 10:41:00.000 -03:00 [WRN] Sem propriedades"
        }).ToList();

        Assert.AreEqual(3, entries.Count);

        Assert.AreEqual(LogLevel.Information, entries[0].Level);
        Assert.AreEqual("Lifetime", entries[0].Source);
        Assert.AreEqual("Now listening on: http://127.0.0.1:5080", entries[0].Message);
        StringAssert.StartsWith(entries[0].Properties, "{ EventId:");

        Assert.AreEqual(LogLevel.Error, entries[1].Level);
        Assert.AreEqual("AgentHub", entries[1].Source);
        Assert.AreEqual(2, entries[1].Details.Count, "As linhas da exceção ficam no evento.");
        StringAssert.Contains(entries[1].Raw, "at Monitaris.X.Y()");

        Assert.AreEqual(LogLevel.Warning, entries[2].Level);
        Assert.AreEqual("Sem propriedades", entries[2].Message);
        Assert.AreEqual(string.Empty, entries[2].Source);
        Assert.AreEqual(new System.DateTimeOffset(2026, 12, 7, 10, 41, 0, System.TimeSpan.FromHours(-3)), entries[2].Timestamp);
    }

    [TestMethod]
    public void Parse_IgnoresLinesBeforeFirstEvent()
    {
        var entries = LogEntryParser.Parse(new[] { "lixo", "2026-12-07 10:41:00.000 -03:00 [DBG] ok" }).ToList();
        Assert.AreEqual(1, entries.Count);
        Assert.AreEqual(LogLevel.Debug, entries[0].Level);
    }
}
