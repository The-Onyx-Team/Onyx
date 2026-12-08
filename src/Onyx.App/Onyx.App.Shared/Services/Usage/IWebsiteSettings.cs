using Onyx.Collector.Core.Crypto;

namespace Onyx.App.Shared.Services.Usage;

/// <summary>A website recorded recently or with settings of the user's own.</summary>
/// <param name="Time">Time on it in the period looked at.</param>
/// <param name="Settings">The user's settings for exactly this domain; null if none.</param>
public sealed record WebsiteEntry(string Domain, TimeSpan Time, WebsiteSettings? Settings);

/// <summary>The signed-in user's website recording settings (shared by all their devices, encrypted).</summary>
public interface IWebsiteSettings
{
    /// <summary>Websites never recorded, normalized and sorted.</summary>
    Task<List<string>> GetExcludedDomainsAsync();

    /// <summary>Replaces the exclusion list. Time already recorded for newly excluded websites (and their
    /// subdomains) keeps counting for the browser, but loses the domain.</summary>
    /// <returns>The stored, normalized list.</returns>
    /// <exception cref="ArgumentException">An entry is not a valid domain.</exception>
    Task<List<string>> SetExcludedDomainsAsync(IReadOnlyList<string> domains);

    /// <summary>Websites recorded in the last <paramref name="days"/> days and those with settings, most used
    /// first.</summary>
    Task<List<WebsiteEntry>> GetWebsitesAsync(int days = 90);

    /// <summary>Sets the category and the app a website belongs to; both null removes the user's settings.</summary>
    /// <exception cref="ArgumentException">The domain is not valid.</exception>
    Task SetWebsiteAsync(string domain, string? category, string? app);

    /// <summary>Removes the website from all recorded usage. Browser time is kept.</summary>
    /// <param name="progress">Called with a short status while rows are rewritten.</param>
    Task DeleteWebsiteHistoryAsync(Action<string>? progress = null);
}
