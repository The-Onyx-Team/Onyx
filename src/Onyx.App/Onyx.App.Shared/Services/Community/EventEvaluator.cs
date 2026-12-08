using Onyx.Data.ApiSchema;

namespace Onyx.App.Shared.Services.Community;

/// <summary>One day of an event for the user.</summary>
public sealed record EventDay(DateOnly Day, TimeSpan Time, bool Met, bool Over);

/// <summary>Where the user stands in an event.</summary>
/// <param name="DaysMet">Days that are over and stayed within the limit.</param>
/// <param name="Today">Time that counts today, while the event runs.</param>
public sealed record EventProgress(
    CommunityEventDto Event,
    EventStatus Status,
    int DaysMet,
    int TotalDays,
    TimeSpan Today,
    TimeSpan Limit,
    IReadOnlyList<EventDay> Days);

/// <summary>Evaluates community events from the user's decrypted usage, in their time zone.</summary>
public static class EventEvaluator
{
    /// <param name="platforms">Platform of each device (<see cref="DeviceDto.Platform"/>), by device id.</param>
    public static EventProgress Evaluate(CommunityEventDto e, IReadOnlyList<UsageDto> usage, TimeZoneInfo zone,
        DateOnly today, IReadOnlyDictionary<int, string?> platforms)
    {
        var limit = TimeSpan.FromMinutes(e.Rule.MaxMinutesPerDay);
        var byDay = usage
            .Where(u => Matches(e.Rule, u, platforms))
            .GroupBy(u => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(u.Date, DateTimeKind.Utc), zone)))
            .ToDictionary(g => g.Key, g => g.Aggregate(TimeSpan.Zero, (t, u) => t + u.TimeSpan));

        var days = new List<EventDay>();
        for (var day = e.StartsOn; day <= e.EndsOn && day <= today; day = day.AddDays(1))
        {
            var time = byDay.GetValueOrDefault(day);
            days.Add(new EventDay(day, time, time <= limit, day < today));
        }

        var totalDays = e.EndsOn.DayNumber - e.StartsOn.DayNumber + 1;
        var met = days.Count(d => d.Over && d.Met);
        // A day over the limit fails the event at once, even before the day is over: it can't be undone.
        var status = days.Any(d => !d.Met) ? EventStatus.Failed
            : today > e.EndsOn ? EventStatus.Completed
            : met > 0 ? EventStatus.OnTrack
            : EventStatus.Joined;
        var running = days.LastOrDefault(d => d.Day == today);
        return new EventProgress(e, status, met, totalDays, running?.Time ?? TimeSpan.Zero, limit, days);
    }

    /// <summary>Whether time counts for the event: it matches any entry of the rule.</summary>
    public static bool Matches(EventRuleDto rule, UsageDto usage, IReadOnlyDictionary<int, string?> platforms)
    {
        if (rule.MatchesEverything)
            return true;
        if (usage.AppIdentifier is { } identifier && rule.Apps.Any(a => a.Equals(identifier, StringComparison.OrdinalIgnoreCase)))
            return true;
        if (rule.AppNames.Any(a => a.Equals(usage.AppName, StringComparison.CurrentCultureIgnoreCase)
                                   || a.Equals(usage.WebsiteApp, StringComparison.CurrentCultureIgnoreCase)))
            return true;
        if (usage.Domain is { } domain && rule.Websites.Any(w => domain.Equals(w, StringComparison.OrdinalIgnoreCase)
                                                                 || domain.EndsWith("." + w, StringComparison.OrdinalIgnoreCase)))
            return true;
        if (usage.Category is { } category && rule.Categories.Any(c => c.Equals(category, StringComparison.CurrentCultureIgnoreCase)))
            return true;
        return platforms.GetValueOrDefault(usage.DeviceId) is { } platform
               && rule.Platforms.Any(p => p.Equals(platform, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The rule in words, e.g. "TikTok or tiktok.com: at most 0 min a day".</summary>
    public static string Describe(EventRuleDto rule)
    {
        var what = rule.MatchesEverything
            ? "All screen time"
            : string.Join(", ", rule.AppNames
                .Concat(rule.Apps)
                .Concat(rule.Websites)
                .Concat(rule.Categories.Select(c => $"category {c}"))
                .Concat(rule.Platforms.Select(p => $"{p} devices")));
        return rule.MaxMinutesPerDay == 0
            ? $"{what}: none at all"
            : $"{what}: at most {Dashboard.UsageSummary.Format(TimeSpan.FromMinutes(rule.MaxMinutesPerDay))} a day";
    }
}
