using Microsoft.Extensions.Logging;
using Onyx.App.Shared.Services.Client;
using Onyx.App.Shared.Services.Goals;
using Onyx.App.Shared.Services.Usage;
using Onyx.Collector.Core;
using Onyx.Collector.Core.Crypto;
using Onyx.Data.ApiSchema;

namespace Onyx.App.Shared.Services.Community;

/// <summary>The state of the community page after <see cref="CommunityService.RefreshAsync"/>.</summary>
/// <param name="Community">As the server sees it, after this refresh's updates.</param>
/// <param name="Badges">All badges the user earned, newest first.</param>
/// <param name="NewBadges">Badges earned by this refresh.</param>
/// <param name="Events">The user's progress in the events they joined, by event id.</param>
public sealed record CommunityState(
    CommunityDto Community,
    IReadOnlyList<EarnedBadge> Badges,
    IReadOnlyList<EarnedBadge> NewBadges,
    bool ShowBadges,
    IReadOnlyDictionary<int, EventProgress> Events);

/// <summary>
/// Badges and the community page. Badges and event results are worked out here, from the decrypted data, and
/// stored in the encrypted settings; only users who agreed (<see cref="CommunitySettings.ShowBadges"/>) publish
/// their badges, and only participants report their event status.
/// </summary>
public sealed class CommunityService(
    OnyxApiClient api,
    VaultService vault,
    IUsageDataService usage,
    IDeviceManager devices,
    ILogger<CommunityService> logger)
{
    /// <summary>Days of usage loaded at least: the goal history plus a little. Older joined events without a final
    /// result load from their start (<see cref="LoadFrom"/>).</summary>
    public const int LoadDays = GoalEvaluator.HistoryDays + 7;

    public Task<CommunityDto> GetAsync() => api.SendAuthorizedAsync<CommunityDto>(HttpMethod.Get, "/api/community");

    /// <summary>
    /// Works out new badges and the status in every joined event, saves new badges in the settings, reports
    /// changed event results and, if the user agreed, publishes their badges. Called when the user opens the goals
    /// or the community page.
    /// </summary>
    public async Task<CommunityState> RefreshAsync(TimeZoneInfo zone, DateOnly today)
    {
        var community = await GetAsync();
        var settings = await vault.GetSettingsAsync();

        // Hiding an app or a category must not earn a badge or pass an event.
        var from = LoadFrom(community.Events, today).ToDateTime(TimeOnly.MinValue);
        var rows = await usage.GetUsageDataAsync(TimeZoneInfo.ConvertTimeToUtc(from, zone), DateTime.UtcNow.AddHours(2),
            includeHidden: true);
        var deviceList = await devices.GetDevices();
        var names = deviceList.ToDictionary(d => d.Id, d => d.Name);
        var platforms = deviceList.ToDictionary(d => d.Id, d => d.Platform);

        // Events the user joined
        var progress = new Dictionary<int, EventProgress>();
        var found = new List<EarnedBadge>();
        // Events the server has as completed for this user: their badges are the event badges it accepts.
        var completed = new HashSet<int>();
        var reported = false;
        foreach (var e in community.Events.Where(e => e.Mine is not null))
        {
            var p = EventEvaluator.Evaluate(e, rows, zone, today, platforms);
            progress[e.Id] = p;
            // A failed or completed result is final (the server refuses changes).
            if (e.Mine!.Status is EventStatus.Completed or EventStatus.Failed)
            {
                if (e.Mine.Status == EventStatus.Completed)
                    completed.Add(e.Id);
            }
            else if (e.Mine.Status != p.Status || e.Mine.DaysMet != p.DaysMet)
            {
                try
                {
                    await api.SendAuthorizedAsync<object?>(HttpMethod.Put, $"/api/community/events/{e.Id}/status",
                        new EventStatusDto(p.Status, p.DaysMet));
                    reported = true;
                    if (p.Status == EventStatus.Completed)
                        completed.Add(e.Id);
                }
                catch (HttpRequestException ex)
                {
                    logger.LogWarning(ex, "Could not report the status of event {Event}", e.Id);
                }
            }

            if (completed.Contains(e.Id))
                found.Add(new EarnedBadge { Id = Badges.ForEvent(e.Id), EarnedOn = e.EndsOn, Title = e.Title });
        }

        // Badges
        var goals = settings.Goals.Select(g => GoalEvaluator.Evaluate(g, rows, zone, today, names)).ToList();
        found.AddRange(BadgeEvaluator.Evaluate(rows, goals, zone, today));
        List<EarnedBadge> added = [];
        if (found.Any(b => settings.Badges.All(e => e.Id != b.Id)))
            settings = await vault.UpdateSettingsAsync(s => added = BadgeEvaluator.Merge(s, found));

        var changed = reported;
        try
        {
            if (settings.Community.ShowBadges && !SameBadges(community, completed, settings.Badges))
            {
                await PublishAsync(settings.Badges);
                changed = true;
            }
            else if (!settings.Community.ShowBadges && community.MyProfile is not null)
            {
                // Turning it off didn't reach the server (SetShowBadgesAsync): take the profile down now.
                await api.SendAuthorizedAsync<object?>(HttpMethod.Delete, "/api/community/profile");
                changed = true;
            }
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Could not update the community profile");
        }

        if (changed)
            community = await GetAsync();

        return new CommunityState(community, settings.Badges.OrderByDescending(b => b.EarnedOn).ToList(), added,
            settings.Community.ShowBadges, progress);
    }

    /// <summary>Turns showing the badges on the community page on or off.</summary>
    /// <returns>Null on success, otherwise a message for the user.</returns>
    public async Task<string?> SetShowBadgesAsync(bool show)
    {
        try
        {
            if (show)
            {
                var settings = await vault.UpdateSettingsAsync(s => s.Community.ShowBadges = true);
                await PublishAsync(settings.Badges);
            }
            else
            {
                // Taken down first: if that fails, the setting stays on and the page says so, rather than showing
                // "off" while the profile is still public. RefreshAsync also retries.
                await api.SendAuthorizedAsync<object?>(HttpMethod.Delete, "/api/community/profile");
                await vault.UpdateSettingsAsync(s => s.Community.ShowBadges = false);
            }

            return null;
        }
        catch (Exception e) when (e is HttpRequestException or NotSignedInException)
        {
            return OnyxApiClient.ErrorMessage(e);
        }
    }

    private Task PublishAsync(IEnumerable<EarnedBadge> badges) =>
        api.SendAuthorizedAsync<object?>(HttpMethod.Put, "/api/community/profile",
            new PublicProfileDto(badges.Select(b => new BadgeDto(b.Id, b.EarnedOn)).ToList()));

    /// <summary>
    /// Whether the published profile already shows what the server would accept of <paramref name="badges"/>: known
    /// badges, and event badges of events it has as completed. Event badges of events no longer listed (deleted or
    /// left) count as they are on the profile, so a badge the server drops doesn't republish on every visit.
    /// </summary>
    public static bool SameBadges(CommunityDto community, IReadOnlySet<int> completed, IReadOnlyList<EarnedBadge> badges)
    {
        if (community.MyProfile is not { } profile)
            return false;
        var shown = profile.Badges.Select(b => b.Id).ToHashSet();
        var listed = community.Events.Select(e => e.Id).ToHashSet();
        var expected = badges.Select(b => b.Id)
            .Where(id => Badges.EventOf(id) is { } e
                ? listed.Contains(e) ? completed.Contains(e) : shown.Contains(id)
                : Badges.Known.Contains(id))
            .ToHashSet();
        return shown.SetEquals(expected);
    }

    /// <summary>The first day to load: <see cref="LoadDays"/> back, or the start of an older joined event that
    /// has no final result yet (days not loaded would count as days without use).</summary>
    public static DateOnly LoadFrom(IEnumerable<CommunityEventDto> events, DateOnly today)
    {
        var from = today.AddDays(-LoadDays);
        foreach (var e in events)
            if (e.Mine is { Status: not (EventStatus.Completed or EventStatus.Failed) } && e.StartsOn < from)
                from = e.StartsOn;
        return from;
    }

    public Task<string?> JoinAsync(int eventId) => TryAsync(HttpMethod.Post, $"/api/community/events/{eventId}/join");

    public Task<string?> LeaveAsync(int eventId) => TryAsync(HttpMethod.Delete, $"/api/community/events/{eventId}/join");

    public Task<string?> CreateEventAsync(SaveEventDto dto) => TryAsync(HttpMethod.Post, "/api/community/events", dto);

    public Task<string?> UpdateEventAsync(int eventId, SaveEventDto dto) =>
        TryAsync(HttpMethod.Put, $"/api/community/events/{eventId}", dto);

    public Task<string?> DeleteEventAsync(int eventId) => TryAsync(HttpMethod.Delete, $"/api/community/events/{eventId}");

    private async Task<string?> TryAsync(HttpMethod method, string path, object? body = null)
    {
        try
        {
            await api.SendAuthorizedAsync<object?>(method, path, body);
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or NotSignedInException)
        {
            return OnyxApiClient.ErrorMessage(e);
        }
    }
}
