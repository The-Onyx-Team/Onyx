using JetBrains.Annotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Onyx.App.Web.Api;
using Onyx.App.Web.Services;
using Onyx.Data.ApiSchema;
using Onyx.Data.DataBaseSchema;
using Shouldly;
using Xunit;

namespace UnitTests.Api;

[TestSubject(typeof(CommunityEndpoints))]
public class CommunityEndpointsTest : IDisposable
{
    private readonly TestDatabase m_Test = new();
    private ApplicationDbContext Db => m_Test.Db;
    private readonly FakeTimeProvider m_Time = new(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
    private static readonly DateOnly s_Today = new(2026, 12, 7);

    // alice runs the server.
    private static readonly Options s_Options = new(new OnyxServerOptions { Admins = [" ALICE@example.com "] });

    public void Dispose() => m_Test.Dispose();

    private sealed class Options(OnyxServerOptions value) : IOptionsSnapshot<OnyxServerOptions>
    {
        public OnyxServerOptions Value => value;
        public OnyxServerOptions Get(string? name) => value;
    }

    private async Task<CommunityDto> GetAsync(string user) =>
        (await CommunityEndpoints.GetAsync(Db, TestDatabase.As(user), s_Options, m_Time))
        .ShouldBeOfType<Ok<CommunityDto>>().Value!;

    private Task<IResult> PutProfileAsync(string user, params BadgeDto[] badges) =>
        CommunityEndpoints.PutProfileAsync(new PublicProfileDto([..badges]), Db, TestDatabase.As(user), m_Time);

    private static SaveEventDto NoTikTok(DateOnly start, DateOnly end) =>
        new("No TikTok", "A month without it", start, end, EventRuleDto.Empty with { AppNames = ["TikTok"], Websites = ["WWW.TikTok.com"] });

    private async Task<int> CreateEventAsync(SaveEventDto dto) =>
        (await CommunityEndpoints.CreateEventAsync(dto, Db, TestDatabase.As("alice"), s_Options, m_Time))
        .ShouldBeOfType<Created<CommunityEventDto>>().Value!.Id;

    [Fact]
    public async Task Leaderboard_ShowsOnlyWhoAgreed_WithSharedRanks()
    {
        (await GetAsync("alice")).Leaderboard.ShouldBeEmpty();

        await PutProfileAsync("alice", new BadgeDto("light-day", s_Today), new BadgeDto("first-week", s_Today.AddDays(-3)));
        await PutProfileAsync("bob", new BadgeDto("light-day", s_Today), new BadgeDto("quiet-nights", s_Today));
        await PutProfileAsync("carol", new BadgeDto("light-day", s_Today));

        var community = await GetAsync("carol");
        community.Members.ShouldBe(3);
        community.PublicProfiles.ShouldBe(3);
        community.BadgesShown.ShouldBe(5);
        community.Leaderboard.Select(e => e.Rank).ShouldBe([1, 1, 3]);
        community.Leaderboard.Single(e => e.IsMe).UserName.ShouldBe("carol");
        community.MyRank.ShouldBe(3);
        community.IsAdmin.ShouldBeFalse();
        (await GetAsync("alice")).IsAdmin.ShouldBeTrue();

        (await CommunityEndpoints.DeleteProfileAsync(Db, TestDatabase.As("bob"))).ShouldBeOfType<NoContent>();
        (await GetAsync("bob")).MyProfile.ShouldBeNull();
        (await GetAsync("bob")).Leaderboard.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Profile_RefusesInvalidBadges_AndKeepsEventBadgesOnlyForCompletedEvents()
    {
        (await PutProfileAsync("bob", new BadgeDto("Light Day", s_Today))).ShouldBeOfType<BadRequest<string>>();
        (await PutProfileAsync("bob", new BadgeDto("light-day", s_Today.AddDays(5)))).ShouldBeOfType<BadRequest<string>>();

        var id = await CreateEventAsync(NoTikTok(s_Today.AddDays(-30), s_Today.AddDays(-1)));
        // Not taken part: the event badge is dropped, and duplicates count once.
        var shown = (await PutProfileAsync("bob", new BadgeDto(Badges.ForEvent(id), s_Today, "Made up"),
                new BadgeDto("light-day", s_Today), new BadgeDto("light-day", s_Today.AddDays(-2))))
            .ShouldBeOfType<Ok<PublicProfileDto>>().Value!;
        shown.Badges.ShouldBe([new BadgeDto("light-day", s_Today.AddDays(-2))]);

        Db.EventParticipants.Add(new()
        {
            EventId = id, UserId = "bob", Status = (int)EventStatus.Completed, DaysMet = 30,
            JoinedAt = m_Time.GetUtcNow().UtcDateTime, UpdatedAt = m_Time.GetUtcNow().UtcDateTime
        });
        await Db.SaveChangesAsync();
        await PutProfileAsync("bob", new BadgeDto(Badges.ForEvent(id), s_Today, "Made up"));

        // The server names event badges after their event.
        (await GetAsync("carol")).Leaderboard.Single().Badges.Single().ShouldBe(new BadgeDto(Badges.ForEvent(id), s_Today, "No TikTok"));
    }

    [Fact]
    public async Task Profile_LeavesOutBadgesTheServerDoesNotKnow()
    {
        var made = Enumerable.Range(1, Badges.MaxPerProfile - 1).Select(i => new BadgeDto($"a{i}", s_Today)).ToArray();
        var shown = (await PutProfileAsync("carol", [..made, new BadgeDto("light-day", s_Today)]))
            .ShouldBeOfType<Ok<PublicProfileDto>>().Value!;

        shown.Badges.Select(b => b.Id).ShouldBe(["light-day"]);
        (await GetAsync("carol")).Leaderboard.Single().BadgeCount.ShouldBe(1);
    }

    [Fact]
    public async Task Events_OnlyAdminsManageThem()
    {
        (await CommunityEndpoints.CreateEventAsync(NoTikTok(s_Today, s_Today.AddDays(30)), Db, TestDatabase.As("bob"), s_Options, m_Time))
            .ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(403);

        var id = await CreateEventAsync(NoTikTok(s_Today, s_Today.AddDays(30)));
        var e = (await GetAsync("bob")).Events.Single();
        e.Rule.Websites.ShouldBe(["tiktok.com"]);
        e.CreatedBy.ShouldBe("alice");

        (await CommunityEndpoints.UpdateEventAsync(id, NoTikTok(s_Today, s_Today.AddDays(10)), Db, TestDatabase.As("bob"), s_Options))
            .ShouldBeOfType<ProblemHttpResult>();
        (await CommunityEndpoints.DeleteEventAsync(id, Db, TestDatabase.As("bob"), s_Options, m_Time)).ShouldBeOfType<ProblemHttpResult>();
        (await CommunityEndpoints.UpdateEventAsync(id, NoTikTok(s_Today, s_Today.AddDays(10)) with { Title = " Shorter " }, Db,
            TestDatabase.As("alice"), s_Options)).ShouldBeOfType<NoContent>();
        (await GetAsync("bob")).Events.Single().Title.ShouldBe("Shorter");
    }

    [Theory]
    [InlineData("", 0, 10, 0)]
    [InlineData("Fine", 5, 4, 0)]
    [InlineData("Fine", 0, 92, 0)]
    [InlineData("Fine", 0, 10, -1)]
    [InlineData("Fine", 0, 10, 1441)]
    public void Validate_RefusesBrokenEvents(string title, int startOffset, int endOffset, int minutes)
    {
        var dto = new SaveEventDto(title, null, s_Today.AddDays(startOffset), s_Today.AddDays(endOffset),
            EventRuleDto.Empty with { MaxMinutesPerDay = minutes });
        CommunityEndpoints.Validate(dto).ShouldNotBeNull();
        CommunityEndpoints.Validate(NoTikTok(s_Today, s_Today.AddDays(91))).ShouldBeNull();
        CommunityEndpoints.Validate(NoTikTok(s_Today, s_Today) with { Rule = EventRuleDto.Empty with { Websites = ["not a domain"] } })
            .ShouldNotBeNull();
    }

    [Fact]
    public async Task TakingPart_JoinReportLeave()
    {
        var id = await CreateEventAsync(NoTikTok(s_Today.AddDays(-6), s_Today));
        var bob = TestDatabase.As("bob");

        (await CommunityEndpoints.JoinAsync(id, Db, bob, m_Time)).ShouldBeOfType<NoContent>();
        (await CommunityEndpoints.JoinAsync(id, Db, bob, m_Time)).ShouldBeOfType<NoContent>();
        (await CommunityEndpoints.JoinAsync(999, Db, bob, m_Time)).ShouldBeOfType<NotFound>();
        (await GetAsync("bob")).Events.Single().Mine!.Status.ShouldBe(EventStatus.Joined);

        (await CommunityEndpoints.PutStatusAsync(id, new EventStatusDto(EventStatus.OnTrack, 6), Db, bob, m_Time)).ShouldBeOfType<NoContent>();
        (await CommunityEndpoints.PutStatusAsync(id, new EventStatusDto(EventStatus.OnTrack, 8), Db, bob, m_Time)).ShouldBeOfType<BadRequest<string>>();
        // Carol didn't join.
        (await CommunityEndpoints.PutStatusAsync(id, new EventStatusDto(EventStatus.OnTrack, 1), Db, TestDatabase.As("carol"), m_Time))
            .ShouldBeOfType<NotFound>();

        var community = await GetAsync("carol");
        community.Events.Single().Participants.ShouldBe(1);
        community.Events.Single().OnTrack.ShouldBe(1);
        community.Events.Single().Mine.ShouldBeNull();

        // Completed once the last day has begun everywhere; joining closes a day after the end.
        m_Time.Advance(TimeSpan.FromDays(1));
        (await CommunityEndpoints.PutStatusAsync(id, new EventStatusDto(EventStatus.Completed, 7), Db, bob, m_Time)).ShouldBeOfType<NoContent>();
        m_Time.Advance(TimeSpan.FromDays(1));
        (await CommunityEndpoints.JoinAsync(id, Db, TestDatabase.As("carol"), m_Time)).ShouldBeOfType<BadRequest<string>>();

        (await CommunityEndpoints.LeaveAsync(id, Db, bob)).ShouldBeOfType<NoContent>();
        (await GetAsync("bob")).Events.Single().Participants.ShouldBe(0);
    }

    [Fact]
    public async Task Completed_IsRefusedBeforeTheLastDay()
    {
        var id = await CreateEventAsync(NoTikTok(s_Today.AddDays(-6), s_Today.AddDays(1)));
        var bob = TestDatabase.As("bob");
        await CommunityEndpoints.JoinAsync(id, Db, bob, m_Time);
        (await CommunityEndpoints.PutStatusAsync(id, new EventStatusDto(EventStatus.Completed, 8), Db, bob, m_Time))
            .ShouldBeOfType<BadRequest<string>>();

        // The last day is first over at 10:00 UTC (in UTC+14).
        m_Time.SetUtcNow(new DateTimeOffset(2026, 12, 8, 9, 59, 0, TimeSpan.Zero));
        (await CommunityEndpoints.PutStatusAsync(id, new EventStatusDto(EventStatus.Completed, 8), Db, bob, m_Time))
            .ShouldBeOfType<BadRequest<string>>();
        m_Time.SetUtcNow(new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero));
        (await CommunityEndpoints.PutStatusAsync(id, new EventStatusDto(EventStatus.Completed, 8), Db, bob, m_Time))
            .ShouldBeOfType<NoContent>();
    }

    [Theory]
    [InlineData(EventStatus.Failed)]
    [InlineData(EventStatus.Completed)]
    public async Task AFinalResult_DoesNotChange(EventStatus final)
    {
        var id = await CreateEventAsync(NoTikTok(s_Today.AddDays(-6), s_Today.AddDays(-1)));
        var bob = TestDatabase.As("bob");
        await CommunityEndpoints.JoinAsync(id, Db, bob, m_Time);
        (await CommunityEndpoints.PutStatusAsync(id, new EventStatusDto(final, 3), Db, bob, m_Time)).ShouldBeOfType<NoContent>();

        var other = final == EventStatus.Failed ? EventStatus.Completed : EventStatus.Failed;
        (await CommunityEndpoints.PutStatusAsync(id, new EventStatusDto(other, 6), Db, bob, m_Time))
            .ShouldBeOfType<Conflict<string>>();
        (await GetAsync("bob")).Events.Single().Mine!.Status.ShouldBe(final);
    }

    [Fact]
    public async Task DeletingAnEvent_KeepsTheBadgesOfWhoCompletedIt()
    {
        var id = await CreateEventAsync(NoTikTok(s_Today.AddDays(-6), s_Today.AddDays(-1)));
        var bob = TestDatabase.As("bob");
        await CommunityEndpoints.JoinAsync(id, Db, bob, m_Time);
        await CommunityEndpoints.JoinAsync(id, Db, TestDatabase.As("carol"), m_Time);
        await CommunityEndpoints.PutStatusAsync(id, new EventStatusDto(EventStatus.Completed, 6), Db, bob, m_Time);

        (await CommunityEndpoints.DeleteEventAsync(id, Db, TestDatabase.As("alice"), s_Options, m_Time)).ShouldBeOfType<NoContent>();
        (await CommunityEndpoints.DeleteEventAsync(id, Db, TestDatabase.As("alice"), s_Options, m_Time)).ShouldBeOfType<NotFound>();

        // No longer listed or open, but bob's badge still counts, with the event's title.
        (await GetAsync("bob")).Events.ShouldBeEmpty();
        (await CommunityEndpoints.JoinAsync(id, Db, TestDatabase.As("carol"), m_Time)).ShouldBeOfType<NotFound>();
        Db.EventParticipants.Select(p => p.UserId).ShouldBe(["bob"]);
        await PutProfileAsync("bob", new BadgeDto(Badges.ForEvent(id), s_Today));
        (await GetAsync("bob")).MyProfile!.Badges.Single().ShouldBe(new BadgeDto(Badges.ForEvent(id), s_Today, "No TikTok"));

        // Once the last participant leaves, the event is gone.
        await CommunityEndpoints.LeaveAsync(id, Db, bob);
        Db.CommunityEvents.Count().ShouldBe(0);
    }

    [Fact]
    public async Task DeletingAnEventOrAUser_RemovesTheirParticipations()
    {
        var id = await CreateEventAsync(NoTikTok(s_Today, s_Today.AddDays(5)));
        await CommunityEndpoints.JoinAsync(id, Db, TestDatabase.As("bob"), m_Time);
        await CommunityEndpoints.JoinAsync(id, Db, TestDatabase.As("carol"), m_Time);
        await PutProfileAsync("carol", new BadgeDto("light-day", s_Today));

        Db.Users.Remove(Db.Users.Single(u => u.Id == "carol"));
        await Db.SaveChangesAsync();
        Db.EventParticipants.Count().ShouldBe(1);
        Db.PublicProfiles.Count().ShouldBe(0);

        (await CommunityEndpoints.DeleteEventAsync(id, Db, TestDatabase.As("alice"), s_Options, m_Time)).ShouldBeOfType<NoContent>();
        Db.EventParticipants.Count().ShouldBe(0);
        Db.CommunityEvents.Count().ShouldBe(0);
    }

    [Fact]
    public async Task PersonalData_ListsBadgesAndEvents()
    {
        var id = await CreateEventAsync(NoTikTok(s_Today, s_Today.AddDays(5)));
        await CommunityEndpoints.JoinAsync(id, Db, TestDatabase.As("bob"), m_Time);

        var none = await CommunityEndpoints.PersonalDataAsync(Db, "bob");
        none.Badges.ShouldBeNull();
        none.Events.Single().Title.ShouldBe("No TikTok");

        await PutProfileAsync("bob", new BadgeDto("light-day", s_Today));
        (await CommunityEndpoints.PersonalDataAsync(Db, "bob")).Badges!.Single().Id.ShouldBe("light-day");
    }
}
