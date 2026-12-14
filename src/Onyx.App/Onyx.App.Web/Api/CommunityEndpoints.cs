using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Onyx.App.Web.Services;
using Onyx.App.Web.Services.Auth;
using Onyx.Data.ApiSchema;
using Onyx.Data.DataBaseSchema;
using Onyx.Data.DataBaseSchema.TableEntities;

namespace Onyx.App.Web.Api;

/// <summary>
/// The community page for everyone signed in to this server: the badges users chose to show, a leaderboard, and
/// events (challenges) created by the server's admins (<see cref="OnyxServerOptions.Admins"/>). Badges and event
/// results are worked out on the users' devices, which can read their encrypted data; the server only stores what
/// they report. It can check one thing: an event badge needs a completed participation.
/// </summary>
public static class CommunityEndpoints
{
    /// <summary>Entries of the leaderboard.</summary>
    public const int LeaderboardSize = 50;

    /// <summary>Events end this long ago and are still listed.</summary>
    public const int PastEventDays = 120;

    public const int MaxEventDays = 92;
    public const int MaxRuleEntries = 50;

    private static readonly JsonSerializerOptions s_Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapCommunityEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/community")
            .WithTags("Community")
            .RequireAuthorization(Program.ApiPolicy);
        group.MapGet("/", GetAsync).Produces<CommunityDto>();
        group.MapPut("/profile", PutProfileAsync);
        group.MapDelete("/profile", DeleteProfileAsync);

