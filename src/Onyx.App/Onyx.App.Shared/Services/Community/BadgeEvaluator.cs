using Onyx.App.Shared.Services.Dashboard;
using Onyx.App.Shared.Services.Goals;
using Onyx.Collector.Core.Crypto;
using Onyx.Data.ApiSchema;

namespace Onyx.App.Shared.Services.Community;

/// <summary>
/// Works out which badges of the <see cref="BadgeCatalog"/> the user's data earns, and on which day. Only days that
/// are over count (except goals reached today), so a badge, once earned, stays earned. Days without any recorded
/// time are treated as days Onyx didn't record, not as days without screen time.
/// </summary>
public static class BadgeEvaluator
{
    public static readonly TimeSpan LightDayLimit = TimeSpan.FromHours(1);
    public static readonly TimeSpan LightWeekLimit = TimeSpan.FromHours(14);

    /// <summary>A week counts for <see cref="BadgeCatalog.LightWeek"/> and <see cref="BadgeCatalog.CutBack"/> only
    /// with this many recorded days.</summary>
    public const int MinRecordedDaysPerWeek = 5;

    public const double CutBackFactor = 0.8;
    public const int QuietNightStartHour = 0;
    public const int QuietNightEndHour = 5;

    /// <summary>The badges earned, each with the first day it was earned in the data given.</summary>
    /// <param name="usage">Decrypted usage, ideally the last <see cref="GoalEvaluator.HistoryDays"/> days.</param>
    /// <param name="goals">The user's goals, evaluated on the same data.</param>
    public static List<EarnedBadge> Evaluate(IReadOnlyList<UsageDto> usage, IReadOnlyList<GoalProgress> goals,
        TimeZoneInfo zone, DateOnly today)
    {
        var earned = new Dictionary<string, DateOnly>();

        void Earn(string id, DateOnly day)
        {
            if (!earned.TryGetValue(id, out var existing) || day < existing)
                earned[id] = day;
        }

        var local = usage
            .Where(u => u.TimeSpan > TimeSpan.Zero)
            .Select(u => (Usage: u, Time: TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(u.Date, DateTimeKind.Utc), zone)))
            .ToList();
        var days = local
            .GroupBy(x => DateOnly.FromDateTime(x.Time))
            .Where(g => g.Key < today)
            .ToDictionary(g => g.Key, g => (
                Total: g.Aggregate(TimeSpan.Zero, (t, x) => t + x.Usage.TimeSpan),
                Night: g.Any(x => x.Time.Hour is >= QuietNightStartHour and < QuietNightEndHour)));
        var recorded = days.Keys.Order().ToList();

        // Onboarding
        if (recorded.Count >= 7)
            Earn(BadgeCatalog.FirstWeek, recorded[6]);
        if (goals.Count > 0)
            Earn(BadgeCatalog.FirstGoal, today);

        // Goal streaks
        foreach (var goal in goals)
        {
            var periods = goal.Goal.Direction == GoalDirection.AtLeast
                ? goal.History
                : goal.History.Take(goal.History.Count - 1);
            var run = 0;
            foreach (var period in periods)
            {
                run = period.Met ? run + 1 : 0;
                if (goal.Goal.Period == GoalPeriod.Day)
                {
                    if (run >= 7) Earn(BadgeCatalog.Streak7, period.Start);
                    if (run >= 30) Earn(BadgeCatalog.Streak30, period.Start);
                    if (run >= 100) Earn(BadgeCatalog.Streak100, period.Start);
                }
                else if (run >= 4)
                {
                    Earn(BadgeCatalog.WeeklyStreak4, Min(period.Start.AddDays(6), today));
                }
            }
        }

        // Light days and weeks
        foreach (var day in recorded.Where(d => days[d].Total < LightDayLimit))
            Earn(BadgeCatalog.LightDay, day);

        var weeks = recorded
            .GroupBy(Weeks.StartOf)
            .Where(g => g.Key.AddDays(6) < today && g.Count() >= MinRecordedDaysPerWeek)
            .ToDictionary(g => g.Key, g => g.Aggregate(TimeSpan.Zero, (t, d) => t + days[d].Total));
        foreach (var (start, total) in weeks.OrderBy(w => w.Key))
        {
            if (total < LightWeekLimit)
                Earn(BadgeCatalog.LightWeek, start.AddDays(6));
            if (weeks.TryGetValue(start.AddDays(-7), out var previous) && previous > TimeSpan.Zero
                && total <= previous * CutBackFactor)
                Earn(BadgeCatalog.CutBack, start.AddDays(6));
        }

        // Quiet nights: consecutive recorded days without time in the night hours.
        var quiet = 0;
        DateOnly? last = null;
        foreach (var day in recorded)
        {
            quiet = days[day].Night ? 0 : last == day.AddDays(-1) ? quiet + 1 : 1;
            last = day;
            if (quiet >= 7)
                Earn(BadgeCatalog.QuietNights, day);
        }

        return earned.Select(e => new EarnedBadge { Id = e.Key, EarnedOn = e.Value }).ToList();
    }

    /// <summary>Adds the badges of <paramref name="found"/> that <paramref name="settings"/> doesn't have yet.</summary>
    /// <returns>The badges added.</returns>
    public static List<EarnedBadge> Merge(VaultSettings settings, IEnumerable<EarnedBadge> found)
    {
        var added = new List<EarnedBadge>();
        foreach (var badge in found)
        {
            if (settings.Badges.Any(b => b.Id == badge.Id))
                continue;
            settings.Badges.Add(badge);
            added.Add(badge);
        }

        return added;
    }

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}
