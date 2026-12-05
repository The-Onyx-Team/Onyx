using System.Globalization;
using Onyx.Collector.Core.Crypto;
using Onyx.Data.ApiSchema;

namespace Onyx.App.Shared.Services.Reports;

/// <summary>
/// Draws a chart the user put together for a custom report (<see cref="CustomChartSettings"/>): screen time or opens,
/// split by app, category, device or website, over days, weeks, months, weekdays or hours, or as a ranking or share.
/// It gets the rows the report already limited to its devices, apps and categories.
/// </summary>
public static class CustomChartBuilder
{
    public const string Other = "Other";
    private const string OtherColor = "#9F9B8A";

    private static readonly DayOfWeek[] s_Weekdays =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday,
        DayOfWeek.Saturday, DayOfWeek.Sunday
    ];

    /// <param name="period">The report's rows in its period, with local time and day.</param>
    /// <param name="previous">The rows of the period of the same length before (for rankings).</param>
    /// <param name="deviceLabels">Device names, made unique.</param>
    /// <param name="categoryColors">The user's category colours.</param>
    /// <returns>The chart and a line describing it; null if there is nothing to draw.</returns>
    public static (ChartDrawing Drawing, string Caption)? Build(CustomChartSettings chart,
        IReadOnlyList<(UsageDto Row, DateTime Time, DateOnly Day)> period,
        IReadOnlyList<(UsageDto Row, DateTime Time, DateOnly Day)> previous,
        DateOnly from, DateOnly to, IReadOnlyDictionary<int, string> deviceLabels,
        IReadOnlyDictionary<string, string> categoryColors)
    {
        // A ranking or share of one total says nothing: split those by category.
        var split = chart.Split == ChartSplit.None && !chart.OverTime ? ChartSplit.Category : chart.Split;
        var opens = chart.Measure == ChartMeasure.Opens;
        var top = Math.Clamp(chart.Top, 1, CustomChartSettings.MaxTop);
        var dayCount = to.DayNumber - from.DayNumber + 1;

        // Websites are the parts of browser time with a domain; their opens are visits. App opens are the rows
        // without a domain (a browser's visits are not opens of the browser).
        bool Counts(UsageDto r) => split == ChartSplit.Website ? r.Domain is not null : !opens || r.Domain is null;
        double Value(UsageDto r) => opens ? r.Opens : r.TimeSpan.TotalHours;
        string Key(UsageDto r) => split switch
        {
            ChartSplit.App => r.AppName,
            ChartSplit.Category => r.Category ?? "Uncategorized",
            ChartSplit.Device => deviceLabels.GetValueOrDefault(r.DeviceId, r.DeviceName),
            ChartSplit.Website => r.Domain!,
            _ => "All"
        };

        var rows = period.Where(x => Counts(x.Row)).ToList();
        var totals = rows.GroupBy(x => Key(x.Row))
            .Select(g => (Name: g.Key, Value: g.Sum(x => Value(x.Row))))
            .Where(t => t.Value > 0)
            .OrderByDescending(t => t.Value).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (totals.Count == 0)
            return null;

        var shown = totals.Take(top).Select(t => t.Name).ToList();
        var shownSet = shown.ToHashSet();
        var fills = ReportCharts.Fills(shown, split == ChartSplit.Category ? categoryColors : new Dictionary<string, string>());
        if (totals.Count > top)
        {
            shown.Add(Other);
            fills.Add(OtherColor);
        }

        string Group(UsageDto r) => Key(r) is var key && shownSet.Contains(key) ? key : Other;

        var unit = opens ? split == ChartSplit.Website ? "visits" : "opens" : "hours";
        Func<double, string> format = opens ? Count : ReportCharts.HoursLabel;
        var what = opens ? split == ChartSplit.Website ? "Website visits" : "App opens" : "Screen time";
        var by = split switch
        {
            ChartSplit.App => " by app",
            ChartSplit.Category => " by category",
            ChartSplit.Device => " by device",
            ChartSplit.Website => " by website",
            _ => ""
        };
        var rest = totals.Count > top ? $"; the top {top}, the rest as {Other}" : "";

        switch (chart.Kind)
        {
            case ChartKind.Ranking:
            {
                var before = previous.Where(x => Counts(x.Row)).GroupBy(x => Key(x.Row))
                    .ToDictionary(g => g.Key, g => g.Sum(x => Value(x.Row)));
                var items = totals.Take(top).Select(t => new ChartApp(t.Name, t.Value, before.GetValueOrDefault(t.Name))).ToList();
                return (ReportCharts.Ranking(items, format, unit, ("this period", "period before")),
                    $"{what}{by}, compared with the {dayCount} days before; the top {top}.");
            }
            case ChartKind.Share:
            {
                var values = shown.Select(name => rows.Where(x => Group(x.Row) == name).Sum(x => Value(x.Row))).ToList();
                return (ReportCharts.Share(shown, values, fills, format(values.Sum()), "in total", wide: true, format),
                    $"{what}{by}, as a share of the whole{rest}.");
            }
        }

        var (labels, bucket, divisors, per) = Buckets(chart.Interval, from, to);
        var series = shown.Select((name, i) => (Name: name, Values: new double[labels.Length], Color: fills[i])).ToList();
        var index = series.Select((s, i) => (s.Name, i)).ToDictionary(x => x.Name, x => x.i);
        foreach (var x in rows)
        {
            var b = bucket(x.Time, x.Day);
            if (b >= 0 && b < labels.Length)
                series[index[Group(x.Row)]].Values[b] += Value(x.Row);
        }

        foreach (var s in series)
            for (var i = 0; i < s.Values.Length; i++)
                s.Values[i] /= Math.Max(divisors[i], 1);

        var lines = series.Select(s => new ChartSeries(s.Name, s.Values, s.Color)).ToList();
        var caption = $"{what}{by} {per}{rest}.";
        return chart.Kind == ChartKind.Lines
            ? (ReportCharts.LineChart(labels, lines, unit), caption)
            : (ReportCharts.StackedBars(labels, lines, unit, format), caption);
    }

    /// <summary>"12", or "2.5" for averages below ten.</summary>
    public static string Count(double value) =>
        value >= 10 || Math.Abs(value % 1) < 0.05
            ? Math.Round(value).ToString("0", CultureInfo.InvariantCulture)
            : value.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>The columns of a chart over time: their labels, which column a row falls in (-1: none), what each
    /// column's sum is divided by (for averages), and how to describe it.</summary>
    internal static (string[] Labels, Func<DateTime, DateOnly, int> Bucket, int[] Divisors, string Per) Buckets(
        ChartInterval interval, DateOnly from, DateOnly to)
    {
        var dayCount = to.DayNumber - from.DayNumber + 1;
        switch (interval)
        {
            case ChartInterval.Week:
            {
                var first = WeeklyReportBuilder.WeekStartOf(from);
                var weeks = new List<DateOnly>();
                for (var week = first; week <= to; week = week.AddDays(7))
                    weeks.Add(week);
                var labels = weeks.Select(w => $"W{ISOWeek.GetWeekOfYear(w.ToDateTime(TimeOnly.MinValue))}").ToArray();
                return (labels, (_, day) => (day.DayNumber - first.DayNumber) / 7, Ones(labels.Length),
                    "per week (ISO weeks; the first and last may be partly outside the period)");
            }
            case ChartInterval.Month:
            {
                var labels = new List<string>();
                for (var month = new DateOnly(from.Year, from.Month, 1); month <= to; month = month.AddMonths(1))
                    labels.Add(month.ToString("MMM yy", CultureInfo.InvariantCulture));
                return (labels.ToArray(), (_, day) => (day.Year - from.Year) * 12 + day.Month - from.Month,
                    Ones(labels.Count), "per month");
            }
            case ChartInterval.Weekday:
            {
                var labels = s_Weekdays.Select(d => d.ToString()[..3]).ToArray();
                var divisors = s_Weekdays.Select(wd => Enumerable.Range(0, dayCount).Count(i => from.AddDays(i).DayOfWeek == wd)).ToArray();
                return (labels, (_, day) => ((int)day.DayOfWeek + 6) % 7, divisors, "on an average Monday, Tuesday, …");
            }
            case ChartInterval.HourOfDay:
            {
                var labels = Enumerable.Range(0, 24).Select(h => $"{h:00}").ToArray();
                return (labels, (time, _) => time.Hour, Enumerable.Repeat(dayCount, 24).ToArray(),
                    "per hour of the day, on an average day");
            }
            default:
            {
                var labels = Enumerable.Range(0, dayCount)
                    .Select(i => from.AddDays(i).ToString(dayCount <= 14 ? "ddd dd.MM." : "dd.MM.", CultureInfo.InvariantCulture))
                    .ToArray();
                return (labels, (_, day) => day.DayNumber - from.DayNumber, Ones(dayCount), "per day");
            }
        }
    }

    private static int[] Ones(int count) => Enumerable.Repeat(1, count).ToArray();
}
