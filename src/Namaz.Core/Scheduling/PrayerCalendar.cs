using System.Globalization;
using Namaz.Core.Calculation;
using Namaz.Core.Domain;
using Namaz.Core.Settings;

namespace Namaz.Core.Scheduling;

public static class PrayerCalendar
{
    /// <summary>
    /// Builds unsaved occurrence records for a date. The location, calculation method and
    /// scheduled times are captured into each record, which makes historical rows immutable.
    /// </summary>
    public static IReadOnlyList<PrayerOccurrence> BuildDay(
        DateOnly date,
        GeoLocation location,
        AppSettings settings,
        DateTimeOffset now,
        bool recovered = false)
    {
        var times = PrayerCalculator.Calculate(date, location, settings.ToCalculationOptions());
        return PrayerExtensions.Tracked
            .Select(prayer => BuildOccurrence(date, prayer, times.TimeFor(prayer), location, settings, now, recovered))
            .ToList();
    }

    public static PrayerOccurrence BuildOccurrence(
        DateOnly date,
        Prayer prayer,
        DateTimeOffset scheduled,
        GeoLocation location,
        AppSettings settings,
        DateTimeOffset now,
        bool recovered = false)
        => new()
        {
            LocalDate = date,
            Prayer = prayer,
            Scheduled = scheduled,
            ScheduledLocalText = scheduled.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            Location = location,
            CalculationMethodId = settings.CalculationMethodId,
            Madhab = settings.AsrMadhab,
            Status = PrayerStatus.Unknown,
            ConfirmationSource = ConfirmationSource.None,
            IsRecovered = recovered,
            CreatedAt = now,
            UpdatedAt = now
        };

    public static DailyPrayerTimes CalculateDay(DateOnly date, GeoLocation location, AppSettings settings)
        => PrayerCalculator.Calculate(date, location, settings.ToCalculationOptions());
}
