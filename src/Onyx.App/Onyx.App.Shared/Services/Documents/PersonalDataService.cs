using System.Globalization;
using System.Text.Json;
using Onyx.App.Shared.Services.Client;
using Onyx.App.Shared.Services.Dashboard;
using Onyx.App.Shared.Services.Goals;
using Onyx.App.Shared.Services.Usage;
using Onyx.Collector.Core;
using Onyx.Data.ApiSchema;

namespace Onyx.App.Shared.Services.Documents;

/// <summary>Everything Onyx stores about the user, readable (PDF) and machine-readable (JSON).</summary>
public sealed record PersonalDataExport(ReportDocument Document, byte[] Json);

/// <summary>
/// The personal data report (GDPR Art. 15 and 20). The server contributes what it stores in plain text; the
/// encrypted data is decrypted and summarised here, because only this device can read it.
/// </summary>
public sealed class PersonalDataService(
    OnyxApiClient api,
    VaultService vault,
    AppCatalog catalog,
    E2EUsageDataService usage,
    IServerSettings server,
    PrivateProfileService privateProfile)
{
    /// <summary>Usage before this is not searched for.</summary>
    private static readonly DateTime s_Earliest = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly JsonSerializerOptions s_Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task<PersonalDataExport> CreateAsync(TimeZoneInfo zone, Action<string>? progress = null)
    {
        progress?.Invoke("Loading your account…");
        var account = await api.SendAuthorizedAsync<PersonalDataDto>(HttpMethod.Get, "/api/user/personal-data");
        var info = await server.GetInfoAsync();
        var settings = await vault.GetSettingsAsync(refresh: true);
        var profile = await privateProfile.GetAsync(refresh: true);
        var groups = await catalog.GetGroupsAsync(refresh: true);

        progress?.Invoke("Decrypting your usage…");
        var rows = await usage.GetDecryptedAsync(s_Earliest, DateTime.UtcNow.AddHours(2));
        var groupByTag = await catalog.GroupsByTagAsync();
        var devices = account.Devices.ToDictionary(d => d.Id, d => d.Name);
        var now = DateTime.UtcNow;
        string Local(DateTime? utc) => utc is { } t
            ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(t, DateTimeKind.Utc), zone)
                .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : "–";
        string Hours(double seconds) => UsageSummary.Format(TimeSpan.FromSeconds(seconds));

        progress?.Invoke("Writing the report…");
        var document = new ReportDocument
        {
            Title = "Your personal data in Onyx",
            Subtitle = $"{account.UserName} · {account.Email} · server {server.ServerUrl} · " +
                       $"created {Local(now)} ({zone.Id})"
        };

        document.Section("About this report",
                "This report lists everything the Onyx server stores about you (right of access, Art. 15 GDPR). " +
                "Your usage data, app names, settings and goals are end-to-end encrypted: the server stores them " +
                "but cannot read them. This report was put together on your device, which holds the key. Each " +
                "section says whether the server can read what it lists. The accompanying JSON file contains the " +
                "same data in a machine-readable form (data portability, Art. 20 GDPR).")
            .Values(
                ("Operator of this server", info?.Operator),
                ("Privacy contact", info?.ContactEmail),
                ("Server location", info?.HostingLocation));

        document.Section("Account", "Readable by the server: it needs this to sign you in, send emails and let " +
                                    "friends find you. Your password is stored only as a hash.")
            .Values(
                ("User id", account.UserId),
                ("User name", account.UserName),
                ("Email address", $"{account.Email}{(account.EmailConfirmed ? " (confirmed)" : " (not confirmed)")}"),
                ("Two-factor authentication", account.TwoFactorEnabled ? "on" : "off"),
                ("Account created", Local(account.CreatedAt)),
                ("Privacy policy accepted",
                    account.PrivacyConsentAt is null ? "not recorded" : $"{Local(account.PrivacyConsentAt)}, version {account.PrivacyPolicyVersion}"),
                ("External logins", account.ExternalLogins.Count == 0 ? "none" : string.Join(", ", account.ExternalLogins)));

        document.Section("Profile", "End-to-end encrypted: the server can't read it. Your real name and a small " +
                                    "version of your picture are also sent, encrypted, to the friends you share your " +
                                    "numbers with.")
            .Values(
                ("Real name", profile.DisplayName),
                ("Phone number", profile.PhoneNumber ?? account.PhoneNumber),
                ("Profile picture", profile.Avatar is not null || account.HasAvatar ? "yes" : "no"));

        var vaultInfo = account.Vault;
        document.Section("Encryption", "How your data is protected, and what the server stores for it.")
            .Values(
                ("Turned on", Local(account.EncryptionSetUpAt)),
                ("Encryption", "AES-256-GCM, on your devices; each record is bound to your account, device, app " +
                               "and hour, so the server can't move or replay it unnoticed"),
                ("Your key", "256 bits, created on your device; the server has it only encrypted with your passphrase"),
                ("Key from your passphrase", vaultInfo is null
                    ? "–"
                    : $"PBKDF2-HMAC-SHA256, {vaultInfo.Iterations.ToString("N0", CultureInfo.InvariantCulture)} rounds, random salt"),
                ("Apps on the server", "identified by keyed hashes (HMAC-SHA256), which don't reveal the app"),
                ("Key for friends and watches", "ECDH P-256; the private key is stored encrypted with your key"),
                ("Encrypted settings", vaultInfo is null
                    ? "–"
                    : $"{Size(vaultInfo.SettingsBytes)}, saved {vaultInfo.SettingsVersion} time(s), last {Local(vaultInfo.UpdatedAt)}"),
                ("Encrypted profile", vaultInfo?.HasProfile == true ? "yes" : "no"),
                ("Encrypted usage rows", account.EncryptedUsageRows.ToString(CultureInfo.InvariantCulture)),
                ("Encrypted apps", account.EncryptedApps.ToString(CultureInfo.InvariantCulture)))
            .Paragraph("Not stored on the server: your passphrase, your recovery key, or your key in readable form. " +
                       "Your devices keep the key in the system's secure storage (apps), in the browser's session " +
                       "storage (or its local storage with \"stay unlocked\"), or in a file only you can read (Linux " +
                       "agent).")
            .Paragraph("What the server can still see: your account, your devices, at which hours data was uploaded " +
                       "and how many apps were used in each (not which ones or for how long), the size of what is " +
                       "stored, who your friends and groups are, and when your integrations published and were read.");

        document.Section("Devices", "Readable by the server: device names and platforms, with the time of the last upload.")
            .Table(["Device", "Platform", "Last upload"],
                account.Devices.Select(d => new[] { d.Name, d.Platform ?? "–", Local(d.LastSeen) }));

        var parts = rows.SelectMany(r => r.Payload.Parts.Select(p => (Row: r, Part: p))).ToList();
        var usageSection = document.Section("Usage", "End-to-end encrypted: the server can't read it.");
        if (parts.Count == 0)
        {
            usageSection.Paragraph("No usage has been recorded.");
        }
        else
        {
            usageSection.Values(
                ("First recorded hour", Local(rows.Min(r => r.Hour))),
                ("Last recorded hour", Local(rows.Max(r => r.Hour))),
                ("Total screen time", Hours(parts.Sum(p => p.Part.Seconds))),
                ("App opens", parts
                    .Where(p => p.Part.Domain is null && p.Row.Payload.AppIdentifier != DeviceActivity.Identifier)
                    .Sum(p => p.Part.Opens).ToString(CultureInfo.InvariantCulture)),
                ("Device unlocks", parts
                    .Where(p => p.Row.Payload.AppIdentifier == DeviceActivity.Identifier)
                    .Sum(p => p.Part.Opens).ToString(CultureInfo.InvariantCulture)),
                ("Hourly records", rows.Count.ToString(CultureInfo.InvariantCulture)));
            usageSection.Paragraph("Screen time per month:");
            usageSection.Bars(parts
                .GroupBy(p => TimeZoneInfo.ConvertTimeFromUtc(p.Row.Hour, zone).ToString("yyyy-MM", CultureInfo.InvariantCulture))
                .OrderBy(g => g.Key)
                .Select(g => (g.Key, (double)g.Sum(p => p.Part.Seconds), Hours(g.Sum(p => p.Part.Seconds)))));
            usageSection.Paragraph("Screen time per device:");
            usageSection.Table(["Device", "Time"], parts
                .GroupBy(p => p.Row.DeviceId)
                .OrderByDescending(g => g.Sum(p => p.Part.Seconds))
                .Select(g => new[] { devices.GetValueOrDefault(g.Key, $"removed device #{g.Key}"), Hours(g.Sum(p => p.Part.Seconds)) }),
                1);
        }

        var timeByTag = parts.GroupBy(p => p.Row.Tag).ToDictionary(g => g.Key, g => g.Sum(p => p.Part.Seconds));
        document.Section("Apps", "End-to-end encrypted: names, categories and icons as your devices reported them, " +
                                 "and your own changes.")
            .Table(["App", "Category", "Platform", "Identifier", "Time"], groups
                .SelectMany(g => g.Members.Select(m => (Group: g, Member: m)))
                .OrderByDescending(x => timeByTag.GetValueOrDefault(x.Member.Tag))
                .Select(x => new[]
                {
                    x.Member.Name + (x.Member.Hidden ? " (hidden)" : ""),
                    x.Member.Category ?? "–",
                    x.Member.Platform,
                    x.Member.Identifier,
                    Hours(timeByTag.GetValueOrDefault(x.Member.Tag))
                }), 4);

        var websites = parts.Where(p => p.Part.Domain is not null).ToList();
        var websiteSection = document.Section("Websites", "End-to-end encrypted: the server can't read them.");
        if (websites.Count == 0)
            websiteSection.Paragraph("No websites have been recorded.");
        else
            websiteSection.Table(["Website", "Category", "Belongs to app", "Time", "Visits"], websites
                .GroupBy(p => p.Part.Domain!)
                .OrderByDescending(g => g.Sum(p => p.Part.Seconds))
                .Select(g => new[]
                {
                    g.Key, settings.WebsiteOf(g.Key)?.Category ?? "–", settings.WebsiteOf(g.Key)?.App ?? "–",
                    Hours(g.Sum(p => p.Part.Seconds)), g.Sum(p => p.Part.Opens).ToString(CultureInfo.InvariantCulture)
                }), 3, 4);

        document.Section("Settings", "End-to-end encrypted: the server can't read them.")
            .Values(
                ("Categories", string.Join(", ", settings.Categories.Select(c => c.Hidden ? $"{c.Name} (hidden)" : c.Name))),
                ("Websites with settings", settings.Websites.Count == 0
                    ? "none"
                    : string.Join(", ", settings.Websites.OrderBy(w => w.Key).Select(w =>
                        $"{w.Key} ({string.Join(", ", new[] { w.Value.Category, w.Value.App is { } app ? $"app {app}" : null }.OfType<string>())})"))),
                ("Reminders", settings.Reminders.Count == 0
                    ? "none"
                    : $"{settings.Reminders.Count(r => r.Enabled)} of {settings.Reminders.Count} on"),
                ("Focus mode", settings.Focus.Schedules.Count == 0 && settings.Focus.Until is null
                    ? "not set up"
                    : $"{settings.Focus.Schedules.Count} schedule(s){(settings.Focus.Block ? ", blocks apps" : "")}"),
                ("Stay in control", settings.Control.Enabled
                    ? $"on, {settings.Control.Questions.Count} own question(s)"
                    : "off"),
                ("Saved reports", settings.CustomReports.Count == 0
                    ? "none"
                    : string.Join(", ", settings.CustomReports.Select(r => r.Title))),
                ("Excluded websites", settings.ExcludedDomains.Count == 0 ? "none" : string.Join(", ", settings.ExcludedDomains)),
                ("Integrations", settings.Integrations.Count == 0
                    ? "none"
                    : string.Join(", ", settings.Integrations.Select(i => $"{i.Name} ({i.Days} days)"))),
                ("Shared with friends", settings.Sharing.Level switch
                {
                    Collector.Core.Crypto.ShareLevel.Nothing => "nothing",
                    Collector.Core.Crypto.ShareLevel.Total => "screen time",
                    Collector.Core.Crypto.ShareLevel.Categories => "screen time and categories",
                    _ => "screen time, categories, goals and streaks"
                }))
            .Table(["Goal", "Since"], settings.Goals.Select(g => new[]
                { GoalEvaluator.Title(g, devices), g.Since.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }));

        var integrationNames = settings.Integrations.ToDictionary(i => i.Id, i => i.Name);
        var integrationSection = document.Section("Integrations",
            "Readable by the server: when each key was created, last published and last read, and the size of its " +
            "data. The numbers themselves are encrypted for the key; the server keeps only a hash of its access token.");
        if (account.Integrations is not { Count: > 0 } integrations)
            integrationSection.Paragraph("You have no integrations.");
        else
            integrationSection.Table(["Integration", "Created", "Last published", "Last read", "Size"], integrations.Select(i => new[]
            {
                integrationNames.GetValueOrDefault(i.Id, i.Id), Local(i.CreatedAt), Local(i.DataUpdatedAt), Local(i.LastUsedAt),
                Size(i.DataBytes)
            }), 4);

        var badgesSection = document.Section("Badges and community page",
            "Your badges are kept end-to-end encrypted in your settings. If you show them on the community page, the " +
            "server stores them readable, with your user name, so that others can see them. For events you join, it " +
            "stores the result your devices worked out.");
        badgesSection.Values(("Shown on the community page", account.Community?.Badges is { } shown
            ? $"yes, {shown.Count} badge(s), last updated {Local(account.Community.BadgesUpdatedAt)}"
            : "no"));
        badgesSection.Table(["Badge", "Earned"], settings.Badges.OrderBy(b => b.EarnedOn).Select(b => new[]
        {
            Community.BadgeCatalog.Get(b.Id, b.Title).Title, b.EarnedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        }));
        if (account.Community?.Events is { Count: > 0 } events)
            badgesSection.Table(["Event", "Dates", "Joined", "Status", "Days kept"], events.Select(e => new[]
            {
                e.Title,
                $"{e.StartsOn:yyyy-MM-dd} to {e.EndsOn:yyyy-MM-dd}",
                Local(e.JoinedAt),
                e.Status.ToString(),
                e.DaysMet.ToString(CultureInfo.InvariantCulture)
            }), 4);

        document.Section("Friends and groups",
                $"Readable by the server: who your friends and groups are. You have sent numbers {account.SharesSent} " +
                $"time(s) and received {account.SharesReceived}; the numbers are encrypted for each recipient.")
            .Table(["Friend", "Status", "Since"], account.Friends.Select(f => new[]
            {
                f.UserName, f.Accepted ? "friends" : f.Incoming ? "asked you" : "you asked", Local(f.Since)
            }))
            .Table(["Group", "Your role", "Members"], account.Groups.Select(g => new[]
            {
                g.Name, g.IsAdmin ? "admin" : g.Accepted ? "member" : "invited", g.Members.Count(m => m.Accepted).ToString()
            }), 2);

        // Integration keys are live credentials: the export says which integrations exist, not their secrets.
        var exportedSettings = JsonSerializer.SerializeToNode(settings, s_Json)!;
        foreach (var integration in exportedSettings["integrations"]?.AsArray() ?? [])
            integration?.AsObject().Remove("secret");

        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            generatedAt = now,
            server = server.ServerUrl,
            account,
            profile = new { profile.DisplayName, profile.PhoneNumber, profilePicture = profile.AvatarDataUrl },
            settings = exportedSettings,
            apps = groups.SelectMany(g => g.Members).Select(m => new
            {
                m.Identifier, m.ReportedName, m.ReportedCategory, name = m.Name, category = m.Category, m.Hidden
            }),
            usage = rows.SelectMany(r => r.Payload.Parts.Select(p => new
            {
                hourUtc = r.Hour,
                deviceId = r.DeviceId,
                device = devices.GetValueOrDefault(r.DeviceId),
                app = r.Payload.AppIdentifier,
                appName = groupByTag.GetValueOrDefault(r.Tag)?.Name,
                website = p.Domain,
                seconds = p.Seconds,
                opens = p.Opens
            }))
        }, s_Json);

        return new PersonalDataExport(document, json);
    }

    private static string Size(int bytes) => bytes < 1024
        ? $"{bytes} bytes"
        : $"{(bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture)} KB";
}
