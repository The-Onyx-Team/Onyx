using Android.App;
using Android.App.Usage;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Onyx.Collector.Core;
using Onyx.Collector.Core.Reminders;
using Onyx.Data.ApiSchema;
using Application = Android.App.Application;

namespace Onyx.App.UsageData;

/// <summary>
/// Turns Android's usage event log into hourly foreground totals per app. Android records the events itself
/// (and keeps them for several days), so the app only has to read them when it syncs; nothing runs in between.
/// </summary>
public class AndroidUsageReader : IAppIconSource
{
    // UsageEvents.Event types, compared as numbers so they don't depend on binding names.
    private const int ActivityResumed = 1;
    private const int ActivityPaused = 2;
    private const int ScreenNonInteractive = 16;
    private const int KeyguardShown = 17;
    private const int KeyguardHidden = 18;
    private const int ActivityStopped = 23;
    private const int DeviceShutdown = 26;

    private const string SystemUi = "com.android.systemui";

    /// <summary>The Stay in control question and focus block screen (<c>ControlActivity</c>'s fixed Java name). It
    /// stands in front of the app being opened, so it is neither time in Onyx nor a reason to count that app as
    /// opened again once it is answered.</summary>
    private const string ControlScreen = "onyx.control.ControlActivity";

    /// <summary>Events are read from this long before the first bucket, so apps opened earlier are seen.</summary>
    private static readonly TimeSpan s_LookBehind = TimeSpan.FromHours(6);

    private static Context Context => Application.Context;

    public static bool HasUsageAccess()
    {
        var appOps = (AppOpsManager)Context.GetSystemService(Context.AppOpsService)!;
        var mode = OperatingSystem.IsAndroidVersionAtLeast(29)
            ? appOps.UnsafeCheckOpNoThrow(AppOpsManager.OpstrGetUsageStats!, Android.OS.Process.MyUid(), Context.PackageName!)
#pragma warning disable CA1422
            : appOps.CheckOpNoThrow(AppOpsManager.OpstrGetUsageStats!, Android.OS.Process.MyUid(), Context.PackageName!);
#pragma warning restore CA1422
        return mode == AppOpsManagerMode.Allowed;
    }

    private static readonly ForegroundApp s_Device = new(DeviceActivity.Identifier, DeviceActivity.Name);

    /// <summary>Hourly buckets from <paramref name="fromHour"/> (UTC) up to now, with app opens and unlocks.</summary>
    public List<UsageEntryDto> ReadBuckets(DateTime fromHour, DateTimeOffset now)
    {
        var activity = ReadActivity(new DateTimeOffset(fromHour) - s_LookBehind, now);
        return UsageBuckets.FromIntervals(activity.Intervals.Select(i => (i.App, i.Start, i.End)),
                activity.Opens.Concat(activity.Unlocks.Select(at => (s_Device, at))))
            .Where(e => e.BucketStart >= fromHour)
            .ToList();
    }

    /// <summary>When which app was in front, from Android's event log (reminders, focus mode).</summary>
    public List<ActivityInterval> ReadIntervals(DateTimeOffset from, DateTimeOffset now) => ReadActivity(from, now).Intervals;

