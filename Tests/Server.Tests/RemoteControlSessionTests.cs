using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Server.Models;
using System;

namespace Monitaris.Server.Tests;

[TestClass]
public class RemoteControlSessionTests
{
    [TestMethod]
    public void CreateNew_HasItsOwnReadySignal()
    {
        var original = new RemoteControlSession { Mode = RemoteControlMode.Unattended };
        original.SetSessionReadyState(true);

        var clone = original.CreateNew();
        original.Dispose();

        Assert.IsFalse(clone.IsSessionReady);
        clone.SetSessionReadyState(true);
        Assert.IsTrue(clone.IsSessionReady);
    }

    [TestMethod]
    public void CreateNew_KeepsViewOnlyAndIssuesNewKey()
    {
        var original = new RemoteControlSession
        {
            Mode = RemoteControlMode.Unattended,
            ViewOnly = true,
            UnattendedSessionId = Guid.NewGuid()
        };

        var clone = original.CreateNew();

        Assert.IsTrue(clone.ViewOnly);
        Assert.AreNotEqual(original.UnattendedSessionId, clone.UnattendedSessionId);
        Assert.IsFalse(string.IsNullOrEmpty(clone.AccessKey));
        Assert.AreNotEqual(original.AccessKey, clone.AccessKey);
    }
}
