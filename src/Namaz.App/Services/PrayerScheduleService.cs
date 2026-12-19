using Namaz.Core.Calculation;
using Namaz.Core.Domain;
using Namaz.Core.Scheduling;
using Namaz.Core.Settings;
using Namaz.Core.Time;
using Namaz.Data;

namespace Namaz.App.Services;

public sealed record NextPrayerInfo(Prayer Prayer, DateTimeOffset Time, DateOnly Date, bool IsTomorrow);

public sealed record CurrentPrayerInfo(PrayerOccurrence Occurrence, DateTimeOffset EndsAt);

/// <summary>
/// Materializes prayer instances for the local day and calculates today's/next schedules.
/// Rows are only ever inserted when missing; existing snapshots are what history reads from.
/// </summary>
public sealed class PrayerScheduleService
{
    private readonly OccurrenceRepository _occurrences;
    private readonly IClock _clock;

    public PrayerScheduleService(OccurrenceRepository occurrences, AppSettings settings, GeoLocation? location, IClock clock)
    {
        _occurrences = occurrences;
        _clock = clock;
        Settings = settings;
        Location = location;
    }

    public event EventHandler? Changed;

    public AppSettings Settings { get; private set; }

    public GeoLocation? Location { get; private set; }

    public DateTimeOffset Now => _clock.UtcNow;

    public TimeZoneInfo Zone => TimeZoneResolver.Resolve(Location?.TimeZoneId);

