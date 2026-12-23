using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Shared.Helpers;
using Monitaris.Shared.Models.Dtos;
using Monitaris.Shared.Protocol;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Monitaris.Server.Tests;

/// <summary>
/// O visualizador (TypeScript) tem cópias de valores que o servidor e o app do computador usam (C#).
/// Estes testes leem os .ts e falham quando um lado muda sem o outro.
/// </summary>
[TestClass]
public class WireContractTests
{
    private static readonly string ViewerSrc = Path.Combine(FindRepoRoot(), "Server", "wwwroot", "src");

    [TestMethod]
    public void DtoType_IsTheSameInTypeScript()
    {
        var ts = Read("Enums", "DtoType.ts");
        var tsValues = Regex.Matches(ts, @"(\w+)\s*=\s*(\d+)")
            .ToDictionary(x => x.Groups[1].Value, x => int.Parse(x.Groups[2].Value));
        var csValues = Enum.GetValues<DtoType>().ToDictionary(x => x.ToString(), x => (int)x);

        CollectionAssert.AreEquivalent(csValues.ToList(), tsValues.ToList());
    }

    [TestMethod]
    public void Limits_AreTheSameInTypeScript()
    {
        var ts = Read("Contracts.ts");
        Assert.AreEqual(ChatLimits.MaxAttachmentBytes, Number(ts, "ChatMaxAttachmentBytes"));
        Assert.AreEqual(ChatLimits.MaxAttachmentsPerMessage, Number(ts, "ChatMaxAttachments"));
        Assert.AreEqual(ChatLimits.MaxTextLength, Number(ts, "ChatMaxTextLength"));
        Assert.AreEqual((long)ChatLimits.TypingVisibleFor.TotalMilliseconds, Number(ts, "ChatTypingVisibleMs"));
        Assert.AreEqual(TextLimits.SessionNote, Number(ts, "SessionNoteMaxLength"));
        Assert.AreEqual(DtoChunker.DefaultChunkSize, Number(ts, "DtoChunkSize"));
    }

    [TestMethod]
    public void Vocabularies_AreTheSameInTypeScript()
    {
        var ts = Read("Contracts.ts");
        CollectionAssert.AreEqual(new[] { GlpiModes.None, GlpiModes.Followup, GlpiModes.Ticket }, Values(ts, "GlpiModes"));
        CollectionAssert.AreEqual(
            new[] { PrivacyScreenModes.Allow, PrivacyScreenModes.Auto, PrivacyScreenModes.Deny },
            Values(ts, "PrivacyScreenModes"));
        CollectionAssert.AreEqual(
            new[] { ViewerUrl.Keys.Mode, ViewerUrl.Keys.SessionId, ViewerUrl.Keys.AccessKey, ViewerUrl.Keys.ViewOnly, ViewerUrl.Keys.RequesterName, ViewerUrl.Keys.DeviceId },
            Values(ts, "ViewerQuery"));
    }

    [TestMethod]
    public void Emojis_AreTheSameInTypeScript()
    {
        var ts = Read("ChatPanel.ts");
        var block = ts[ts.IndexOf("const EmojiGroups", StringComparison.Ordinal)..];
        block = block[..block.IndexOf("];", StringComparison.Ordinal)];
        var groups = Regex.Matches(block, @"\[""[^""]+"",\s*""[^""]+"",\s*\[([^\]]*)\]\]")
            .Select(x => Regex.Matches(x.Groups[1].Value, @"""([^""]+)""").Select(y => y.Groups[1].Value).ToArray())
            .ToArray();

        Assert.AreEqual(ChatEmojis.Groups.Count, groups.Length);
        for (var i = 0; i < groups.Length; i++)
        {
            CollectionAssert.AreEqual(ChatEmojis.Groups[i].Emojis, groups[i], $"Grupo {ChatEmojis.Groups[i].Name}");
        }
    }

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([ViewerSrc, .. path]));

    /// <summary>Valor de "export const Nome = expressão;" com números, _ e multiplicações.</summary>
    private static long Number(string ts, string name)
    {
        var match = Regex.Match(ts, $@"export const {name}\s*=\s*([\d_\s\*]+);");
        Assert.IsTrue(match.Success, $"{name} não encontrado em Contracts.ts");
        return match.Groups[1].Value
            .Split('*')
            .Select(x => long.Parse(x.Replace("_", string.Empty).Trim(), CultureInfo.InvariantCulture))
            .Aggregate(1L, (a, b) => a * b);
    }

    /// <summary>Valores de "export const Nome = { A: "x", B: "y" } as const;", na ordem.</summary>
    private static string[] Values(string ts, string name)
    {
        var match = Regex.Match(ts, $@"export const {name}\s*=\s*\{{([^}}]*)\}}", RegexOptions.Singleline);
        Assert.IsTrue(match.Success, $"{name} não encontrado em Contracts.ts");
        return Regex.Matches(match.Groups[1].Value, @":\s*""([^""]*)""").Select(x => x.Groups[1].Value).ToArray();
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Monitaris.sln")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("Monitaris.sln não encontrado acima da pasta do teste.");
    }
}
