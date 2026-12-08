using MudBlazor;
using Onyx.Data.ApiSchema;

namespace Onyx.App.Shared.Services.Community;

/// <param name="Id">Stable id, stored in the settings and on the community page. Never reuse or rename one.</param>
public sealed record BadgeDefinition(string Id, string Title, string Description, string Icon);

/// <summary>
/// The badges Onyx knows. Each one is worked out by <see cref="BadgeEvaluator"/> from the user's decrypted data;
/// event badges (<see cref="Badges.ForEvent"/>) come from completed community events.
/// </summary>
public static class BadgeCatalog
{
    public const string FirstWeek = "first-week";
    public const string FirstGoal = "first-goal";
    public const string Streak7 = "streak-7";
    public const string Streak30 = "streak-30";
    public const string Streak100 = "streak-100";
    public const string WeeklyStreak4 = "weekly-streak-4";
    public const string LightDay = "light-day";
    public const string LightWeek = "light-week";
    public const string CutBack = "cut-back";
    public const string QuietNights = "quiet-nights";

    public static readonly IReadOnlyList<BadgeDefinition> All =
    [
        new(FirstWeek, "First week", "Onyx recorded your screen time on 7 days.", Icons.Material.Outlined.EventAvailable),
        new(FirstGoal, "Goal setter", "Set your first goal.", Icons.Material.Outlined.Flag),
        new(Streak7, "One week strong", "Kept a daily goal 7 days in a row.", Icons.Material.Outlined.LocalFireDepartment),
        new(Streak30, "A month of habit", "Kept a daily goal 30 days in a row.", Icons.Material.Outlined.Whatshot),
        new(Streak100, "Hundred days", "Kept a daily goal 100 days in a row.", Icons.Material.Outlined.MilitaryTech),
        new(WeeklyStreak4, "Four good weeks", "Kept a weekly goal 4 weeks in a row.", Icons.Material.Outlined.DateRange),
        new(LightDay, "Light day", "A day with less than an hour of screen time.", Icons.Material.Outlined.WbSunny),
        new(LightWeek, "Light week", "A whole week with less than 14 hours of screen time.", Icons.Material.Outlined.Spa),
        new(CutBack, "Cutting back", "A week with at least a fifth less screen time than the week before.", Icons.Material.Outlined.TrendingDown),
        new(QuietNights, "Quiet nights", "7 nights in a row without screen time between midnight and 5 am.", Icons.Material.Outlined.Bedtime)
    ];

    private static readonly Dictionary<string, BadgeDefinition> s_ById = All.ToDictionary(b => b.Id);

    /// <summary>The definition of a badge; event badges and unknown ids (from newer versions) get a generic
    /// one.</summary>
    public static BadgeDefinition Get(string id, string? title = null)
    {
        if (s_ById.TryGetValue(id, out var badge))
            return badge;
        if (Badges.EventOf(id) is not null)
            return new BadgeDefinition(id, title ?? "Event", "Completed a community event.", Icons.Material.Outlined.EmojiEvents);
        return new BadgeDefinition(id, title ?? id, "A badge of a newer version of Onyx.", Icons.Material.Outlined.Star);
    }
}