    public DateOnly TodayDate => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_clock.UtcNow, Zone).DateTime);

    public void Update(AppSettings settings, GeoLocation? location, bool applySchedule = false)
    {
        Settings = settings;
        Location = location;
        if (applySchedule && location is not null)
        {
            ApplyScheduleChange();
            return;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public DailyPrayerTimes? Calculate(DateOnly date)
        => Location is null ? null : PrayerCalendar.CalculateDay(date, Location, Settings);

    public DailyPrayerTimes? Today => Location is null ? null : Calculate(TodayDate);

    public DailyPrayerTimes? Tomorrow => Location is null ? null : Calculate(TodayDate.AddDays(1));

    /// <summary>Fajr closes at sunrise. Other windows end at the next obligatory prayer.</summary>
    public DateTimeOffset? WindowEndsAt(PrayerOccurrence occurrence)
    {
        if (Location is null || !occurrence.Prayer.IsObligatory())
        {
            return null;
        }

        if (occurrence.Prayer == Prayer.Fajr)
        {
            return PrayerCalendar.CalculateDay(occurrence.LocalDate, occurrence.Location, Settings).Sunrise;
        }

        var nextSameDay = _occurrences.GetByDate(occurrence.LocalDate)
            .Where(o => o.Prayer.IsObligatory() && o.Scheduled > occurrence.Scheduled)
            .OrderBy(o => o.Scheduled)
            .FirstOrDefault();
        if (nextSameDay is not null)
        {
            return nextSameDay.Scheduled;
        }

        var nextFajr = _occurrences.GetByDate(occurrence.LocalDate.AddDays(1))
            .FirstOrDefault(o => o.Prayer == Prayer.Fajr);
        return nextFajr?.Scheduled ?? Calculate(occurrence.LocalDate.AddDays(1))?.Fajr;
    }

    /// <summary>The obligatory prayer whose time has started, whose window is still open and
    /// which has not been answered yet. Null once it is marked (or the window closes), which is
    /// when the sidebar goes back to showing the next prayer.</summary>
    public CurrentPrayerInfo? CurrentUnrecordedPrayer()
    {
        if (Location is null)
        {
            return null;
        }

        var now = _clock.UtcNow;
        var today = TodayDate;
        PrayerOccurrence? best = null;

        // Yesterday matters because Isha's window runs past midnight.
        foreach (var date in new[] { today.AddDays(-1), today })
        {
            foreach (var occurrence in _occurrences.GetByDate(date))
            {
                if (occurrence.Prayer.IsObligatory() && occurrence.IsUnresolved && occurrence.Scheduled <= now
                    && (best is null || occurrence.Scheduled > best.Scheduled))
                {
                    best = occurrence;
                }
            }
        }

        if (best is null || WindowEndsAt(best) is not { } ends || ends <= now)
        {
            return null;
        }

        return new CurrentPrayerInfo(best, ends);
    }

    public NextPrayerInfo? NextPrayer
    {
        get
        {
            if (Location is null)
            {
                return null;
            }

            var now = _clock.UtcNow;
            var today = TodayDate;
            var times = Calculate(today);
            if (times is not null && times.NextPrayer(now) is { } next)
            {
                return new NextPrayerInfo(next.Prayer, next.Time, today, IsTomorrow: false);
            }

            var tomorrow = Calculate(today.AddDays(1));
            return tomorrow?.NextPrayer(now) is { } upcoming
                ? new NextPrayerInfo(upcoming.Prayer, upcoming.Time, tomorrow.Date, IsTomorrow: true)
                : null;
        }
    }

    public IReadOnlyList<PrayerOccurrence> EnsureDate(DateOnly date, bool recovered = false)
    {
        if (Location is null)
        {
            return _occurrences.GetByDate(date);
        }

        var day = PrayerCalendar.BuildDay(date, Location, Settings, _clock.UtcNow, recovered);
        _occurrences.InsertMissing(day);
        return _occurrences.GetByDate(date);
    }

    public IReadOnlyList<PrayerOccurrence> EnsureToday()
    {
        var today = EnsureDate(TodayDate);
        Changed?.Invoke(this, EventArgs.Empty);
        return today;
    }

    public IReadOnlyList<PrayerOccurrence> GetDay(DateOnly date) => EnsureDate(date);

    /// <summary>Fills in every missing day in the range. Used after startup or system resume so
    /// reminders can be raised for prayers that happened while Namaz was not running.</summary>
    public int EnsureWindow(DateOnly from, DateOnly to)
    {
        if (Location is null)
        {
            return 0;
        }

        var inserted = 0;
        var today = TodayDate;
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            var day = PrayerCalendar.BuildDay(date, Location, Settings, _clock.UtcNow, recovered: date < today);
            inserted += _occurrences.InsertMissing(day);
        }

        if (inserted > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return inserted;
    }

    /// <summary>Applies new coordinates/method to today's prayers that have not happened yet.
    /// A fixed time can also move today's unrecorded prayer to later today.</summary>
    public void ApplyScheduleChange()
    {
        if (Location is null)
        {
            return;
        }

        var today = TodayDate;
        var times = PrayerCalendar.CalculateDay(today, Location, Settings);
        var existing = _occurrences.GetByDate(today);
        foreach (var occurrence in existing)
        {
            var replacement = PrayerCalendar.BuildOccurrence(
                today, occurrence.Prayer, times.TimeFor(occurrence.Prayer), Location, Settings, _clock.UtcNow);
            if (occurrence.Scheduled.EqualsExact(replacement.Scheduled)
                && occurrence.Location == replacement.Location
                && occurrence.CalculationMethodId == replacement.CalculationMethodId
                && occurrence.Madhab == replacement.Madhab)
            {
                continue;
            }

            replacement.Id = occurrence.Id;
            _occurrences.UpdateFutureSchedule(replacement, _clock.UtcNow,
                moveUnresolvedToFuture: Settings.FixedTimes.For(occurrence.Prayer, today) is not null);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public static string FormatTime(DateTimeOffset time, ClockFormat format)
        => time.ToString(format == ClockFormat.TwentyFourHour ? "HH:mm" : "h:mm tt",
            System.Globalization.CultureInfo.InvariantCulture);

    public static string FormatCountdown(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        var totalHours = (int)span.TotalHours;
        return totalHours > 0
            ? $"{totalHours}h {span.Minutes}m"
            : span.Minutes > 0
                ? $"{span.Minutes}m {span.Seconds}s"
                : $"{span.Seconds}s";
    }
}
