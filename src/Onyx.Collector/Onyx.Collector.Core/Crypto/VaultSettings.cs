using System.Text.Json;
using System.Text.Json.Serialization;
using Onyx.Data.ApiSchema;

namespace Onyx.Collector.Core.Crypto;

/// <summary>
/// The user's settings, stored as one encrypted document (<c>VaultDto.Settings</c>). Shared by all clients:
/// the dashboards read and edit everything; the collectors read <see cref="ExcludedDomains"/>,
/// <see cref="Reminders"/>, <see cref="Focus"/> and the categories in <see cref="Apps"/>.
/// </summary>
public sealed class VaultSettings
{
    /// <summary>The user's own names, categories and hidden flags, by app identifier.</summary>
    [JsonPropertyName("apps")]
    public Dictionary<string, AppSettings> Apps { get; set; } = new();

    /// <summary>The user's categories in the order shown. New vaults start with <see cref="DefaultCategories"/>.</summary>
    [JsonPropertyName("categories")]
    public List<CategorySettings> Categories { get; set; } = [];

    /// <summary>Websites never recorded (normalized domains; subdomains included).</summary>
    [JsonPropertyName("excludedDomains")]
    public List<string> ExcludedDomains { get; set; } = [];

    [JsonPropertyName("goals")]
    public List<GoalSettings> Goals { get; set; } = [];

    [JsonPropertyName("sharing")]
    public SharingSettings Sharing { get; set; } = new();

    /// <summary>Notifications on the devices, e.g. after an hour without a break.</summary>
    [JsonPropertyName("reminders")]
    public List<ReminderSettings> Reminders { get; set; } = [];

    [JsonPropertyName("focus")]
    public FocusSettings Focus { get; set; } = new();

    /// <summary>Reports the user put together (period, devices, apps, sections), to run again any time.</summary>
    [JsonPropertyName("customReports")]
    public List<CustomReportSettings> CustomReports { get; set; } = [];

    /// <summary>Integrations that read the user's numbers (see <see cref="IntegrationKey"/>). Their secrets are
    /// kept here, so every device of the user can publish snapshots for them.</summary>
    [JsonPropertyName("integrations")]
    public List<IntegrationSettings> Integrations { get; set; } = [];

    /// <summary>Stay in control mode: a question before an app opens (Android).</summary>
    [JsonPropertyName("control")]
    public ControlSettings Control { get; set; } = new();

    /// <summary>The user's settings per website (category, the app it belongs to), by domain as
    /// <see cref="WebDomain"/> normalizes it. A setting covers the subdomains too; see <see cref="WebsiteOf"/>.</summary>
    [JsonPropertyName("websites")]
    public Dictionary<string, WebsiteSettings> Websites { get; set; } = new();

    /// <summary>Badges the user has earned (worked out on their devices; never taken away again).</summary>
    [JsonPropertyName("badges")]
    public List<EarnedBadge> Badges { get; set; } = [];

    /// <summary>What the user shows on the server's community page.</summary>
    [JsonPropertyName("community")]
    public CommunitySettings Community { get; set; } = new();

    /// <summary>Settings this version doesn't know yet, written by a newer client. Kept as they are, so saving the
    /// settings here doesn't remove them.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }

    /// <summary>The settings of a website: those of the domain itself, otherwise of the closest parent domain
    /// (<c>m.youtube.com</c> uses <c>youtube.com</c>'s). Null when there are none.</summary>
    public WebsiteSettings? WebsiteOf(string? domain)
    {
        if (string.IsNullOrEmpty(domain) || Websites.Count == 0)
            return null;
        for (var current = domain; ; )
        {
            if (Websites.TryGetValue(current, out var website))
                return website;
            var dot = current.IndexOf('.');
            if (dot < 0)
                return null;
            current = current[(dot + 1)..];
        }
    }

    /// <summary>The category an app is counted in: the user's own, otherwise the one its device reported.</summary>
    public string? CategoryOf(string identifier, string? reportedCategory) =>
        Apps.TryGetValue(identifier, out var app) && !string.IsNullOrWhiteSpace(app.Category)
            ? app.Category.Trim()
            : MapReportedCategory(reportedCategory);