    /// <summary>Foreground intervals, when an app was opened, and when the device was unlocked.</summary>
    /// <remarks>An app counts as opened when its first activity resumes after another app was in front, or after
    /// the screen was off or locked; switching between activities of the same app is not an open.</remarks>
    private (List<ActivityInterval> Intervals, List<(ForegroundApp App, DateTimeOffset At)> Opens, List<DateTimeOffset> Unlocks)
        ReadActivity(DateTimeOffset from, DateTimeOffset now)
    {
        var manager = (UsageStatsManager)Context.GetSystemService(Context.UsageStatsService)!;
        var events = manager.QueryEvents(from.ToUnixTimeMilliseconds(), now.ToUnixTimeMilliseconds());
        if (events is null)
            return ([], [], []);

        var opens = new List<(ForegroundApp, DateTimeOffset)>();
        var unlocks = new List<DateTimeOffset>();
        string? lastInFront = null;

        var ignored = IgnoredPackages();
        var apps = new Dictionary<string, ForegroundApp>();
        var intervals = new List<(ForegroundApp, DateTimeOffset, DateTimeOffset)>();

        // An app counts as in front from the first resumed activity until the last one is paused or stopped.
        var resumed = new Dictionary<string, HashSet<string>>();
        var since = new Dictionary<string, DateTimeOffset>();

        ForegroundApp AppOf(string package)
        {
            if (!apps.TryGetValue(package, out var app))
                apps[package] = app = Describe(package);
            return app;
        }

        void Close(string package, DateTimeOffset at)
        {
            resumed.Remove(package);
            if (since.Remove(package, out var start) && at > start && !ignored.Contains(package))
                intervals.Add((AppOf(package), start, at));
        }

        var evt = new UsageEvents.Event();
        while (events.HasNextEvent)
        {
            events.GetNextEvent(evt);
            var package = evt.PackageName;
            var at = DateTimeOffset.FromUnixTimeMilliseconds(evt.TimeStamp);
            if (evt.ClassName == ControlScreen && package == Context.PackageName)
                continue;

            switch ((int)evt.EventType)
            {
                case ActivityResumed when package is not null:
                    if (!resumed.TryGetValue(package, out var activities))
                        resumed[package] = activities = [];
                    if (activities.Count == 0)
                    {
                        since[package] = at;
                        if (!ignored.Contains(package) && package != lastInFront)
                            opens.Add((AppOf(package), at));
                    }
                    activities.Add(evt.ClassName ?? "");
                    // Home screen and back into the same app is an open; the notification shade over it is not.
                    if (package != SystemUi)
                        lastInFront = ignored.Contains(package) ? null : package;
                    break;

                case ActivityPaused or ActivityStopped when package is not null:
                    if (resumed.TryGetValue(package, out var open))
                    {
                        open.Remove(evt.ClassName ?? "");
                        if (open.Count == 0)
                            Close(package, at);
                    }
                    break;

                case ScreenNonInteractive or KeyguardShown or DeviceShutdown:
                    foreach (var p in resumed.Keys.ToList())
                        Close(p, at);
                    lastInFront = null;
                    break;

                case KeyguardHidden:
                    unlocks.Add(at);
                    break;
            }
        }

        // Still in front right now.
        foreach (var p in resumed.Keys.ToList())
            Close(p, now);

        return (intervals.OrderBy(i => i.Item2).Select(i => new ActivityInterval(i.Item1, i.Item2, i.Item3)).ToList(),
            opens, unlocks);
    }

    public byte[]? GetIconPng(string appIdentifier)
    {
        const string prefix = "android:";
        if (!appIdentifier.StartsWith(prefix))
            return null;

        try
        {
            var icon = Context.PackageManager!.GetApplicationIcon(appIdentifier[prefix.Length..]);
            return ToPng(icon, 96);
        }
        catch (PackageManager.NameNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Name and Android category of an installed app.</summary>
    internal static ForegroundApp Describe(string package)
    {
        var pm = Context.PackageManager!;
        try
        {
            var info = pm.GetApplicationInfo(package, 0);
            var name = info.LoadLabel(pm) ?? package;
            string? category = null;
            if (OperatingSystem.IsAndroidVersionAtLeast(26) && info.Category != ApplicationCategories.Undefined)
                category = info.Category.ToString();
            return new ForegroundApp("android:" + package, name, category);
        }
        catch (PackageManager.NameNotFoundException)
        {
            // Uninstalled since, or not visible to this app.
            return new ForegroundApp("android:" + package, package);
        }
    }

    /// <summary>The launcher (home screen) and the system UI are not "usage". Onyx itself is: time spent looking at
    /// your statistics is screen time too (only its question screen is left out, see <see cref="ControlScreen"/>).</summary>
    private static HashSet<string> IgnoredPackages()
    {
        var ignored = new HashSet<string> { SystemUi };

        var home = new Intent(Intent.ActionMain).AddCategory(Intent.CategoryHome);
        foreach (var info in Context.PackageManager!.QueryIntentActivities(home, PackageInfoFlags.MatchDefaultOnly))
            if (info.ActivityInfo?.PackageName is { } launcher)
                ignored.Add(launcher);

        return ignored;
    }

    private static byte[] ToPng(Drawable drawable, int size)
    {
        using var bitmap = Bitmap.CreateBitmap(size, size, Bitmap.Config.Argb8888!)!;
        using var canvas = new Canvas(bitmap);
        drawable.SetBounds(0, 0, size, size);
        drawable.Draw(canvas);

        using var stream = new MemoryStream();
        bitmap.Compress(Bitmap.CompressFormat.Png!, 100, stream);
        return stream.ToArray();
    }
}
