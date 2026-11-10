using Namaz.Core.Domain;
using Namaz.Core.Reminders;
using Namaz.Core.Scheduling;
using Namaz.Core.Settings;
using Xunit;

namespace Namaz.Core.Tests;

public class TahajjudTests
{
    private static readonly DateOnly Day = new(2026, 11, 10);

    private static readonly GeoLocation Karachi = new()
    {
        City = "Karachi",
        Country = "Pakistan",
        Latitude = 24.8607,
        Longitude = 67.0011,
        TimeZoneId = "Asia/Karachi"
    };

    private static AppSettings Settings() => new()
    {
        CalculationMethodId = "KARACHI",
        AsrMadhab = AsrMadhab.Shafii
    };

    [Fact]
    public void BuildDay_AddsTahajjudToTheFiveObligatoryPrayers()
    {
        var rows = PrayerCalendar.BuildDay(Day, Karachi, Settings(), new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.FromHours(5)));

        Assert.Equal(6, rows.Count);
        Assert.Equal(PrayerExtensions.Tracked.Length, rows.Count);
        Assert.Contains(rows, r => r.Prayer == Prayer.Tahajjud);
        Assert.Single(rows, r => r.Prayer == Prayer.Tahajjud);
    }

    [Fact]
    public void Tahajjud_StartsAtTheLastThirdOfTheNight()
    {
        var today = PrayerCalendar.CalculateDay(Day, Karachi, Settings());
        var yesterday = PrayerCalendar.CalculateDay(Day.AddDays(-1), Karachi, Settings());

        var night = today.Fajr - yesterday.Maghrib;
        var expected = yesterday.Maghrib + TimeSpan.FromTicks(night.Ticks * 2 / 3);

        Assert.True(today.Tahajjud > yesterday.Maghrib);
        Assert.True(today.Tahajjud < today.Fajr);
        Assert.InRange((today.Tahajjud - expected).Duration(), TimeSpan.Zero, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void Tahajjud_IsNeverReminded()
    {
        var settings = Settings();
        var policy = settings.ToReminderPolicy();

        Assert.False(policy.IsEnabledFor(Prayer.Tahajjud));
        Assert.True(policy.IsEnabledFor(Prayer.Fajr));

        Assert.False(settings.IsReminderEnabled(Prayer.Tahajjud));
        settings.SetReminderEnabled(Prayer.Tahajjud, true);
        Assert.False(settings.IsReminderEnabled(Prayer.Tahajjud));
    }

    [Fact]
    public void Recovery_SkipsTahajjudButKeepsObligatoryPrayers()
    {
        var now = new DateTimeOffset(2026, 11, 10, 9, 0, 0, TimeSpan.FromHours(5));
        var tahajjud = Occurrence(Prayer.Tahajjud, now.AddHours(-6));
        var fajr = Occurrence(Prayer.Fajr, now.AddHours(-3));

        var recoverable = RecoveryPlanner.FindRecoverable(
            new[] { tahajjud, fajr },
            lastHeartbeatUtc: now.AddHours(-8),
            nowUtc: now);

        Assert.DoesNotContain(recoverable, o => o.Prayer == Prayer.Tahajjud);
        Assert.Contains(recoverable, o => o.Prayer == Prayer.Fajr);
    }

    [Fact]
    public void DisplayOrder_PutsTahajjudBeforeFajr()
    {
        Assert.Equal(
            new[] { Prayer.Tahajjud, Prayer.Fajr, Prayer.Dhuhr, Prayer.Asr, Prayer.Maghrib, Prayer.Isha },
            PrayerExtensions.Tracked.OrderBy(p => p.DisplayOrder()));
        Assert.All(PrayerExtensions.Obligatory, p => Assert.True(p.IsObligatory()));
        Assert.False(Prayer.Tahajjud.IsObligatory());
    }

    private static PrayerOccurrence Occurrence(Prayer prayer, DateTimeOffset scheduled) => new()
    {
        Id = (long)prayer + 1,
        LocalDate = DateOnly.FromDateTime(scheduled.DateTime),
        Prayer = prayer,
        Scheduled = scheduled,
        Status = PrayerStatus.Unknown,
        CreatedAt = scheduled,
        UpdatedAt = scheduled
    };
}