    /// <summary>Whether the user hid this category (<see cref="CategorySettings.Hidden"/>).</summary>
    public bool IsCategoryHidden(string? category) =>
        category is not null && Categories.Any(c => c.Hidden && c.Name.Equals(category.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Platform categories (Android's, the freedesktop ones) mapped to the default categories.</summary>
    public static string? MapReportedCategory(string? reported) => reported switch
    {
        null or "" => null,
        "Game" => "Games",
        "Audio" => "Music & Audio",
        "Video" or "AudioVideo" => "Video",
        "Social" => "Social",
        "News" => "News & Reading",
        "Productivity" or "Office" or "Education" or "Graphics" => "Productivity",
        "Development" => "Development",
        "Network" => "Browsing",
        "Image" or "Maps" or "Accessibility" or "Settings" or "System" or "Utility" or "Science" => "Other",
        _ => reported
    };

    public static VaultSettings CreateDefault() => new()
    {
        Categories = DefaultCategories.Select(c => new CategorySettings { Name = c.Name, Color = c.Color }).ToList()
    };

    /// <summary>Categories a new vault starts with; the user can rename, recolour and delete them.</summary>
    public static readonly IReadOnlyList<(string Name, string Color)> DefaultCategories =
    [
        ("Social", "#B5653A"),
        ("Communication", "#C58848"),
        ("Video", "#9D4D27"),
        ("Music & Audio", "#7A8B6F"),
        ("Games", "#5E3A22"),
        ("Productivity", "#3A5A6B"),
        ("Development", "#494C3B"),
        ("Browsing", "#8A8F98"),
        ("News & Reading", "#D9B38C"),
        ("Other", "#9F9B8A"),
    ];
}

public sealed class AppSettings
{
    /// <summary>Shown instead of the reported name. Apps with the same name are shown as one app.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("category")]
    public string? Category { get; set; }

    /// <summary>Not shown on the dashboard and in reports (the data is kept).</summary>
    [JsonPropertyName("hidden")]
    public bool Hidden { get; set; }

    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(Category) && !Hidden;
}

/// <summary>What the user set for one website (and its subdomains).</summary>
public sealed class WebsiteSettings
{
    /// <summary>The category its time counts in, instead of the browser's.</summary>
    [JsonPropertyName("category"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; set; }

    /// <summary>The app (its shown name) the website belongs to, e.g. "YouTube" for youtube.com: time on it
    /// counts towards that app's goals.</summary>
    [JsonPropertyName("app"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? App { get; set; }

    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Category) && string.IsNullOrWhiteSpace(App);
}

public sealed class CategorySettings
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    /// <summary>CSS colour, <c>#RRGGBB</c>.</summary>
    [JsonPropertyName("color")]
    public string Color { get; set; } = "#9F9B8A";

    /// <summary>All apps in it are left out of the dashboard and reports, like hidden apps (the data is kept).</summary>
    [JsonPropertyName("hidden"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; set; }

    /// <summary>A colour as <c>#RRGGBB</c> (upper case) from <c>#RGB</c> or <c>#RRGGBB</c>, with or without the
    /// <c>#</c>; null if it is none of these.</summary>
    public static string? NormalizeColor(string? color)
    {
        var hex = color?.Trim().TrimStart('#') ?? "";
        if (hex.Length == 3)
            hex = string.Concat(hex.Select(c => $"{c}{c}"));
        return hex.Length == 6 && hex.All(Uri.IsHexDigit) ? "#" + hex.ToUpperInvariant() : null;
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<GoalScope>))]
public enum GoalScope
{
    /// <summary>All screen time.</summary>
    Total,
    Device,
    Category,
    App
}

[JsonConverter(typeof(JsonStringEnumConverter<GoalPeriod>))]
public enum GoalPeriod
{
    Day,
    Week
}

[JsonConverter(typeof(JsonStringEnumConverter<GoalDirection>))]
public enum GoalDirection
{
    /// <summary>A limit: stay below <see cref="GoalSettings.Minutes"/>.</summary>
    AtMost,

    /// <summary>A target: reach at least <see cref="GoalSettings.Minutes"/> (e.g. reading or learning apps).</summary>
    AtLeast
}

public sealed class GoalSettings
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("scope")]
    public GoalScope Scope { get; set; }

    /// <summary>Device id, category name or app name (the shown name), depending on <see cref="Scope"/>.</summary>
    [JsonPropertyName("target")]
    public string? Target { get; set; }

    [JsonPropertyName("period")]
    public GoalPeriod Period { get; set; }

    [JsonPropertyName("direction")]
    public GoalDirection Direction { get; set; }

    [JsonPropertyName("minutes")]
    public int Minutes { get; set; }

    /// <summary>Day the goal starts counting (local date); streaks never reach back before it.</summary>
    [JsonPropertyName("since")]
    public DateOnly Since { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter<ShareLevel>))]
public enum ShareLevel
{
    /// <summary>Friends see that the user is there, but no numbers.</summary>
    Nothing,

