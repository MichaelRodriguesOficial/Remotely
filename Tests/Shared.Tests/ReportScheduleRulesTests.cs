using Monitaris.Shared.Entities;
using Monitaris.Shared.Models;
using System;

namespace Monitaris.Shared.Tests;

[TestClass]
public class ReportScheduleRulesTests
{
    private static readonly TimeSpan Brt = TimeSpan.FromHours(-3);

    [TestMethod]
    public void NextRun_DailyWeeklyMonthly()
    {
        // Sexta, 04/12/2026 10:00.
        var now = new DateTimeOffset(2026, 12, 4, 10, 0, 0, Brt);

        var daily = new ReportSchedule { Frequency = ReportFrequencies.Daily, Hour = 8 };
        Assert.AreEqual(new DateTimeOffset(2026, 12, 5, 8, 0, 0, Brt), ReportScheduleRules.NextRun(daily, now));
        daily.Hour = 18;
        Assert.AreEqual(new DateTimeOffset(2026, 12, 4, 18, 0, 0, Brt), ReportScheduleRules.NextRun(daily, now));

        var weekly = new ReportSchedule { Frequency = ReportFrequencies.Weekly, Day = 1, Hour = 8 };
        Assert.AreEqual(new DateTimeOffset(2026, 12, 7, 8, 0, 0, Brt), ReportScheduleRules.NextRun(weekly, now));

        var monthly = new ReportSchedule { Frequency = ReportFrequencies.Monthly, Day = 1, Hour = 7 };
        Assert.AreEqual(new DateTimeOffset(2027, 1, 1, 7, 0, 0, Brt), ReportScheduleRules.NextRun(monthly, now));
    }

    [TestMethod]
    public void Validate_NeedsChannel()
    {
        var schedule = new ReportSchedule { Name = "Inventário", Kind = ReportKinds.Inventory, Frequency = ReportFrequencies.Weekly, Day = 1, Hour = 8 };
        Assert.IsNotNull(ReportScheduleRules.Validate(schedule));
        schedule.EmailTo = "ti@empresa.com.br";
        Assert.IsNull(ReportScheduleRules.Validate(schedule));
        schedule.Day = 9;
        Assert.IsNotNull(ReportScheduleRules.Validate(schedule));
        schedule.Day = 1;
        schedule.WebhookUrl = "ftp://x";
        Assert.IsNotNull(ReportScheduleRules.Validate(schedule));
    }

    [TestMethod]
    public void PeriodStart_SinceLastRunOrFrequency()
    {
        var now = new DateTimeOffset(2026, 12, 4, 8, 0, 0, Brt);
        var schedule = new ReportSchedule { Frequency = ReportFrequencies.Weekly };
        Assert.AreEqual(now.AddDays(-7), ReportScheduleRules.PeriodStart(schedule, now));
        schedule.LastRunAt = now.AddDays(-3);
        Assert.AreEqual(now.AddDays(-3), ReportScheduleRules.PeriodStart(schedule, now));
        Assert.AreEqual("Toda segunda-feira às 08h", ReportScheduleRules.Describe(new ReportSchedule { Frequency = ReportFrequencies.Weekly, Day = 1, Hour = 8 }));
        Assert.AreEqual("Todo domingo às 20h", ReportScheduleRules.Describe(new ReportSchedule { Frequency = ReportFrequencies.Weekly, Day = 0, Hour = 20 }));
    }
}
