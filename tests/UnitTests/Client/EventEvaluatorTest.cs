using JetBrains.Annotations;
using Onyx.App.Shared.Services.Community;
using Onyx.Data.ApiSchema;
using Shouldly;
using Xunit;

namespace UnitTests.Client;

[TestSubject(typeof(EventEvaluator))]
public class EventEvaluatorTest
{
    private static readonly TimeZoneInfo s_Zone = TimeZoneInfo.Utc;
    private static readonly DateOnly s_Today = new(2026, 12, 7);
    private static readonly Dictionary<int, string?> s_Platforms = new() { [1] = "Android", [2] = "Linux" };

    private static UsageDto Use(DateOnly day, int minutes, string app = "TikTok", string? identifier = "android:com.zhiliangapp.musically",
        string? domain = null, string? category = "Social", int device = 1, string? websiteApp = null) => new()
    {
        AppId = 1, AppName = app, AppIdentifier = identifier, Domain = domain, Category = category, WebsiteApp = websiteApp,
        DeviceId = device, DeviceName = "Phone", Date = day.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc),
        TimeSpan = TimeSpan.FromMinutes(minutes)
    };

    private static CommunityEventDto Event(DateOnly start, DateOnly end, EventRuleDto rule) =>
        new(1, "No TikTok", null, start, end, rule, "admin", 1, 0, 0, 0, null);

    private static readonly EventRuleDto s_NoTikTok = EventRuleDto.Empty with
    {
        AppNames = ["TikTok"], Websites = ["tiktok.com"], MaxMinutesPerDay = 0
    };

    [Fact]
    public void Matches_AnyEntryOfTheRule()
    {
        bool M(EventRuleDto rule, UsageDto usage) => EventEvaluator.Matches(rule, usage, s_Platforms);
        var day = s_Today;

        M(EventRuleDto.Empty, Use(day, 5, "Firefox")).ShouldBeTrue();
        M(s_NoTikTok, Use(day, 5, "tiktok")).ShouldBeTrue();
        M(s_NoTikTok, Use(day, 5, "Firefox", "linux:firefox", domain: "www.tiktok.com", category: "Browsing")).ShouldBeTrue();
        M(s_NoTikTok, Use(day, 5, "Firefox", "linux:firefox", domain: "nottiktok.com")).ShouldBeFalse();
        // A website the user linked to the app counts for it.
        M(s_NoTikTok, Use(day, 5, "Firefox", "linux:firefox", domain: "tt.example", websiteApp: "TikTok")).ShouldBeTrue();
        M(EventRuleDto.Empty with { Apps = ["ANDROID:com.zhiliangapp.musically"] }, Use(day, 5, "Douyin")).ShouldBeTrue();
        M(EventRuleDto.Empty with { Categories = ["social"] }, Use(day, 5, "Instagram")).ShouldBeTrue();
        M(EventRuleDto.Empty with { Categories = ["Games"] }, Use(day, 5, "Instagram")).ShouldBeFalse();
        M(EventRuleDto.Empty with { Platforms = ["android"] }, Use(day, 5, "Firefox", device: 1)).ShouldBeTrue();
        M(EventRuleDto.Empty with { Platforms = ["Android"] }, Use(day, 5, "Firefox", device: 2)).ShouldBeFalse();
    }

    [Fact]
    public void Status_FollowsTheDays()
    {
        var start = s_Today.AddDays(-3);
        var e = Event(start, s_Today.AddDays(3), s_NoTikTok);
        UsageDto[] other = [Use(start, 300, "Firefox", "linux:firefox", category: "Browsing")];

        // Not started yet
        var upcoming = EventEvaluator.Evaluate(Event(s_Today.AddDays(1), s_Today.AddDays(30), s_NoTikTok), other, s_Zone, s_Today, s_Platforms);
        upcoming.Status.ShouldBe(EventStatus.Joined);
        upcoming.Days.ShouldBeEmpty();

        var onTrack = EventEvaluator.Evaluate(e, other, s_Zone, s_Today, s_Platforms);
        onTrack.Status.ShouldBe(EventStatus.OnTrack);
        onTrack.DaysMet.ShouldBe(3);
        onTrack.TotalDays.ShouldBe(7);
        onTrack.Days.Count.ShouldBe(4);

        // A minute today already fails it: the day can't end well any more.
        var failed = EventEvaluator.Evaluate(e, [..other, Use(s_Today, 1)], s_Zone, s_Today, s_Platforms);
        failed.Status.ShouldBe(EventStatus.Failed);
        failed.Today.ShouldBe(TimeSpan.FromMinutes(1));

        var done = EventEvaluator.Evaluate(e, other, s_Zone, s_Today.AddDays(4), s_Platforms);
        done.Status.ShouldBe(EventStatus.Completed);
        done.DaysMet.ShouldBe(7);
    }

    [Fact]
    public void Limit_AllowsUpToTheMinutesADay()
    {
        var e = Event(s_Today.AddDays(-2), s_Today.AddDays(-1), EventRuleDto.Empty with { MaxMinutesPerDay = 60 });
        EventEvaluator.Evaluate(e, [Use(s_Today.AddDays(-2), 60), Use(s_Today.AddDays(-1), 30)], s_Zone, s_Today, s_Platforms)
            .Status.ShouldBe(EventStatus.Completed);
        EventEvaluator.Evaluate(e, [Use(s_Today.AddDays(-2), 61)], s_Zone, s_Today, s_Platforms)
            .Status.ShouldBe(EventStatus.Failed);
    }

    [Fact]
    public void Describe_NamesWhatCounts()
    {
        EventEvaluator.Describe(s_NoTikTok).ShouldBe("TikTok, tiktok.com: none at all");
        EventEvaluator.Describe(EventRuleDto.Empty with { MaxMinutesPerDay = 90 }).ShouldBe("All screen time: at most 1 h 30 min a day");
    }
}
