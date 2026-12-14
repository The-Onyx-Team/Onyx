using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Onyx.Data.ApiSchema;

// The community page of a server: badges users chose to show, and events (challenges) everyone can join. Badges and
// event results are worked out on each user's devices from their encrypted data; the server stores what they report.

/// <summary>A badge as shown publicly: its id (see the client's badge catalogue) and the day it was earned.</summary>
/// <param name="Title">For event badges, the event's title, filled in by the server (clients don't send it).</param>
public record BadgeDto(string Id, DateOnly EarnedOn, string? Title = null);

/// <summary>The badges a user shows on the community page.</summary>
public record PublicProfileDto(List<BadgeDto> Badges);

/// <param name="Rank">1 for the most badges; equal counts share a rank.</param>
public record LeaderboardEntryDto(int Rank, string UserName, int BadgeCount, List<BadgeDto> Badges, bool IsMe);

/// <summary>What counts for an event and the daily limit. Usage matches when it is one of the apps (by identifier,
/// e.g. <c>android:com.zhiliangapp.musically</c>, or by name), one of the websites (subdomains included), one of the
/// categories, or on a device of one of the platforms. All lists empty: all screen time counts.</summary>
/// <param name="MaxMinutesPerDay">The most a participant may use what counts on each day of the event; 0 for none
/// at all.</param>
public record EventRuleDto(
    List<string> Apps,
    List<string> AppNames,
    List<string> Websites,
    List<string> Categories,
    List<string> Platforms,
    int MaxMinutesPerDay)
{
    public static EventRuleDto Empty => new([], [], [], [], [], 0);

    [JsonIgnore]
    public bool MatchesEverything => Apps.Count == 0 && AppNames.Count == 0 && Websites.Count == 0
                                     && Categories.Count == 0 && Platforms.Count == 0;
}

[JsonConverter(typeof(JsonStringEnumConverter<EventStatus>))]
public enum EventStatus
{
    /// <summary>Taking part; no day of the event is over yet.</summary>
    Joined,

    /// <summary>Every day so far stayed within the limit.</summary>
    OnTrack,

    /// <summary>A day went over the limit.</summary>
    Failed,

    /// <summary>The event is over and every day stayed within the limit.</summary>
    Completed
}

/// <param name="Status">The user's own status; null when they haven't joined.</param>
public record EventParticipationDto(DateTime JoinedAt, EventStatus Status, int DaysMet, DateTime UpdatedAt);

/// <param name="Participants">Everyone who joined, whatever their status.</param>
/// <param name="Mine">The signed-in user's participation; null when they haven't joined.</param>
public record CommunityEventDto(
    int Id,
    string Title,
    string? Description,
    DateOnly StartsOn,
    DateOnly EndsOn,
    EventRuleDto Rule,
    string? CreatedBy,
    int Participants,
    int OnTrack,
    int Completed,
    int Failed,
    EventParticipationDto? Mine);

public record SaveEventDto(string Title, string? Description, DateOnly StartsOn, DateOnly EndsOn, EventRuleDto Rule);

public record EventStatusDto(EventStatus Status, int DaysMet);

/// <param name="Members">Accounts on the server.</param>
/// <param name="PublicProfiles">Members who show their badges.</param>
/// <param name="IsAdmin">The signed-in user may create and edit events.</param>
/// <param name="MyProfile">The signed-in user's shown badges; null when they don't show them.</param>
/// <param name="MyRank">The signed-in user's place on the leaderboard, also when it is below the top entries.</param>
public record CommunityDto(
    int Members,
    int PublicProfiles,
    int BadgesShown,
    bool IsAdmin,
    PublicProfileDto? MyProfile,
    int? MyRank,
    List<LeaderboardEntryDto> Leaderboard,
    List<CommunityEventDto> Events);

/// <summary>What the community page stores about the user, for the personal data report.</summary>
/// <param name="Badges">Badges shown on the community page; null when the user doesn't show them.</param>
public record CommunityDataDto(List<BadgeDto>? Badges, DateTime? BadgesUpdatedAt, List<EventParticipationSummaryDto> Events);

public record EventParticipationSummaryDto(string Title, DateOnly StartsOn, DateOnly EndsOn, EventStatus Status, int DaysMet,
    DateTime JoinedAt);

public static partial class Badges
{
    /// <summary>Most badges one profile can show.</summary>
    public const int MaxPerProfile = 300;

    /// <summary>Ids of the badges Onyx works out from the user's data (titles and icons are in the app's
    /// <c>BadgeCatalog</c>). The server accepts only these and event badges. Never rename or reuse one.</summary>
    public static readonly IReadOnlySet<string> Known = new HashSet<string>(StringComparer.Ordinal)
    {
        "first-week", "first-goal", "streak-7", "streak-30", "streak-100", "weekly-streak-4", "light-day",
        "light-week", "cut-back", "quiet-nights"
    };

    /// <summary>Badge of a completed event.</summary>
    public static string ForEvent(int eventId) => $"event-{eventId}";

    /// <summary>The event of an event badge; null for other badges.</summary>
    public static int? EventOf(string badgeId) =>
        badgeId.StartsWith("event-", StringComparison.Ordinal) && int.TryParse(badgeId[6..], out var id) ? id : null;

    /// <summary>A badge the server accepts on a profile: a known badge or an event badge (which the server checks
    /// separately).</summary>
    public static bool IsAccepted(string? id) => id is not null && (Known.Contains(id) || EventOf(id) is not null);

    /// <summary>Badge ids: lower case letters, digits and hyphens, up to 64 characters.</summary>
    public static bool IsValidId(string? id) => id is not null && IdPattern().IsMatch(id);

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}$")]
    private static partial Regex IdPattern();
}