    /// <summary>Screen time per day and week.</summary>
    Total,

    /// <summary>Also the time per category.</summary>
    Categories,

    /// <summary>Also goals met and streaks.</summary>
    CategoriesAndGoals
}

public sealed class SharingSettings
{
    [JsonPropertyName("level")]
    public ShareLevel Level { get; set; } = ShareLevel.Total;
}

/// <summary>Which apps a reminder or focus mode is about: apps (identifiers) and categories. Both empty means
/// <paramref name="emptyMatchesAll"/> decides.</summary>
public sealed class AppSelection
{
    /// <summary>App identifiers (all identifiers of an app shown as one, e.g. Firefox on Android and Linux).</summary>
    [JsonPropertyName("apps")]
    public List<string> Apps { get; set; } = [];

    [JsonPropertyName("categories")]
    public List<string> Categories { get; set; } = [];

    [JsonIgnore]
    public bool IsEmpty => Apps.Count == 0 && Categories.Count == 0;

    public bool Matches(string identifier, string? category, bool emptyMatchesAll) =>
        IsEmpty
            ? emptyMatchesAll
            : Apps.Contains(identifier, StringComparer.Ordinal)
              || (category is not null && Categories.Contains(category, StringComparer.OrdinalIgnoreCase));
}

[JsonConverter(typeof(JsonStringEnumConverter<ReminderKind>))]
public enum ReminderKind
{
    /// <summary>After <see cref="ReminderSettings.Minutes"/> of use without a break, and again every as long.</summary>
    Continuous,

    /// <summary>Once a day, when the time today on the device reaches <see cref="ReminderSettings.Minutes"/>.</summary>
    Daily
}

public sealed class ReminderSettings
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("kind")]
    public ReminderKind Kind { get; set; }

    [JsonPropertyName("minutes")]
    public int Minutes { get; set; } = 60;

    /// <summary>Apps and categories counted; empty: all apps.</summary>
    [JsonPropertyName("apps")]
    public AppSelection Apps { get; set; } = new();

    /// <summary>Devices that remind; empty: all.</summary>
    [JsonPropertyName("devices")]
    public List<int> Devices { get; set; } = [];

    /// <summary>The user's own text for the notification.</summary>
    [JsonPropertyName("message")]
    public string? Message { get; set; }
}

/// <summary>
/// Focus mode: while it is on, the devices nudge the user whenever a distracting app comes to the front, or block it
/// (<see cref="Block"/>). It is on until <see cref="Until"/> (started by hand on any device) or during one of the
/// <see cref="Schedules"/>.
/// </summary>
public sealed class FocusSettings
{
    /// <summary>Started by hand: on until this time.</summary>
    [JsonPropertyName("until")]
    public DateTimeOffset? Until { get; set; }

    [JsonPropertyName("schedules")]
    public List<FocusSchedule> Schedules { get; set; } = [];

    /// <summary>Apps and categories that interrupt focus; empty: none (focus mode only shows on the dashboard).</summary>
    [JsonPropertyName("distracting")]
    public AppSelection Distracting { get; set; } = new()
    {
        Categories = ["Social", "Video", "Games"]
    };

    /// <summary>Devices that nudge; empty: all.</summary>
    [JsonPropertyName("devices")]
    public List<int> Devices { get; set; } = [];

