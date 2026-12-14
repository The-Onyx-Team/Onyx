using JetBrains.Annotations;
using Onyx.App.Shared.Services.Community;
using Onyx.Collector.Core.Crypto;
using Onyx.Data.ApiSchema;
using Shouldly;
using Xunit;

namespace UnitTests.Client;

[TestSubject(typeof(CommunityService))]
public class CommunityServiceTest
{
    private static readonly DateOnly s_Today = new(2026, 12, 7);
    private static readonly DateTime s_Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

    private static CommunityEventDto Event(int id, DateOnly start, EventStatus? mine) =>
        new(id, "Event", null, start, start.AddDays(30), EventRuleDto.Empty, "admin", 1, 0, 0, 0,
            mine is { } status ? new EventParticipationDto(s_Now, status, 0, s_Now) : null);

    private static CommunityDto Community(PublicProfileDto? profile, params CommunityEventDto[] events) =>
        new(1, 1, 0, false, profile, profile is null ? null : 1, [], [..events]);

    private static PublicProfileDto Profile(params string[] ids) => new([..ids.Select(id => new BadgeDto(id, s_Today))]);

    private static List<EarnedBadge> Earned(params string[] ids) =>
        [..ids.Select(id => new EarnedBadge { Id = id, EarnedOn = s_Today })];

    [Fact]
    public void SameBadges_ComparesWhatTheServerWouldAccept()
    {
        var left = Event(1, s_Today.AddDays(-60), null);
        var done = Event(2, s_Today.AddDays(-60), EventStatus.Completed);

        // Nothing published yet
        CommunityService.SameBadges(Community(null), new HashSet<int>(), Earned("light-day")).ShouldBeFalse();
        CommunityService.SameBadges(Community(Profile("light-day")), new HashSet<int>(), Earned("light-day")).ShouldBeTrue();
        CommunityService.SameBadges(Community(Profile("light-day")), new HashSet<int>(), Earned("light-day", "cut-back"))
            .ShouldBeFalse();
        // A badge of a newer version and the badge of an event the user left are dropped by the server.
        CommunityService.SameBadges(Community(Profile("light-day"), left), new HashSet<int>(),
            Earned("light-day", "future-badge", Badges.ForEvent(1))).ShouldBeTrue();
        // A completed event's badge belongs on the profile.
        CommunityService.SameBadges(Community(Profile("light-day"), done), new HashSet<int> { 2 },
            Earned("light-day", Badges.ForEvent(2))).ShouldBeFalse();
        // A deleted event (not listed): its badge counts as it is on the profile.
        CommunityService.SameBadges(Community(Profile("light-day", Badges.ForEvent(9))), new HashSet<int>(),
            Earned("light-day", Badges.ForEvent(9))).ShouldBeTrue();
        CommunityService.SameBadges(Community(Profile("light-day")), new HashSet<int>(),
            Earned("light-day", Badges.ForEvent(9))).ShouldBeTrue();
    }

    [Fact]
    public void LoadFrom_CoversOlderEventsWithoutAFinalResult()
    {
        var usual = s_Today.AddDays(-CommunityService.LoadDays);
        var old = s_Today.AddDays(-200);

        CommunityService.LoadFrom([], s_Today).ShouldBe(usual);
        CommunityService.LoadFrom([Event(1, old, EventStatus.OnTrack)], s_Today).ShouldBe(old);
        CommunityService.LoadFrom([Event(1, old, EventStatus.Joined)], s_Today).ShouldBe(old);
        CommunityService.LoadFrom([Event(1, old, EventStatus.Completed), Event(2, old, EventStatus.Failed)], s_Today)
            .ShouldBe(usual);
        CommunityService.LoadFrom([Event(1, old, null)], s_Today).ShouldBe(usual);
    }

    [Fact]
    public void TheCatalog_IsWhatTheServerKnows() =>
        BadgeCatalog.All.Select(b => b.Id).ToHashSet().SetEquals(Badges.Known).ShouldBeTrue();
}
