using Monitaris.Shared.Models;
using System;
using System.Collections.Generic;

namespace Monitaris.Shared.Tests;

[TestClass]
public class ComplianceRulesTests
{
    private static ComplianceCheck Check(string status) => new() { Key = "x", Status = status };

    [TestMethod]
    public void Score_CountsWarningAsHalfAndIgnoresUnknown()
    {
        var checks = new List<ComplianceCheck>
        {
            Check(ComplianceStatuses.Ok),
            Check(ComplianceStatuses.Ok),
            Check(ComplianceStatuses.Warning),
            Check(ComplianceStatuses.Fail),
            Check(ComplianceStatuses.Unknown)
        };

        Assert.AreEqual(63, ComplianceRules.Score(checks));
        Assert.AreEqual(0, ComplianceRules.Score([Check(ComplianceStatuses.Unknown)]));
        Assert.AreEqual(100, ComplianceRules.Score([Check(ComplianceStatuses.Ok)]));
    }

    [TestMethod]
    public void Overall_WorstStatusWins()
    {
        Assert.AreEqual(ComplianceStatuses.Fail, ComplianceRules.Overall([Check(ComplianceStatuses.Ok), Check(ComplianceStatuses.Fail)]));
        Assert.AreEqual(ComplianceStatuses.Warning, ComplianceRules.Overall([Check(ComplianceStatuses.Ok), Check(ComplianceStatuses.Warning)]));
        Assert.AreEqual(ComplianceStatuses.Ok, ComplianceRules.Overall([Check(ComplianceStatuses.Ok), Check(ComplianceStatuses.Unknown)]));
        Assert.AreEqual(ComplianceStatuses.Unknown, ComplianceRules.Overall([]));
    }

    [TestMethod]
    public void Updates_ThresholdsByAge()
    {
        var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        Assert.AreEqual(ComplianceStatuses.Ok, ComplianceRules.Updates(now.AddDays(-10), now).Status);
        Assert.AreEqual(ComplianceStatuses.Warning, ComplianceRules.Updates(now.AddDays(-45), now).Status);
        Assert.AreEqual(ComplianceStatuses.Fail, ComplianceRules.Updates(now.AddDays(-90), now).Status);
        Assert.AreEqual(ComplianceStatuses.Unknown, ComplianceRules.Updates(null, now).Status);
        StringAssert.Contains(ComplianceRules.Updates(now.AddDays(-3), now, 4).Detail, "4 pendente");
    }

    [TestMethod]
    public void ParseProductState_DefenderStates()
    {
        // 0x061100: ligado e em dia; 0x060100: desligado; 0x061110: ligado, definições antigas.
        Assert.AreEqual((true, true), ComplianceRules.ParseProductState(0x061100));
        Assert.AreEqual((false, true), ComplianceRules.ParseProductState(0x060100));
        Assert.AreEqual((true, false), ComplianceRules.ParseProductState(0x061110));
    }

    [TestMethod]
    public void IsRecoveryPassword_Format()
    {
        Assert.IsTrue(ComplianceRules.IsRecoveryPassword("123456-123456-123456-123456-123456-123456-123456-123456"));
        Assert.IsFalse(ComplianceRules.IsRecoveryPassword("123456-123456"));
        Assert.IsFalse(ComplianceRules.IsRecoveryPassword("abcdef-123456-123456-123456-123456-123456-123456-123456"));
        Assert.IsFalse(ComplianceRules.IsRecoveryPassword(null));
    }

    [TestMethod]
    public void Report_ComputesScoreAndOverall()
    {
        var report = new DeviceComplianceReport { Checks = [Check(ComplianceStatuses.Ok), Check(ComplianceStatuses.Fail)] };
        Assert.AreEqual(50, report.Score);
        Assert.AreEqual(ComplianceStatuses.Fail, report.Overall);
        Assert.AreEqual("fa-solid fa-lock", ComplianceKeys.Icon(ComplianceKeys.BitLocker));
    }
}