    /// <summary>Block distracting apps instead of only nudging: Android covers them with a screen that leads back
    /// home (through the Stay in control accessibility service), Windows minimises their window. Devices that can't
    /// block (Linux) keep nudging.</summary>
    [JsonPropertyName("block"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Block { get; set; }

    /// <summary>Paused by hand: focus mode (scheduled or started by hand) is off until this time, then on again if
    /// it is still planned. Starting focus mode by hand ends the pause.</summary>
    [JsonPropertyName("pausedUntil"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? PausedUntil { get; set; }

    /// <summary>Whether focus mode is on at <paramref name="now"/>, with schedules in <paramref name="zone"/>.</summary>
    /// <returns>Until when it stays on, or null if it is off (also while it is paused).</returns>
    public DateTimeOffset? ActiveUntil(DateTimeOffset now, TimeZoneInfo zone) =>
        IsPaused(now) ? null : PlannedUntil(now, zone);

    public bool IsPaused(DateTimeOffset now) => PausedUntil > now;

    /// <summary>Pauses focus mode for <paramref name="length"/>, but not past the end of what is planned now, so a
    /// pause never swallows the next focus time.</summary>
    public void Pause(DateTimeOffset now, TimeSpan length, TimeZoneInfo zone)
    {
        var end = now + length;
        PausedUntil = PlannedUntil(now, zone) is { } planned && planned < end ? planned : end;
    }

    /// <summary>Until when focus mode is planned at <paramref name="now"/> (started by hand or scheduled), ignoring a
    /// pause; null if nothing is planned.</summary>
    public DateTimeOffset? PlannedUntil(DateTimeOffset now, TimeZoneInfo zone)
    {
        DateTimeOffset? end = Until > now ? Until : null;
        var local = TimeZoneInfo.ConvertTime(now, zone);
        foreach (var schedule in Schedules)
        {
            if (schedule.EndOf(local) is { } scheduleEnd && (end is null || scheduleEnd > end))
                end = scheduleEnd;
        }

        return end;
    }

    public bool AppliesTo(int? deviceId) => Devices.Count == 0 || (deviceId is { } id && Devices.Contains(id));
}

/// <summary>Focus on certain days between two times (crossing midnight if <see cref="End"/> is earlier).</summary>
public sealed class FocusSchedule
{
    [JsonPropertyName("days")]
    public List<DayOfWeek> Days { get; set; } = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    [JsonPropertyName("start")]
    public TimeOnly Start { get; set; } = new(9, 0);

    [JsonPropertyName("end")]
    public TimeOnly End { get; set; } = new(12, 0);

    /// <summary>The end of the period <paramref name="local"/> is in, or null if it is in none.</summary>
    public DateTimeOffset? EndOf(DateTimeOffset local)
    {
        var time = TimeOnly.FromTimeSpan(local.TimeOfDay);
        var today = local.Date;
        if (Start <= End)
        {
            return Days.Contains(local.DayOfWeek) && time >= Start && time < End
                ? new DateTimeOffset(today + End.ToTimeSpan(), local.Offset)
                : null;
        }

        // Crosses midnight: from Start on a listed day until End the next morning.
        if (Days.Contains(local.DayOfWeek) && time >= Start)
            return new DateTimeOffset(today.AddDays(1) + End.ToTimeSpan(), local.Offset);
        if (Days.Contains(local.AddDays(-1).DayOfWeek) && time < End)
            return new DateTimeOffset(today + End.ToTimeSpan(), local.Offset);
        return null;
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<ReportPeriod>))]
public enum ReportPeriod
{
    Last7Days,
    Last30Days,
    ThisMonth,
    LastMonth,
    Last3Months,
    ThisYear,

    /// <summary><see cref="CustomReportSettings.From"/> to <see cref="CustomReportSettings.To"/>.</summary>
    Custom
}

/// <summary>A report the user put together.</summary>
public sealed class CustomReportSettings
{
    /// <summary>What a report can show, in this order.</summary>
    public static readonly IReadOnlyList<(string Key, string Name)> AllSections =
    [
        ("daily", "Every day"),
        ("apps", "Top apps"),
        ("websites", "Top websites"),
        ("categories", "Categories"),
        ("trend", "Weekly trend"),
        ("heatmap", "Time of day"),
        ("devices", "Each device")
    ];

    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("title")]
    public string Title { get; set; } = "My report";

    [JsonPropertyName("period")]
    public ReportPeriod Period { get; set; } = ReportPeriod.Last30Days;

    [JsonPropertyName("from")]
    public DateOnly? From { get; set; }

    [JsonPropertyName("to")]
    public DateOnly? To { get; set; }

    /// <summary>Devices included; empty: all.</summary>
    [JsonPropertyName("devices")]
    public List<int> Devices { get; set; } = [];

    /// <summary>Apps and categories included; empty: all.</summary>
    [JsonPropertyName("apps")]
    public AppSelection Apps { get; set; } = new();

    /// <summary>Keys from <see cref="AllSections"/>.</summary>
    [JsonPropertyName("sections")]
    public List<string> Sections { get; set; } = ["daily", "apps", "categories", "heatmap"];

    /// <summary>The user's own charts, shown after the sections.</summary>
    [JsonPropertyName("charts")]
    public List<CustomChartSettings> Charts { get; set; } = [];

    /// <summary>The first and last day (both included) for <paramref name="today"/>.</summary>
    public (DateOnly From, DateOnly To) Range(DateOnly today)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        return Period switch
        {
            ReportPeriod.Last7Days => (today.AddDays(-6), today),
            ReportPeriod.Last30Days => (today.AddDays(-29), today),
            ReportPeriod.ThisMonth => (month, today),
            ReportPeriod.LastMonth => (month.AddMonths(-1), month.AddDays(-1)),
            ReportPeriod.Last3Months => (month.AddMonths(-2), today),
            ReportPeriod.ThisYear => (new DateOnly(today.Year, 1, 1), today),
            _ => From is { } from && To is { } to && to >= from
                ? (from, to > from.AddDays(365) ? from.AddDays(365) : to)
                : (today.AddDays(-6), today)
        };
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<ChartKind>))]
public enum ChartKind
{
    /// <summary>Stacked columns over time.</summary>
    Bars,

