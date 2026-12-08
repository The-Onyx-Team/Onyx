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
    /// <summary>Days of usage loaded: the goal history plus a little, which also covers every event still listed
    /// that a user can have joined while it ran.</summary>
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

        var from = today.AddDays(-LoadDays).ToDateTime(TimeOnly.MinValue);
        var rows = await usage.GetUsageDataAsync(TimeZoneInfo.ConvertTimeToUtc(from, zone), DateTime.UtcNow.AddHours(2));
        var deviceList = await devices.GetDevices();
        var names = deviceList.ToDictionary(d => d.Id, d => d.Name);
        var platforms = deviceList.ToDictionary(d => d.Id, d => d.Platform);

        // Events the user joined
        var progress = new Dictionary<int, EventProgress>();
        var found = new List<EarnedBadge>();
        foreach (var e in community.Events.Where(e => e.Mine is not null))
        {
            var p = EventEvaluator.Evaluate(e, rows, zone, today, platforms);
            progress[e.Id] = p;
            if (p.Status == EventStatus.Completed)
                found.Add(new EarnedBadge { Id = Badges.ForEvent(e.Id), EarnedOn = e.EndsOn, Title = e.Title });
            // A failed or completed result doesn't change any more.
            if (e.Mine!.Status is EventStatus.Completed or EventStatus.Failed
                || (e.Mine.Status == p.Status && e.Mine.DaysMet == p.DaysMet))
                continue;
            try
            {
                await api.SendAuthorizedAsync<object?>(HttpMethod.Put, $"/api/community/events/{e.Id}/status",
                    new EventStatusDto(p.Status, p.DaysMet));
            }
            catch (HttpRequestException ex)
            {
                logger.LogWarning(ex, "Could not report the status of event {Event}", e.Id);
            }
        }

        // Badges
        var goals = settings.Goals.Select(g => GoalEvaluator.Evaluate(g, rows, zone, today, names)).ToList();
        found.AddRange(BadgeEvaluator.Evaluate(rows, goals, zone, today));
        List<EarnedBadge> added = [];
        if (found.Any(b => settings.Badges.All(e => e.Id != b.Id)))
            settings = await vault.UpdateSettingsAsync(s => added = BadgeEvaluator.Merge(s, found));

        if (settings.Community.ShowBadges && !SameBadges(community.MyProfile, settings.Badges))
        {
            try
            {
                await PublishAsync(settings.Badges);
                community = await GetAsync();
            }
            catch (HttpRequestException ex)
            {
                logger.LogWarning(ex, "Could not publish the badges");
            }
        }
        else if (community.Events.Any(e => e.Mine is not null && progress.TryGetValue(e.Id, out var p)
                                           && (e.Mine.Status != p.Status || e.Mine.DaysMet != p.DaysMet)))
        {
            community = await GetAsync();
        }

        return new CommunityState(community, settings.Badges.OrderByDescending(b => b.EarnedOn).ToList(), added,
            settings.Community.ShowBadges, progress);
    }

    /// <summary>Turns showing the badges on the community page on or off.</summary>
    /// <returns>Null on success, otherwise a message for the user.</returns>
    public async Task<string?> SetShowBadgesAsync(bool show)
    {
        try
        {
            var settings = await vault.UpdateSettingsAsync(s => s.Community.ShowBadges = show);
            if (show)
                await PublishAsync(settings.Badges);
            else
                await api.SendAuthorizedAsync<object?>(HttpMethod.Delete, "/api/community/profile");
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

    private static bool SameBadges(PublicProfileDto? profile, IReadOnlyList<EarnedBadge> badges) =>
        profile is not null && profile.Badges.Select(b => b.Id).ToHashSet().SetEquals(badges.Select(b => b.Id));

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