        group.MapPost("/events", CreateEventAsync).Produces<CommunityEventDto>();
        group.MapPut("/events/{id:int}", UpdateEventAsync);
        group.MapDelete("/events/{id:int}", DeleteEventAsync);
        group.MapPost("/events/{id:int}/join", JoinAsync);
        group.MapDelete("/events/{id:int}/join", LeaveAsync);
        group.MapPut("/events/{id:int}/status", PutStatusAsync);
        return routes;
    }

    public static async Task<IResult> GetAsync(ApplicationDbContext db, CurrentUser currentUser,
        IOptionsSnapshot<OnyxServerOptions> options, TimeProvider time)
    {
        var userId = await currentUser.GetRequiredUserIdAsync();
        var email = await db.Users.Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync();

        var profiles = await db.PublicProfiles.AsNoTracking()
            .OrderByDescending(p => p.BadgeCount).ThenBy(p => p.UpdatedAt)
            .Select(p => new { p.UserId, p.User!.UserName, p.BadgeCount, p.Badges })
            .ToListAsync();

        // Competition ranking: equal counts share a rank, the next one skips (1, 2, 2, 4).
        var ranked = new List<(int Rank, string UserId, string UserName, int Count, string Badges)>(profiles.Count);
        for (var i = 0; i < profiles.Count; i++)
        {
            var rank = i > 0 && profiles[i].BadgeCount == profiles[i - 1].BadgeCount ? ranked[i - 1].Rank : i + 1;
            ranked.Add((rank, profiles[i].UserId, profiles[i].UserName ?? "–", profiles[i].BadgeCount, profiles[i].Badges));
        }

        var mine = ranked.FirstOrDefault(r => r.UserId == userId);
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var titles = await db.CommunityEvents.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.Title);

        // Event badges carry their event's title; clients can't set it.
        List<BadgeDto> Badges(string json) => ParseBadges(json)
            .Select(b => b with { Title = Onyx.Data.ApiSchema.Badges.EventOf(b.Id) is { } id ? titles.GetValueOrDefault(id) : null })
            .ToList();

        return Results.Ok(new CommunityDto(
            await db.Users.CountAsync(),
            profiles.Count,
            profiles.Sum(p => p.BadgeCount),
            options.Value.IsAdmin(email),
            mine.UserId is null ? null : new PublicProfileDto(Badges(mine.Badges)),
            mine.UserId is null ? null : mine.Rank,
            ranked.Take(LeaderboardSize)
                .Select(r => new LeaderboardEntryDto(r.Rank, r.UserName, r.Count, Badges(r.Badges), r.UserId == userId))
                .ToList(),
            await EventsAsync(db, userId, today)));
    }

    private static async Task<List<CommunityEventDto>> EventsAsync(ApplicationDbContext db, string userId, DateOnly today)
    {
        var since = today.AddDays(-PastEventDays);
        var events = await db.CommunityEvents.AsNoTracking()
            .Where(e => e.DeletedAt == null
                        && (e.EndsOn >= since || db.EventParticipants.Any(p => p.EventId == e.Id && p.UserId == userId)))
            .ToListAsync();
        var ids = events.Select(e => e.Id).ToList();
        var counts = await db.EventParticipants.AsNoTracking()
            .Where(p => ids.Contains(p.EventId))
            .GroupBy(p => new { p.EventId, p.Status })
            .Select(g => new { g.Key.EventId, g.Key.Status, Count = g.Count() })
            .ToListAsync();
        var mine = await db.EventParticipants.AsNoTracking()
            .Where(p => p.UserId == userId && ids.Contains(p.EventId))
            .ToDictionaryAsync(p => p.EventId);

        int Count(int eventId, EventStatus? status) => counts
            .Where(c => c.EventId == eventId && (status is null || c.Status == (int)status))
            .Sum(c => c.Count);

        // Running first, then upcoming, then the most recently ended.
        return events
            .OrderBy(e => e.EndsOn < today ? 2 : e.StartsOn > today ? 1 : 0)
            .ThenBy(e => e.EndsOn < today ? -e.EndsOn.DayNumber : e.StartsOn.DayNumber)
            .Select(e => ToDto(e, Count(e.Id, null), Count(e.Id, EventStatus.OnTrack), Count(e.Id, EventStatus.Completed),
                Count(e.Id, EventStatus.Failed), mine.GetValueOrDefault(e.Id)))
            .ToList();
    }

    private static CommunityEventDto ToDto(CommunityEvent e, int participants, int onTrack, int completed, int failed,
        EventParticipant? mine) => new(
        e.Id, e.Title, e.Description, e.StartsOn, e.EndsOn, ParseRule(e.Rule), e.CreatedBy,
        participants, onTrack, completed, failed,
        mine is null
            ? null
            : new EventParticipationDto(Utc(mine.JoinedAt), (EventStatus)mine.Status, mine.DaysMet, Utc(mine.UpdatedAt)));

    // Profile

    public static async Task<IResult> PutProfileAsync([FromBody] PublicProfileDto dto, ApplicationDbContext db,
        CurrentUser currentUser, TimeProvider time)
    {
        var userId = await currentUser.GetRequiredUserIdAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var tomorrow = DateOnly.FromDateTime(now).AddDays(1);
        var badges = (dto.Badges ?? [])
            .GroupBy(b => b.Id)
            .Select(g => g.OrderBy(b => b.EarnedOn).First())
            .ToList();
        if (badges.Count > Badges.MaxPerProfile)
            return Results.BadRequest($"At most {Badges.MaxPerProfile} badges.");
        if (badges.Any(b => !Badges.IsValidId(b.Id) || b.EarnedOn > tomorrow || b.EarnedOn.Year < 2000))
            return Results.BadRequest("Invalid badge.");
        // Badges this server doesn't know (a newer app) are left out, so nobody can make up badges.
        badges.RemoveAll(b => !Badges.IsAccepted(b.Id));

        // Event badges are the one kind the server can check (also of deleted events, see DeleteEventAsync).
        var eventIds = badges.Select(b => Badges.EventOf(b.Id)).OfType<int>().ToList();
        if (eventIds.Count > 0)
        {
            var completed = await db.EventParticipants
                .Where(p => p.UserId == userId && eventIds.Contains(p.EventId) && p.Status == (int)EventStatus.Completed)
                .Select(p => p.EventId)
                .ToListAsync();
            badges.RemoveAll(b => Badges.EventOf(b.Id) is { } id && !completed.Contains(id));
        }

        var profile = await db.PublicProfiles.FindAsync(userId);
        if (profile is null)
        {
            profile = new PublicProfile { UserId = userId };
            db.PublicProfiles.Add(profile);
        }

        badges = badges.Select(b => b with { Title = null }).ToList();
        profile.Badges = JsonSerializer.Serialize(badges.OrderBy(b => b.EarnedOn).ThenBy(b => b.Id, StringComparer.Ordinal), s_Json);
        profile.BadgeCount = badges.Count;
        profile.UpdatedAt = now;
        await db.SaveChangesAsync();
        return Results.Ok(new PublicProfileDto(badges));
    }

    public static async Task<IResult> DeleteProfileAsync(ApplicationDbContext db, CurrentUser currentUser)
    {
        var userId = await currentUser.GetRequiredUserIdAsync();
        await db.PublicProfiles.Where(p => p.UserId == userId).ExecuteDeleteAsync();
        return Results.NoContent();
    }

    // Events (admins)

    public static async Task<IResult> CreateEventAsync([FromBody] SaveEventDto dto, ApplicationDbContext db,
        CurrentUser currentUser, IOptionsSnapshot<OnyxServerOptions> options, TimeProvider time)
    {
        var (admin, userName) = await AdminAsync(db, currentUser, options);
        if (!admin)
            return NotAdmin();
        if (Validate(dto) is { } error)
            return Results.BadRequest(error);

        var entity = new CommunityEvent { CreatedBy = userName, CreatedAt = time.GetUtcNow().UtcDateTime };
        Apply(entity, dto);
        db.CommunityEvents.Add(entity);
        await db.SaveChangesAsync();
        return Results.Created($"/api/community/events/{entity.Id}", ToDto(entity, 0, 0, 0, 0, null));
    }

    public static async Task<IResult> UpdateEventAsync([FromRoute] int id, [FromBody] SaveEventDto dto,
        ApplicationDbContext db, CurrentUser currentUser, IOptionsSnapshot<OnyxServerOptions> options)
    {
        if (!(await AdminAsync(db, currentUser, options)).Admin)
            return NotAdmin();
        if (Validate(dto) is { } error)
            return Results.BadRequest(error);
        var entity = await db.CommunityEvents.FindAsync(id);
        if (entity is null || entity.DeletedAt is not null)
            return Results.NotFound();

        Apply(entity, dto);
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    /// <summary>
    /// Deletes an event. Badges already earned stay: if anyone completed it, the event is only marked deleted and
    /// keeps the completed participations (and its title), which their event badges need.
    /// </summary>
    public static async Task<IResult> DeleteEventAsync([FromRoute] int id, ApplicationDbContext db,
        CurrentUser currentUser, IOptionsSnapshot<OnyxServerOptions> options, TimeProvider time)
    {
        if (!(await AdminAsync(db, currentUser, options)).Admin)
            return NotAdmin();
        var entity = await db.CommunityEvents.FindAsync(id);
        if (entity is null || entity.DeletedAt is not null)
            return Results.NotFound();

        await db.EventParticipants.Where(p => p.EventId == id && p.Status != (int)EventStatus.Completed)
            .ExecuteDeleteAsync();
        if (await db.EventParticipants.AnyAsync(p => p.EventId == id))
        {
            entity.DeletedAt = time.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync();
        }
        else
        {
            await db.CommunityEvents.Where(e => e.Id == id).ExecuteDeleteAsync();
        }

        return Results.NoContent();
    }

    // Not Results.Forbid(): that would go to the cookie scheme and redirect (see Program.ApiPolicy).
    private static IResult NotAdmin() =>
        Results.Problem("Only the admins of this server can manage events.", statusCode: StatusCodes.Status403Forbidden);

    private static async Task<(bool Admin, string? UserName)> AdminAsync(ApplicationDbContext db,
        CurrentUser currentUser, IOptionsSnapshot<OnyxServerOptions> options)
    {
        var userId = await currentUser.GetRequiredUserIdAsync();
        var user = await db.Users.Where(u => u.Id == userId).Select(u => new { u.Email, u.UserName }).FirstOrDefaultAsync();
        return (options.Value.IsAdmin(user?.Email), user?.UserName);
    }

    /// <returns>A message for the admin, or null when the event is valid.</returns>
    public static string? Validate(SaveEventDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Title) || dto.Title.Trim().Length > 100)
            return "The title needs 1 to 100 characters.";
        if (dto.Description is { Length: > 2000 })
            return "The description can have at most 2000 characters.";
        if (dto.EndsOn < dto.StartsOn)
            return "The event can't end before it starts.";
        if (dto.EndsOn.DayNumber - dto.StartsOn.DayNumber + 1 > MaxEventDays)
            return $"An event can last at most {MaxEventDays} days.";
        if (dto.Rule is not { } rule)
            return "What counts is missing.";
        if (rule.MaxMinutesPerDay is < 0 or > 24 * 60)
            return "The daily limit must be between 0 and 1440 minutes.";
        List<string>[] lists = [rule.Apps, rule.AppNames, rule.Websites, rule.Categories, rule.Platforms];
        if (lists.Any(l => l is null || l.Count > MaxRuleEntries || l.Any(e => string.IsNullOrWhiteSpace(e) || e.Length > 253)))
            return $"Each list can have at most {MaxRuleEntries} entries of up to 253 characters.";
        if (rule.Websites.Any(w => WebDomain.Normalize(w) is null))
            return "A website is not valid, e.g. tiktok.com.";
        return null;
    }

    private static void Apply(CommunityEvent entity, SaveEventDto dto)
    {
        entity.Title = dto.Title.Trim();
        entity.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
        entity.StartsOn = dto.StartsOn;
        entity.EndsOn = dto.EndsOn;
        var rule = dto.Rule with
        {
            Apps = Clean(dto.Rule.Apps),
            AppNames = Clean(dto.Rule.AppNames),
            Websites = dto.Rule.Websites.Select(WebDomain.Normalize).OfType<string>().Distinct().ToList(),
            Categories = Clean(dto.Rule.Categories),
            Platforms = Clean(dto.Rule.Platforms)
        };
        entity.Rule = JsonSerializer.Serialize(rule, s_Json);
    }

    private static List<string> Clean(IEnumerable<string> values) =>
        values.Select(v => v.Trim()).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // Taking part

    public static async Task<IResult> JoinAsync([FromRoute] int id, ApplicationDbContext db, CurrentUser currentUser,
        TimeProvider time)
    {
        var userId = await currentUser.GetRequiredUserIdAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var entity = await db.CommunityEvents.FindAsync(id);
        if (entity is null || entity.DeletedAt is not null)
            return Results.NotFound();
        // One day of grace for time zones ahead of UTC.
        if (entity.EndsOn < DateOnly.FromDateTime(now).AddDays(-1))
            return Results.BadRequest("This event is over.");
        if (await db.EventParticipants.AnyAsync(p => p.EventId == id && p.UserId == userId))
            return Results.NoContent();

        db.EventParticipants.Add(new EventParticipant
        {
            EventId = id, UserId = userId, JoinedAt = now, UpdatedAt = now, Status = (int)EventStatus.Joined
        });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    public static async Task<IResult> LeaveAsync([FromRoute] int id, ApplicationDbContext db, CurrentUser currentUser)
    {
        var userId = await currentUser.GetRequiredUserIdAsync();
        await db.EventParticipants.Where(p => p.EventId == id && p.UserId == userId).ExecuteDeleteAsync();
        // A deleted event is only kept for its participants.
        if (!await db.EventParticipants.AnyAsync(p => p.EventId == id))
            await db.CommunityEvents.Where(e => e.Id == id && e.DeletedAt != null).ExecuteDeleteAsync();
        return Results.NoContent();
    }

    public static async Task<IResult> PutStatusAsync([FromRoute] int id, [FromBody] EventStatusDto dto,
        ApplicationDbContext db, CurrentUser currentUser, TimeProvider time)
    {
        var userId = await currentUser.GetRequiredUserIdAsync();
        var participant = await db.EventParticipants.Include(p => p.Event)
            .FirstOrDefaultAsync(p => p.EventId == id && p.UserId == userId);
        if (participant?.Event is not { DeletedAt: null } entity)
            return Results.NotFound();

        var now = time.GetUtcNow().UtcDateTime;
        var days = entity.EndsOn.DayNumber - entity.StartsOn.DayNumber + 1;
        if (!Enum.IsDefined(dto.Status) || dto.DaysMet < 0 || dto.DaysMet > days)
            return Results.BadRequest("Invalid status.");
        if ((EventStatus)participant.Status is EventStatus.Completed or EventStatus.Failed)
            return Results.Conflict("The result of this event is final.");
        if (dto.Status == EventStatus.Completed && now < EarliestEnd(entity.EndsOn))
            return Results.BadRequest("The event isn't over yet.");

        participant.Status = (int)dto.Status;
        participant.DaysMet = dto.DaysMet;
        participant.UpdatedAt = now;
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    /// <summary>When the last day of an event is over in the first time zone (UTC+14): 10:00 UTC that day. A
    /// result can't be final before.</summary>
    public static DateTime EarliestEnd(DateOnly endsOn) => endsOn.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc);

    /// <summary>The user's community data, for the personal data report.</summary>
    public static async Task<CommunityDataDto> PersonalDataAsync(ApplicationDbContext db, string userId)
    {
        var profile = await db.PublicProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId);
        var events = await db.EventParticipants.AsNoTracking()
            .Where(p => p.UserId == userId)
            .OrderBy(p => p.JoinedAt)
            .Select(p => new { p.Event!.Title, p.Event.StartsOn, p.Event.EndsOn, p.Status, p.DaysMet, p.JoinedAt })
            .ToListAsync();
        return new CommunityDataDto(
            profile is null ? null : ParseBadges(profile.Badges),
            profile is null ? null : Utc(profile.UpdatedAt),
            events.Select(e => new EventParticipationSummaryDto(e.Title, e.StartsOn, e.EndsOn, (EventStatus)e.Status,
                e.DaysMet, Utc(e.JoinedAt))).ToList());
    }

    private static List<BadgeDto> ParseBadges(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<BadgeDto>>(json, s_Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static EventRuleDto ParseRule(string json)
    {
        try
        {
            var rule = JsonSerializer.Deserialize<EventRuleDto>(json, s_Json) ?? EventRuleDto.Empty;
            return rule with
            {
                Apps = rule.Apps ?? [], AppNames = rule.AppNames ?? [], Websites = rule.Websites ?? [],
                Categories = rule.Categories ?? [], Platforms = rule.Platforms ?? []
            };
        }
        catch (JsonException)
        {
            return EventRuleDto.Empty;
        }
    }

    private static DateTime Utc(DateTime time) => DateTime.SpecifyKind(time, DateTimeKind.Utc);
}
