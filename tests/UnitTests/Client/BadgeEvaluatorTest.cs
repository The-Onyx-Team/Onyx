using JetBrains.Annotations;
using Onyx.App.Shared.Services.Community;
using Onyx.App.Shared.Services.Goals;
using Onyx.Collector.Core.Crypto;
using Onyx.Data.ApiSchema;
using Shouldly;
using Xunit;

namespace UnitTests.Client;

[TestSubject(typeof(BadgeEvaluator))]
public class BadgeEvaluatorTest
{
    private static readonly TimeZoneInfo s_Zone = TimeZoneInfo.Utc;
    private static readonly DateOnly s_Today = new(2026, 11, 25); // a Wednesday
    private static readonly DateOnly s_Monday = new(2026, 11, 23);

    private static UsageDto Use(DateOnly day, int minutes, int hour = 12) => new()
    {
        AppId = 1, AppName = "Instagram", Category = "Social", DeviceId = 1, DeviceName = "Phone",
        Date = day.ToDateTime(new TimeOnly(hour, 0), DateTimeKind.Utc), TimeSpan = TimeSpan.FromMinutes(minutes)
    };

    private static Dictionary<string, DateOnly> Evaluate(IReadOnlyList<UsageDto> usage, params GoalSettings[] goals) =>
        BadgeEvaluator.Evaluate(usage, goals.Select(g => GoalEvaluator.Evaluate(g, usage, s_Zone, s_Today)).ToList(), s_Zone, s_Today)
            .ToDictionary(b => b.Id, b => b.EarnedOn);

    private static IEnumerable<DateOnly> Days(DateOnly from, int count) => Enumerable.Range(0, count).Select(from.AddDays);

    [Fact]
    public void FirstWeek_IsEarnedOnTheSeventhRecordedDay()
    {
        var first = s_Today.AddDays(-20);
        Evaluate(Days(first, 7).Select(d => Use(d, 120)).ToList())[BadgeCatalog.FirstWeek].ShouldBe(first.AddDays(6));
        Evaluate(Days(first, 6).Select(d => Use(d, 120)).ToList()).ShouldNotContainKey(BadgeCatalog.FirstWeek);

        // Gaps don't matter; days without time and today don't count.
        var usage = Days(first, 14).Where((_, i) => i % 2 == 0).Select(d => Use(d, 120))
            .Append(Use(s_Today.AddDays(-1), 0))
            .Append(Use(s_Today, 30))
            .ToList();
        Evaluate(usage).ShouldContainKeyAndValue(BadgeCatalog.FirstWeek, first.AddDays(12));
        Evaluate(usage.Where(u => u.Date < first.AddDays(12).ToDateTime(TimeOnly.MinValue)).ToList())
            .ShouldNotContainKey(BadgeCatalog.FirstWeek);
    }

    [Fact]
    public void LightDay_CountsOnlyDaysThatAreOver()
    {
        // Today isn't over: 10 minutes so far says nothing.
        Evaluate([Use(s_Today, 10)]).ShouldNotContainKey(BadgeCatalog.LightDay);
        Evaluate([Use(s_Today.AddDays(-2), 59), Use(s_Today.AddDays(-1), 30)])[BadgeCatalog.LightDay]
            .ShouldBe(s_Today.AddDays(-2));
        Evaluate([Use(s_Today.AddDays(-1), 30), Use(s_Today.AddDays(-1), 40, hour: 13)])
            .ShouldNotContainKey(BadgeCatalog.LightDay);
    }

    [Fact]
    public void LightWeekAndCuttingBack_NeedFiveRecordedDaysAndAFinishedWeek()
    {
        var before = s_Monday.AddDays(-14);
        var last = s_Monday.AddDays(-7);
        var usage = Days(before, 5).Select(d => Use(d, 240))      // 20 h
            .Concat(Days(last, 5).Select(d => Use(d, 160)))         // 13 h 20 min
            .Concat(Days(s_Monday, 2).Select(d => Use(d, 10)))      // the running week doesn't count
            .ToList();

        var badges = Evaluate(usage);
        badges[BadgeCatalog.LightWeek].ShouldBe(last.AddDays(6));
        badges[BadgeCatalog.CutBack].ShouldBe(last.AddDays(6));

        // Four recorded days aren't a week.
        var thin = Days(before, 5).Select(d => Use(d, 240)).Concat(Days(last, 4).Select(d => Use(d, 60))).ToList();
        Evaluate(thin).ShouldNotContainKey(BadgeCatalog.LightWeek);
        Evaluate(thin).ShouldNotContainKey(BadgeCatalog.CutBack);

        // 10 % less isn't cutting back.
        var little = Days(before, 5).Select(d => Use(d, 240)).Concat(Days(last, 5).Select(d => Use(d, 216))).ToList();
        Evaluate(little).ShouldNotContainKey(BadgeCatalog.CutBack);
    }

