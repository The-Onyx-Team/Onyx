using Onyx.Data.ApiSchema;

namespace Onyx.App.Shared.Services.Usage;

/// <summary>Usage data of the signed-in user, decrypted on this device.</summary>
public interface IUsageDataService
{
    /// <summary>Hourly buckets that start within [<paramref name="startTime"/>, <paramref name="endTime"/>), with
    /// the user's own app names and categories. Apps with the same name share one <see cref="UsageDto.AppId"/>.
    /// Hidden apps, apps in hidden categories and websites in hidden categories are left out, unless
    /// <paramref name="includeHidden"/> (for results hiding mustn't change, such as badges and events).</summary>
    Task<List<UsageDto>> GetUsageDataAsync(DateTime startTime, DateTime endTime, int? deviceId = null,
        bool includeHidden = false);

    /// <summary>The same usage, and how often the devices were unlocked in each hour (only devices that record
    /// unlocks, i.e. Android).</summary>
    Task<(List<UsageDto> Usage, List<DeviceUnlocks> Unlocks)> GetUsageAndUnlocksAsync(DateTime startTime,
        DateTime endTime, int? deviceId = null, bool includeHidden = false);
}
