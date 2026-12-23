using Monitaris.Shared.Protocol;
using Monitaris.Shared.Utilities;

namespace Monitaris.Shared.Tests;

[TestClass]
public class SystemdServiceParserTests
{
    private const string Units = """
        cron.service                 loaded    active   running Regular background program processing daemon
        ● nginx.service              loaded    failed   failed  A high performance web server
        ssh.service                  loaded    inactive dead    OpenBSD Secure Shell server
        monitaris-agent.service       loaded    active   running Monitaris agent
        missing.service              not-found inactive dead    missing.service
        getty@tty1.service           loaded    active   running Getty on tty1
        """;

    private const string UnitFiles = """
        cron.service            enabled         enabled
        nginx.service           disabled        enabled
        ssh.service             masked          enabled
        getty@.service          enabled         enabled
        bluetooth.service       enabled         enabled
        systemd-journald.service static         -
        """;

    [TestMethod]
    public void Parse_MergesStateAndStartup()
    {
        var services = SystemdServiceParser.Parse(Units, UnitFiles).ToDictionary(x => x.Name);

        Assert.AreEqual(ServiceStates.Running, services["cron.service"].State);
        Assert.AreEqual(ServiceStartupTypes.Automatic, services["cron.service"].StartupType);
        Assert.AreEqual("Regular background program processing daemon", services["cron.service"].DisplayName);

        Assert.AreEqual(ServiceStates.Failed, services["nginx.service"].State);
        Assert.AreEqual(ServiceStartupTypes.Manual, services["nginx.service"].StartupType);

        Assert.AreEqual(ServiceStates.Stopped, services["ssh.service"].State);
        Assert.AreEqual(ServiceStartupTypes.Disabled, services["ssh.service"].StartupType);
    }

    [TestMethod]
    public void Parse_IncludesInstalledUnitsThatAreNotLoaded()
    {
        var services = SystemdServiceParser.Parse(Units, UnitFiles).ToDictionary(x => x.Name);

        Assert.AreEqual(ServiceStates.Stopped, services["bluetooth.service"].State);
        Assert.AreEqual(ServiceStartupTypes.Automatic, services["bluetooth.service"].StartupType);
        Assert.AreEqual(ServiceStartupTypes.Static, services["systemd-journald.service"].StartupType);
    }

    [TestMethod]
    public void Parse_SkipsMissingUnitsAndTemplates_ProtectsAgent()
    {
        var services = SystemdServiceParser.Parse(Units, UnitFiles).ToDictionary(x => x.Name);

        Assert.IsFalse(services.ContainsKey("missing.service"));
        Assert.IsFalse(services.ContainsKey("getty@.service"));
        Assert.IsTrue(services.ContainsKey("getty@tty1.service"));
        Assert.IsTrue(services["monitaris-agent.service"].Protected);
        Assert.IsFalse(services["cron.service"].Protected);
    }

    [TestMethod]
    [DataRow("ssh.service", true)]
    [DataRow("getty@tty1.service", true)]
    [DataRow("ssh", false)]
    [DataRow("--now.service", false)]
    [DataRow("a b.service", false)]
    [DataRow("x;rm.service", false)]
    public void IsValidUnitName(string name, bool expected)
    {
        Assert.AreEqual(expected, SystemdServiceParser.IsValidUnitName(name));
    }
}
