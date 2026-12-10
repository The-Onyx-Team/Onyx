using Android.AccessibilityServices;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Provider;
using Android.Views.Accessibility;
using Microsoft.Extensions.DependencyInjection;
using Onyx.App.UsageData;
using Onyx.Collector.Core;
using Onyx.Collector.Core.Control;
using Onyx.Collector.Core.Crypto;
using Onyx.Collector.Core.Reminders;
using Application = Android.App.Application;

namespace Onyx.App.Control;

/// <summary>
/// Stay in control mode and focus mode's blocking: notices which app comes to the front (an accessibility service,
/// the only way Android tells an app this immediately) and shows <see cref="ControlActivity"/> over it when a
/// question is due or focus mode blocks it. It only receives window changes, never their content. The user turns it
/// on in Android's accessibility settings.
/// </summary>
// A fixed Java name: Android remembers an enabled accessibility service by it.
[Service(Name = "onyx.control.StayInControlService", Label = "@string/stay_in_control_label", Permission = "android.permission.BIND_ACCESSIBILITY_SERVICE", Exported = true)]
[IntentFilter(["android.accessibilityservice.AccessibilityService"])]
[MetaData("android.accessibilityservice", Resource = "@xml/stay_in_control")]
public class StayInControlService : AccessibilityService
{
    /// <summary>Settings are read from the server at most this often (the reminder worker also refreshes them).</summary>
    private static readonly TimeSpan s_RefreshInterval = TimeSpan.FromMinutes(1);

    /// <summary>Before blocking with settings older than this, ask the server first: focus mode may have been ended
    /// or paused on another device in the meantime.</summary>
    private static readonly TimeSpan s_ConfirmBlockAfter = TimeSpan.FromSeconds(30);

    /// <summary>Which apps were answered for, shared with the question screen.</summary>
    public static StayInControl Gate { get; } = new(TimeProvider.System);

    private readonly Dictionary<string, (bool Launchable, string? Category)> m_Apps = new();
    private HashSet<string> m_Exempt = [];
    private HashSet<string> m_Overlays = [];
    private VaultSettings? m_Settings;
    private DateTime m_SettingsTime;
    private DateTime m_LastRefresh;
    private Task? m_Refreshing;
    private string? m_InFront;
    private int? m_DeviceId;

    /// <summary>Whether the user turned the service on in Android's settings.</summary>
    public static bool IsEnabled()
    {
        var context = Application.Context;
        var enabled = Settings.Secure.GetString(context.ContentResolver, Settings.Secure.EnabledAccessibilityServices);
        if (string.IsNullOrEmpty(enabled))
            return false;
        var me = new ComponentName(context, Java.Lang.Class.FromType(typeof(StayInControlService)));
        return enabled.Split(':').Any(entry => ComponentName.UnflattenFromString(entry) is { } c && c.Equals(me));
    }

    public static void OpenSettings()
    {
        var intent = new Intent(Settings.ActionAccessibilitySettings);
        intent.SetFlags(ActivityFlags.NewTask);
        Application.Context.StartActivity(intent);
    }

    protected override void OnServiceConnected()
    {
        base.OnServiceConnected();
        m_Overlays = Overlays();
        m_Exempt = AlwaysExempt();
        _ = LoadDeviceIdAsync();
    }

    public override void OnAccessibilityEvent(AccessibilityEvent? e)
    {
        if (e is not { EventType: EventTypes.WindowStateChanged } || e.PackageName?.ToString() is not { } package)
            return;
        if (!m_Overlays.Contains(package))
            m_InFront = package;
        if (m_Exempt.Contains(package))
            return;

        if (CurrentSettings() is not { } settings || (!settings.Control.Enabled && !settings.Focus.Block))
            return;

        // Only apps the user opens: system dialogs, keyboards and overlays come from packages without a launcher entry.
        var (launchable, reported) = AppInfo(package);
        if (!launchable)
            return;

        var identifier = "android:" + package;
        // Focus mode first: a blocked app doesn't open, whatever the answer.
        if (BlockedUntil(settings, identifier, reported) is { } until)
        {
            if (DateTime.UtcNow - m_LastRefresh > s_ConfirmBlockAfter)
                _ = CoverIfStillBlockedAsync(package, identifier, reported);
            else
                Cover(package, until);
            return;
        }

        if (Gate.ShouldAsk(settings.Control, m_DeviceId, identifier, settings.CategoryOf(identifier, reported)))
            Cover(package, null);
    }

