using Namaz.Core.Domain;

namespace Namaz.Core.Domain;

/// <summary>
/// One persisted prayer instance. The scheduled time, timezone and location are a snapshot
/// taken when the instance was first created and are never recalculated, so history remains
/// accurate after travel, timezone changes or preference changes.
/// </summary>
public sealed class PrayerOccurrence
{
    public long Id { get; set; }
    public DateOnly LocalDate { get; set; }
    public Prayer Prayer { get; set; }
    public DateTimeOffset Scheduled { get; set; }
    public string ScheduledLocalText { get; set; } = string.Empty;
    public GeoLocation Location { get; set; } = new()
    {
        City = "Unknown",
        Latitude = 0,
        Longitude = 0,
        TimeZoneId = "UTC"
    };
    public string CalculationMethodId { get; set; } = string.Empty;
    public AsrMadhab Madhab { get; set; }
    public PrayerStatus Status { get; set; } = PrayerStatus.Unknown;
    public DateTimeOffset? ConfirmedAt { get; set; }
    public DateTimeOffset? MadeUpAt { get; set; }
    public ConfirmationSource ConfirmationSource { get; set; } = ConfirmationSource.None;
    public bool IsRetroactive { get; set; }
    public bool IsRecovered { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public bool IsUnresolved => Status.IsUnresolved();

    public string PrayerName => Prayer.ToDisplayName();

    public string ScheduledTimeText => Scheduled.ToString("yyyy-MM-ddTHH:mm");

    public string LocationLabel => Location.DisplayName;
}
