using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Onyx.Data.DataBaseSchema.Identity;

namespace Onyx.Data.DataBaseSchema.TableEntities;

// The community page: what users of a server choose to show each other. Unlike usage, this is plain text, because
// everyone on the server reads it; it only exists for users who turned it on.

/// <summary>The badges a user chose to show on the community page. Badges are worked out on the user's devices
/// from their encrypted data, so the server can't check them (except event badges, see
/// <see cref="EventParticipant"/>).</summary>
[Table("PublicProfiles")]
public class PublicProfile
{
    [Key, StringLength(450)] public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    /// <summary>JSON array of <c>{"id": ..., "earnedOn": ...}</c>.</summary>
    [Required, StringLength(32000)] public string Badges { get; set; } = "[]";

    /// <summary>Number of badges, for the leaderboard's order.</summary>
    public int BadgeCount { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>A challenge for everyone on the server, e.g. a month without TikTok. Created by an admin of the server
/// (<c>Onyx:Admins</c>).</summary>
[Table("CommunityEvents")]
public class CommunityEvent
{
    [Key] public int Id { get; set; }

    [Required, StringLength(100)] public string Title { get; set; } = "";

    [StringLength(2000)] public string? Description { get; set; }

    /// <summary>First day of the event (each participant's local date).</summary>
    public DateOnly StartsOn { get; set; }

    /// <summary>Last day of the event, inclusive.</summary>
    public DateOnly EndsOn { get; set; }

    /// <summary>What counts and the daily limit, as JSON (<c>EventRuleDto</c>).</summary>
    [Required, StringLength(4000)] public string Rule { get; set; } = "{}";

    /// <summary>User name of the admin who created it, for display. Not a foreign key: deleting that account keeps
    /// the event.</summary>
    [StringLength(256)] public string? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>When an admin deleted an event that participants had completed: it is no longer listed, but stays
    /// with their completed participations, so their event badges stay valid.</summary>
    public DateTime? DeletedAt { get; set; }
}

/// <summary>A user taking part in an event, with the status their devices worked out. Only the counts are shown to
/// others.</summary>
public class EventParticipant
{
    public int EventId { get; set; }
    public CommunityEvent? Event { get; set; }

    [StringLength(450)] public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    public DateTime JoinedAt { get; set; }

    /// <summary><c>EventStatus</c>: joined, on track, failed or completed.</summary>
    public int Status { get; set; }

    /// <summary>Days of the event so far that stayed within its limit.</summary>
    public int DaysMet { get; set; }

    public DateTime UpdatedAt { get; set; }
}
