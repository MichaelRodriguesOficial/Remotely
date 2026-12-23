using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Server.Data;
using Monitaris.Server.Utilities;
using Monitaris.Shared.Entities;
using Moq;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Monitaris.Server.Tests;

/// <summary>O que não pode mudar com a troca de nome (Remotely → Monitaris), senão quem já usa perde dados.</summary>
[TestClass]
public class LegacyNamesTests
{
    private static readonly string _newDb = Path.Combine("dados", "Monitaris.db");
    private static readonly string _oldDb = Path.Combine("dados", "Remotely.db");

    [TestMethod]
    public void OldDatabase_IsUsed_WhenTheNewOneDoesNotExist()
    {
        var resolved = LegacyNames.ResolveSqliteConnection($"Data Source={_newDb}", x => x == _oldDb);
        StringAssert.Contains(resolved, _oldDb);
    }

    [TestMethod]
    public void NewDatabase_Wins_WhenItExists()
    {
        Assert.IsNull(LegacyNames.ResolveSqliteConnection($"Data Source={_newDb}", _ => true));
    }

    [TestMethod]
    public void FreshInstall_AndCustomFiles_AreLeftAlone()
    {
        Assert.IsNull(LegacyNames.ResolveSqliteConnection($"Data Source={_newDb}", _ => false));
        Assert.IsNull(LegacyNames.ResolveSqliteConnection($"Data Source={_oldDb}", _ => true));
        Assert.IsNull(LegacyNames.ResolveSqliteConnection("Data Source=outro.db", _ => true));
        Assert.IsNull(LegacyNames.ResolveSqliteConnection("", _ => true));
    }

    [TestMethod]
    public void OldAgentUrls_PointToTheNewFiles()
    {
        Assert.AreEqual("/Content/Install-Monitaris.ps1", LegacyNames.TranslateContentPath("/Content/Install-Remotely.ps1"));
        Assert.AreEqual("/Content/Monitaris-Win-x64.zip", LegacyNames.TranslateContentPath("/Content/Remotely-Win-x64.zip"));
        Assert.IsNull(LegacyNames.TranslateContentPath("/Content/Monitaris-Win-x64.zip"));
        Assert.IsNull(LegacyNames.TranslateContentPath("/remotely"));
        Assert.IsNull(LegacyNames.TranslateContentPath(null));
    }

    [TestMethod]
    public void UserTables_KeepTheNamesAlreadyInTheDatabases()
    {
        var environment = new Mock<IWebHostEnvironment>();
        environment.Setup(x => x.EnvironmentName).Returns("Production");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:SQLite"] = "Data Source=:memory:" })
            .Build();
        using var db = new SqliteDbContext(configuration, environment.Object);

        var user = db.Model.FindEntityType(typeof(MonitarisUser))!;
        Assert.AreEqual("RemotelyUsers", user.GetTableName());
        Assert.AreEqual("RemotelyUser", user.GetDiscriminatorValue());
        Assert.AreEqual("Discriminator", user.FindDiscriminatorProperty()!.GetColumnName());
        Assert.AreEqual(nameof(IdentityUser), db.Model.FindEntityType(typeof(IdentityUser))!.GetDiscriminatorValue());

        var tables = db.Model.GetEntityTypes().Select(x => x.GetTableName()).ToList();
        CollectionAssert.Contains(tables, "DeviceGroupRemotelyUser");
        Assert.IsFalse(tables.Any(x => x?.Contains("Monitaris") == true), "Tabela com nome novo exigiria migrar os bancos em uso.");
    }
}
