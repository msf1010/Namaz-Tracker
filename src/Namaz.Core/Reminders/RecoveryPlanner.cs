using Namaz.Core.Domain;

namespace Namaz.Core.Reminders;

/// <summary>
/// Decides which past occurrences should be shown on the welcome-back screen. Only instances
/// that were scheduled while the app was not running (plus a short crash guard) are included;
/// old unrecorded days stay visible in history without nagging on every launch.
/// </summary>
public static class RecoveryPlanner
{
    public static IReadOnlyList<PrayerOccurrence> FindRecoverable(
        IEnumerable<PrayerOccurrence> occurrences,
        DateTimeOffset? lastHeartbeatUtc,
        DateTimeOffset nowUtc,
        TimeSpan? maxLookback = null,
        TimeSpan? crashGuard = null)
    {
        if (lastHeartbeatUtc is null)
        {
            return Array.Empty<PrayerOccurrence>();
        }

        var cutoff = OfflineCutoff(lastHeartbeatUtc.Value, nowUtc, maxLookback, crashGuard);

        return occurrences
            .Where(o => o.Prayer.IsObligatory())
            .Where(o => o.IsUnresolved && o.Scheduled <= nowUtc && o.Scheduled >= cutoff)
            .OrderBy(o => o.Scheduled)
            .ThenBy(o => (int)o.Prayer)
            .ToList();
    }

    /// <summary>First local day that needs to be materialized before recovery runs. Only days the
    /// app was offline for are filled in; a short restart must not fabricate a week of history.</summary>
    public static DateOnly RecoveryStartDate(
        DateTimeOffset lastHeartbeatUtc,
        DateTimeOffset nowUtc,
        TimeZoneInfo zone,
        TimeSpan? maxLookback = null,
        TimeSpan? crashGuard = null)
    {
        var cutoff = OfflineCutoff(lastHeartbeatUtc, nowUtc, maxLookback, crashGuard);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(cutoff, zone).DateTime);
    }

    private static DateTimeOffset OfflineCutoff(
        DateTimeOffset lastHeartbeatUtc,
        DateTimeOffset nowUtc,
        TimeSpan? maxLookback,
        TimeSpan? crashGuard)
    {
        var lookback = maxLookback ?? TimeSpan.FromDays(7);
        var guard = crashGuard ?? TimeSpan.FromMinutes(30);
        var offlineStart = lastHeartbeatUtc - guard;
        var earliest = nowUtc - lookback;
        return offlineStart > earliest ? offlineStart : earliest;
    }
}
