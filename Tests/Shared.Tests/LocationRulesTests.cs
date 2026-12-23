using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Shared.Models;

namespace Monitaris.Shared.Tests;

[TestClass]
public class LocationRulesTests
{
    [TestMethod]
    public void ParseWatcherOutput_Ok()
    {
        var reading = LocationRules.ParseWatcherOutput("Carregando...\r\nOK -7.4312 -34.9123 14.5\r\n", 0);
        Assert.IsTrue(reading.Ok);
        Assert.AreEqual(-7.4312, reading.Latitude, 1e-9);
        Assert.AreEqual(-34.9123, reading.Longitude, 1e-9);
        Assert.AreEqual(14.5, reading.AccuracyMeters!.Value, 1e-9);
    }

    [TestMethod]
    public void ParseWatcherOutput_Failures()
    {
        Assert.IsTrue(LocationRules.ParseWatcherOutput("DENIED", 2).ServiceOff);
        Assert.IsFalse(LocationRules.ParseWatcherOutput("UNKNOWN NoData", 3).Ok);
        Assert.IsFalse(LocationRules.ParseWatcherOutput("OK 0 0 10", 0).Ok, "0,0 é a posição vazia do Windows.");
        Assert.IsFalse(LocationRules.ParseWatcherOutput("OK 120 10 10", 0).Ok);
        Assert.IsNull(LocationRules.ParseWatcherOutput("OK 10 10 NaN", 0).AccuracyMeters);
        StringAssert.Contains(LocationRules.ParseWatcherOutput("ERRO falhou", 1).Error, "falhou");
    }

    [TestMethod]
    [DataRow("10.1.2.3", true)]
    [DataRow("172.20.0.1", true)]
    [DataRow("192.168.0.10", true)]
    [DataRow("127.0.0.1", true)]
    [DataRow("100.64.1.1", true)]
    [DataRow("::1", true)]
    [DataRow("fe80::1", true)]
    [DataRow("::ffff:192.168.1.1", true)]
    [DataRow("", true)]
    [DataRow("8.8.8.8", false)]
    [DataRow("177.10.20.30", false)]
    [DataRow("2804:14c::1", false)]
    public void IsPrivateIp(string ip, bool expected)
    {
        Assert.AreEqual(expected, LocationRules.IsPrivateIp(ip));
    }

    [TestMethod]
    public void Urls_UseDotAsDecimalSeparator()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("pt-BR");
        try
        {
            Assert.AreEqual("https://www.google.com/maps/search/?api=1&query=-7.43,-34.91", LocationRules.GoogleMapsUrl(-7.43, -34.91));
            StringAssert.Contains(LocationRules.OpenStreetMapUrl(-7.43, -34.91), "mlat=-7.43&mlon=-34.91");
            Assert.AreEqual("7.43°S 34.91°O", LocationRules.Coordinates(-7.43, -34.91));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [TestMethod]
    public void LostModeNotice_AddsContactAndStripsControlChars()
    {
        var (caption, text) = LocationRules.LostModeNotice("Achou?\nLigue.", "(11) 4000-0000");
        Assert.AreEqual("Computador perdido", caption);
        Assert.AreEqual("Achou?Ligue. Contato: (11) 4000-0000", text);
        StringAssert.Contains(LocationRules.LostModeNotice(null, null).Text, "perdido");
    }
}
