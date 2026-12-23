using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Server.Services;
using System;

namespace Monitaris.Server.Tests;

[TestClass]
public class ExpiringTokenServiceTests
{
    [TestMethod]
    public void Token_KeepsTheDevicesItWasIssuedTo()
    {
        var service = new ExpiringTokenService();
        var secret = service.GetToken(DateTimeOffset.Now.AddMinutes(5), ["device-a", "device-b"]);

        Assert.IsTrue(service.TryGetToken(secret, out var token));
        Assert.IsNotNull(token.DeviceIds);
        Assert.IsTrue(token.DeviceIds!.Contains("device-a"));
        Assert.IsTrue(token.DeviceIds.Contains("DEVICE-B"));
        Assert.IsFalse(token.DeviceIds.Contains("device-c"));
    }

    [TestMethod]
    public void Token_WithoutDevices_HasNoDevices()
    {
        var service = new ExpiringTokenService();
        var secret = service.GetToken(DateTimeOffset.Now.AddMinutes(5));

        Assert.IsTrue(service.TryGetToken(secret, out var token));
        Assert.IsNull(token.DeviceIds);
    }

    [TestMethod]
    public void UnknownToken_IsRejected()
    {
        var service = new ExpiringTokenService();

        Assert.IsFalse(service.TryGetToken("nao-existe", out _));
        Assert.IsFalse(service.TryGetToken(string.Empty, out _));
        Assert.IsFalse(service.TryGetExpiration("nao-existe", out _));
    }
}