    private DateTimeOffset? BlockedUntil(VaultSettings settings, string identifier, string? reported) =>
        ReminderEngine.FocusBlockedUntil(settings, m_DeviceId, identifier, reported, DateTimeOffset.UtcNow, TimeZoneInfo.Local);

    /// <summary>Reads the settings from the server, then blocks the app if it is still in front and they still say
    /// so (offline: the saved settings decide). The app shows for the moment the request takes.</summary>
    private async Task CoverIfStillBlockedAsync(string package, string identifier, string? reported)
    {
        await RefreshAsync();
        if (m_InFront == package && CurrentSettings() is { } settings
            && BlockedUntil(settings, identifier, reported) is { } until)
            Cover(package, until);
    }

    /// <summary>Shows the question, or with <paramref name="blockedUntil"/> the focus block screen, over the app.</summary>
    private void Cover(string package, DateTimeOffset? blockedUntil)
    {
        var intent = new Intent(this, typeof(ControlActivity));
        intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.NoAnimation);
        intent.PutExtra(ControlActivity.PackageExtra, package);
        if (blockedUntil is { } until)
            intent.PutExtra(ControlActivity.BlockedUntilExtra, until.ToUnixTimeMilliseconds());
        StartActivity(intent);
    }

    public override void OnInterrupt()
    {
    }

    /// <summary>The saved settings, re-read when the file changed; refreshed from the server in the background.</summary>
    private VaultSettings? CurrentSettings()
    {
        var fileTime = AndroidReminders.SavedSettingsTime;
        if (m_Settings is null || fileTime != m_SettingsTime)
        {
            m_Settings = AndroidReminders.ReadSavedSettings();
            m_SettingsTime = fileTime;
        }

        if (DateTime.UtcNow - m_LastRefresh > s_RefreshInterval)
            _ = RefreshAsync();

        return m_Settings;
    }

    /// <summary>Reads the settings from the server into the saved file (one request at a time).</summary>
    private Task RefreshAsync()
    {
        if (m_Refreshing is { IsCompleted: false } running)
            return running;
        m_LastRefresh = DateTime.UtcNow;
        return m_Refreshing = RefreshCoreAsync();

        static async Task RefreshCoreAsync()
        {
            try
            {
                if (IPlatformApplication.Current?.Services.GetService<AndroidReminders>() is { } reminders)
                    await reminders.RefreshSettingsAsync();
            }
            catch (Exception)
            {
                // The saved settings stay in use.
            }
        }
    }

    private async Task LoadDeviceIdAsync()
    {
        try
        {
            if (IPlatformApplication.Current?.Services.GetService<ICredentialStore>() is { } store)
                m_DeviceId = (await store.LoadAsync())?.DeviceId;
        }
        catch (Exception)
        {
            // Without the id, settings limited to certain devices don't apply here.
        }
    }

    private (bool Launchable, string? Category) AppInfo(string package)
    {
        if (!m_Apps.TryGetValue(package, out var info))
        {
            var launchable = PackageManager!.GetLaunchIntentForPackage(package) is not null;
            m_Apps[package] = info = (launchable, launchable ? AndroidUsageReader.Describe(package).Category : null);
        }

        return info;
    }

    /// <summary>Onyx, the home screen, the system UI, settings, keyboards and the phone (emergency calls) never ask
    /// and are never blocked.</summary>
    private HashSet<string> AlwaysExempt()
    {
        var exempt = new HashSet<string>(m_Overlays) { PackageName!, "com.android.settings" };
        var pm = PackageManager!;
        foreach (var intent in new[]
                 {
                     new Intent(Intent.ActionMain).AddCategory(Intent.CategoryHome),
                     new Intent(Intent.ActionDial)
                 })
        foreach (var info in pm.QueryIntentActivities(intent, PackageInfoFlags.MatchDefaultOnly))
            if (info.ActivityInfo?.PackageName is { } name)
                exempt.Add(name);

        return exempt;
    }

    /// <summary>The system UI and keyboards: their windows show over an app without leaving it.</summary>
    private HashSet<string> Overlays()
    {
        var overlays = new HashSet<string> { "com.android.systemui" };
        if (GetSystemService(InputMethodService) is Android.Views.InputMethods.InputMethodManager imm)
            foreach (var method in imm.EnabledInputMethodList ?? [])
                if (method.PackageName is { } name)
                    overlays.Add(name);
        return overlays;
    }
}