    /// <summary>A line per series over time.</summary>
    Lines,

    /// <summary>The largest items as bars, compared with the period before.</summary>
    Ranking,

    /// <summary>A ring: each item's share of the whole.</summary>
    Share
}

[JsonConverter(typeof(JsonStringEnumConverter<ChartMeasure>))]
public enum ChartMeasure
{
    /// <summary>Screen time.</summary>
    Time,

    /// <summary>How often apps were opened (websites: visited).</summary>
    Opens
}

[JsonConverter(typeof(JsonStringEnumConverter<ChartSplit>))]
public enum ChartSplit
{
    /// <summary>One total.</summary>
    None,
    App,
    Category,
    Device,
    Website
}

[JsonConverter(typeof(JsonStringEnumConverter<ChartInterval>))]
public enum ChartInterval
{
    Day,
    Week,
    Month,

    /// <summary>Average per weekday (Monday to Sunday).</summary>
    Weekday,

    /// <summary>Average per hour of the day.</summary>
    HourOfDay
}

/// <summary>A chart the user put together for a custom report: what it measures, how it is split and over which
/// intervals. It shows the report's period, devices, apps and categories.</summary>
public sealed class CustomChartSettings
{
    /// <summary>Most items a chart shows on its own; the rest are summed up as "Other".</summary>
    public const int MaxTop = 12;

    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("title")]
    public string Title { get; set; } = "My chart";

    [JsonPropertyName("kind")]
    public ChartKind Kind { get; set; } = ChartKind.Bars;

    [JsonPropertyName("measure")]
    public ChartMeasure Measure { get; set; } = ChartMeasure.Time;

    [JsonPropertyName("split")]
    public ChartSplit Split { get; set; } = ChartSplit.Category;

    /// <summary>For <see cref="ChartKind.Bars"/> and <see cref="ChartKind.Lines"/>.</summary>
    [JsonPropertyName("interval")]
    public ChartInterval Interval { get; set; } = ChartInterval.Day;

    /// <summary>Items shown on their own (1 to <see cref="MaxTop"/>).</summary>
    [JsonPropertyName("top")]
    public int Top { get; set; } = 5;

    /// <summary>Whether the chart draws values over time (otherwise one value per item).</summary>
    [JsonIgnore]
    public bool OverTime => Kind is ChartKind.Bars or ChartKind.Lines;

    public CustomChartSettings Copy() => new()
    {
        Id = Id, Title = Title, Kind = Kind, Measure = Measure, Split = Split, Interval = Interval, Top = Top
    };
}

/// <summary>An integration: its key and what it may read.</summary>
public sealed class IntegrationSettings
{
    /// <summary>Days of history an integration can get at most.</summary>
    public const int MaxDays = 365;

    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    /// <summary>The key's secret (base64url).</summary>
    [JsonPropertyName("secret")]
    public string Secret { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("created")]
    public DateTimeOffset Created { get; set; }

    /// <summary>Days of history in the snapshot, today included.</summary>
    [JsonPropertyName("days")]
    public int Days { get; set; } = 30;