    [Fact]
    public void QuietNights_NeedSevenRecordedDaysInARowWithoutNightTime()
    {
        var first = s_Today.AddDays(-10);
        Evaluate(Days(first, 7).Select(d => Use(d, 60)).ToList())[BadgeCatalog.QuietNights].ShouldBe(first.AddDays(6));

        // 2 am on the fourth day starts the count again.
        var night = Days(first, 7).Select(d => Use(d, 60)).Append(Use(first.AddDays(3), 5, hour: 2)).ToList();
        Evaluate(night).ShouldNotContainKey(BadgeCatalog.QuietNights);

        // A day without data breaks the run too.
        var gap = Days(first, 8).Where(d => d != first.AddDays(3)).Select(d => Use(d, 60)).ToList();
        Evaluate(gap).ShouldNotContainKey(BadgeCatalog.QuietNights);
    }

    [Fact]
    public void Streaks_ComeFromDailyAndWeeklyGoals()
    {
        var daily = new GoalSettings
        {
            Scope = GoalScope.Total, Period = GoalPeriod.Day, Direction = GoalDirection.AtMost, Minutes = 120,
            Since = s_Today.AddDays(-40)
        };
        var usage = Days(s_Today.AddDays(-40), 40).Select(d => Use(d, d == s_Today.AddDays(-35) ? 200 : 60)).ToList();

        var badges = Evaluate(usage, daily);
        badges[BadgeCatalog.FirstGoal].ShouldBe(s_Today);
        // Missed on day -35; 7 days in a row again on day -28, 30 on day -5.
        badges[BadgeCatalog.Streak7].ShouldBe(s_Today.AddDays(-34 + 6));
        badges[BadgeCatalog.Streak30].ShouldBe(s_Today.AddDays(-34 + 29));
        badges.ShouldNotContainKey(BadgeCatalog.Streak100);
        badges.ShouldNotContainKey(BadgeCatalog.WeeklyStreak4);

        var weekly = new GoalSettings
        {
            Scope = GoalScope.Total, Period = GoalPeriod.Week, Direction = GoalDirection.AtMost, Minutes = 20 * 60,
            Since = s_Monday.AddDays(-28)
        };
        Evaluate(usage, weekly)[BadgeCatalog.WeeklyStreak4].ShouldBe(s_Monday.AddDays(-1));
    }

    [Fact]
    public void Merge_AddsOnlyBadgesNotEarnedBefore()
    {
        var settings = new VaultSettings { Badges = [new EarnedBadge { Id = BadgeCatalog.LightDay, EarnedOn = s_Today.AddDays(-50) }] };

        var added = BadgeEvaluator.Merge(settings,
        [
            new EarnedBadge { Id = BadgeCatalog.LightDay, EarnedOn = s_Today.AddDays(-2) },
            new EarnedBadge { Id = BadgeCatalog.FirstWeek, EarnedOn = s_Today.AddDays(-1) }
        ]);

        added.Select(b => b.Id).ShouldBe([BadgeCatalog.FirstWeek]);
        settings.Badges.Count.ShouldBe(2);
        // The first time it was earned stays, though the data of that day is gone by now.
        settings.Badges.Single(b => b.Id == BadgeCatalog.LightDay).EarnedOn.ShouldBe(s_Today.AddDays(-50));
    }

    [Fact]
    public void Catalogue_IdsAreValidAndUnique()
    {
        BadgeCatalog.All.Select(b => b.Id).ShouldBeUnique();
        BadgeCatalog.All.ShouldAllBe(b => Badges.IsValidId(b.Id) && Badges.EventOf(b.Id) == null);
        BadgeCatalog.Get(Badges.ForEvent(4), "No TikTok").Title.ShouldBe("No TikTok");
        BadgeCatalog.Get("from-the-future").Title.ShouldBe("from-the-future");
    }
}
