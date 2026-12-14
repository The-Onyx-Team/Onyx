using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Onyx.Collector.Core.Crypto;

namespace Onyx.Collector.Core.Reminders;

/// <summary>Shows a notification on the device (toast, libnotify, ...).</summary>
public interface INudgeNotifier
{
    void Show(Nudge nudge);
}

/// <summary>Gets an app out of the way while focus mode blocks it (Windows: minimises its window).</summary>
public interface IAppBlocker
{
    /// <param name="app">The app as the tracker last saw it in front (with its process id).</param>
    /// <returns>Whether it was blocked (false if it is no longer in front or can't be moved).</returns>
    bool Block(ForegroundApp app);
}

/// <summary>
/// Reminders and focus mode for the desktop collectors (Windows, Linux): checks the <see cref="ActivityLog"/>
/// against the user's settings every half minute and shows what is due. The settings are read again every minute,
/// so changes made on another device arrive soon; changes made on this device arrive at once
/// (<see cref="UseSettings"/>). With a <paramref name="blocker"/>, apps that focus mode blocks are moved out of the
/// way within a few seconds of coming to the front.
/// </summary>
public sealed class DesktopReminders(
    OnyxApiClient api,
    ICredentialStore credentials,
    ActivityLog activity,
    INudgeNotifier notifier,
    TimeProvider time,
    ILogger? logger = null,
    IAppBlocker? blocker = null)
{
    public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);
    /// <summary>How often the settings are read from the server: short, because a device must not go on blocking apps
    /// for long after focus mode was ended or paused elsewhere.</summary>
    public static readonly TimeSpan SettingsInterval = TimeSpan.FromMinutes(1);

    /// <summary>How often a blocking device looks at the app in front.</summary>
    public static readonly TimeSpan BlockInterval = TimeSpan.FromSeconds(2);

    /// <summary>The latest interval must have ended this recently to be what is in front now.</summary>
    private static readonly TimeSpan s_InFront = TimeSpan.FromSeconds(10);

    /// <summary>How often the same app's block is announced while the user keeps opening it.</summary>
    private static readonly TimeSpan s_BlockNoticeRepeat = TimeSpan.FromMinutes(1);

    private readonly ILogger m_Logger = logger ?? NullLogger.Instance;
    private readonly ReminderState m_State = new();
    private volatile VaultSettings? m_Settings;
    private DateTimeOffset m_SettingsRead = DateTimeOffset.MinValue;
    private int? m_DeviceId;

    public async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(blocker is null ? CheckInterval : BlockInterval, time);
        var lastCheck = DateTimeOffset.MinValue;
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (time.GetUtcNow() - lastCheck >= CheckInterval - BlockInterval / 2)
                {
                    lastCheck = time.GetUtcNow();
                    await CheckAsync(ct);
                }
                else
                    BlockIfDue();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Uses settings the user just saved on this device, instead of waiting for the next read.</summary>
    public void UseSettings(VaultSettings settings) => m_Settings = settings;

    /// <summary>One check. Public so tests and hosts with their own loop can drive it.</summary>
    public async Task CheckAsync(CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        if (m_Settings is null || now - m_SettingsRead >= SettingsInterval)
        {
            try
            {
                m_Settings = await api.GetVaultSettingsAsync(ct) ?? m_Settings;
                m_SettingsRead = now;
            }
            catch (Exception e) when (e is HttpRequestException or NotSignedInException or TaskCanceledException)
            {
                // Offline or locked: keep using the last settings.
                m_SettingsRead = now;
                m_Logger.LogDebug(e, "Could not read the settings for reminders");
            }
        }

        if (m_Settings is not { } settings || (settings.Reminders.Count == 0 && settings.Focus.Until is null && settings.Focus.Schedules.Count == 0))
            return;

        var deviceId = m_DeviceId = (await credentials.LoadAsync())?.DeviceId;
        BlockIfDue();
        foreach (var nudge in ReminderEngine.Evaluate(settings, deviceId, activity.Snapshot(), now,
                     time.LocalTimeZone, m_State, blocksApps: blocker is not null))
        {
            try
            {
                notifier.Show(nudge);
            }
            catch (Exception e)
            {
                m_Logger.LogWarning(e, "Could not show a notification");
            }
        }
    }

    /// <summary>Blocks the app in front if focus mode blocks it, and says so (at most once a minute per app).
    /// Uses the settings the last <see cref="CheckAsync"/> read.</summary>
    /// <returns>Whether an app was blocked.</returns>
    public bool BlockIfDue()
    {
        if (blocker is null || m_Settings is not { Focus.Block: true } settings || activity.Latest() is not { } latest)
            return false;
        var now = time.GetUtcNow();
        if (now - latest.End > s_InFront
            || ReminderEngine.FocusBlockedUntil(settings, m_DeviceId, latest.App.Identifier, latest.App.Category, now,
                time.LocalTimeZone) is not { } until)
            return false;

        bool blocked;
        try
        {
            blocked = blocker.Block(latest.App);
        }
        catch (Exception e)
        {
            m_Logger.LogWarning(e, "Could not block {App}", latest.App.Identifier);
            return false;
        }

        var key = $"b|{latest.App.Identifier}";
        if (blocked && now - m_State.Shown.GetValueOrDefault(key) >= s_BlockNoticeRepeat)
        {
            m_State.Shown[key] = now;
            try
            {
                notifier.Show(new Nudge(key, "Focus mode", ReminderEngine.BlockedMessage(latest.App.Name, until, time.LocalTimeZone)));
            }
            catch (Exception e)
            {
                m_Logger.LogWarning(e, "Could not show a notification");
            }
        }

        return blocked;
    }
}