    /// <summary>Time per app, with opens.</summary>
    [JsonPropertyName("apps")]
    public bool Apps { get; set; } = true;

    [JsonPropertyName("categories")]
    public bool Categories { get; set; } = true;

    /// <summary>Time and visits per website.</summary>
    [JsonPropertyName("websites")]
    public bool Websites { get; set; }

    /// <summary>Time per device, by name.</summary>
    [JsonPropertyName("devices")]
    public bool Devices { get; set; }

    [JsonIgnore]
    public IntegrationKey Key => new(Id, IntegrationKey.FromBase64Url(Secret));
}

[JsonConverter(typeof(JsonStringEnumConverter<ControlSubject>))]
public enum ControlSubject
{
    /// <summary>Mental arithmetic, generated.</summary>
    Arithmetic,

    /// <summary>Capitals of countries, from a built-in list.</summary>
    Capitals,

    /// <summary>The user's own questions (vocabulary, facts to learn, ...).</summary>
    Own,

    /// <summary>Easy physics questions from several topics, from a built-in list.</summary>
    Physics
}

/// <summary>Stay in control mode: before an app opens, the device asks a question; the app opens once it is
/// answered correctly.</summary>
public sealed class ControlSettings
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonIgnore]
    public ControlSubject Subject { get; set; } = ControlSubject.Arithmetic;

    /// <summary><see cref="Subject"/> as stored for every version. Version 0.1 can't read the settings at all when
    /// this holds a subject it doesn't know, so newer subjects are stored as arithmetic here and by name in
    /// <see cref="NewerSubject"/>.</summary>
    [JsonPropertyName("subject")]
    public ControlSubject StoredSubject
    {
        get => IsNewer(Subject) ? ControlSubject.Arithmetic : Subject;
        set
        {
            // The order of the two properties in the document doesn't matter.
            if (!IsNewer(Subject))
                Subject = value;
        }
    }

    /// <summary>The name of a subject added after version 0.1, otherwise null. Names this version doesn't know are
    /// ignored, which leaves <see cref="StoredSubject"/>.</summary>
    [JsonPropertyName("newerSubject"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NewerSubject
    {
        get => IsNewer(Subject) ? Subject.ToString() : null;
        set
        {
            if (Enum.TryParse<ControlSubject>(value, out var subject) && Enum.IsDefined(subject))
                Subject = subject;
        }
    }

    private static bool IsNewer(ControlSubject subject) =>
        subject is not (ControlSubject.Arithmetic or ControlSubject.Capitals or ControlSubject.Own);

    /// <summary>For <see cref="ControlSubject.Own"/>.</summary>
    [JsonPropertyName("questions")]
    public List<ControlQuestion> Questions { get; set; } = [];

    /// <summary>Apps and categories that open without a question.</summary>
    [JsonPropertyName("exempt")]
    public AppSelection Exempt { get; set; } = new();

    /// <summary>After a correct answer the app opens without a question for this long.</summary>
    [JsonPropertyName("grace")]
    public int GraceMinutes { get; set; } = 10;

    /// <summary>Devices it applies to; empty: all (that support it).</summary>
    [JsonPropertyName("devices")]
    public List<int> Devices { get; set; } = [];

    public bool AppliesTo(int? deviceId) => Devices.Count == 0 || (deviceId is { } id && Devices.Contains(id));
}

/// <param name="Answer">The answer; alternatives separated by <c>|</c> (e.g. <c>colour|color</c>).</param>
public sealed record ControlQuestion(
    [property: JsonPropertyName("q")] string Question,
    [property: JsonPropertyName("a")] string Answer);

/// <summary>A badge the user earned.</summary>
public sealed class EarnedBadge
{
    /// <summary>Id from the badge catalogue, or <c>event-&lt;id&gt;</c> for a completed event.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    /// <summary>The user's local date when it was earned.</summary>
    [JsonPropertyName("on")]
    public DateOnly EarnedOn { get; set; }

    /// <summary>For event badges: the event's title, so the badge keeps its name after the event is gone.</summary>
    [JsonPropertyName("title"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Title { get; set; }
}

public sealed class CommunitySettings
{
    /// <summary>The user agreed to show their badges (and user name) to everyone on the server. Off by
    /// default.</summary>
    [JsonPropertyName("showBadges")]
    public bool ShowBadges { get; set; }
}
