using Namaz.Core.Analytics;
using Namaz.Core.Domain;
using Xunit;

namespace Namaz.Core.Tests;

public class StatisticsTests
{
    private sealed class Builder
    {
        private long _id;

        public List<PrayerOccurrence> Items { get; } = new();

        public Builder Day(DateOnly date, params PrayerStatus[] statuses)
        {
            for (var i = 0; i < 5; i++)
            {
                Items.Add(new PrayerOccurrence
                {
                    Id = ++_id,
                    LocalDate = date,
                    Prayer = (Prayer)i,
                    Status = statuses.Length > i ? statuses[i] : PrayerStatus.Prayed,
                    Scheduled = new DateTimeOffset(date.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero),
                    Location = new GeoLocation { City = "Test", Latitude = 1, Longitude = 1, TimeZoneId = "UTC" }
                });
            }

            return this;
        }

        public Builder Tahajjud(DateOnly date, PrayerStatus status = PrayerStatus.Unknown)
        {
            Items.Add(new PrayerOccurrence
            {
                Id = ++_id,
                LocalDate = date,
                Prayer = Prayer.Tahajjud,
                Status = status,
                Scheduled = new DateTimeOffset(date.ToDateTime(new TimeOnly(1, 30)), TimeSpan.Zero),
                Location = new GeoLocation { City = "Test", Latitude = 1, Longitude = 1, TimeZoneId = "UTC" }
            });

            return this;
        }
    }

    [Fact]
    public void Unknown_IsNotCountedAsMissed()
    {
        var today = new DateOnly(2026, 11, 10);
        var builder = new Builder()
            .Day(today.AddDays(-2), PrayerStatus.Prayed, PrayerStatus.Prayed, PrayerStatus.Prayed, PrayerStatus.Prayed, PrayerStatus.Prayed)
            .Day(today.AddDays(-1), PrayerStatus.Unknown, PrayerStatus.Unknown, PrayerStatus.Missed, PrayerStatus.Prayed, PrayerStatus.Qaza)
            .Day(today, PrayerStatus.Prayed, PrayerStatus.Unknown, PrayerStatus.Unknown, PrayerStatus.Unknown, PrayerStatus.Unknown);

        var stats = PrayerStatistics.Calculate(builder.Items, new StatisticsFilter(today.AddDays(-2), today), today);

        Assert.Equal(15, stats.Overall.Total);
        Assert.Equal(7, stats.Overall.Prayed);
        Assert.Equal(1, stats.Overall.Missed);
        Assert.Equal(1, stats.Overall.Qaza);
        Assert.Equal(6, stats.Overall.Unknown);
        Assert.Equal(0, stats.Overall.Pending);
        Assert.Equal(77.8, stats.Overall.ConsistencyPercent, 1);
        Assert.Equal(46.7, stats.OverallRate, 1);
    }

    [Fact]
    public void Qaza_IsRecordedButNeverCountedAsPrayed()
    {
        var today = new DateOnly(2026, 11, 10);
        var builder = new Builder()
            .Day(today, PrayerStatus.Prayed, PrayerStatus.Qaza, PrayerStatus.Prayed,
                PrayerStatus.Prayed, PrayerStatus.Missed);

        var stats = PrayerStatistics.Calculate(builder.Items, new StatisticsFilter(today, today), today);

        Assert.Equal(5, stats.Overall.Total);
        Assert.Equal(3, stats.Overall.Prayed);
        Assert.Equal(1, stats.Overall.Qaza);
        Assert.Equal(1, stats.Overall.Missed);
        Assert.Equal(5, stats.Overall.Recorded);
        Assert.Equal(60, stats.Overall.ConsistencyPercent);
        Assert.Equal(60, stats.OverallRate);
        Assert.Equal(1, stats.ByPrayer[Prayer.Dhuhr].Qaza);
        Assert.False(stats.Days[0].IsComplete);
        Assert.Equal(0, stats.CurrentStreak);
    }

    [Fact]
    public void Qaza_IsResolvedAndNeverAwaiting()
    {
        Assert.True(PrayerStatus.Qaza.IsResolved());
        Assert.False(PrayerStatus.Qaza.IsUnresolved());
        Assert.Equal("Qaza", PrayerStatus.Qaza.ToDisplayName());
    }

    [Fact]
    public void PerPrayerConsistency_IsCalculatedSeparately()
    {
        var today = new DateOnly(2026, 11, 10);
        var builder = new Builder()
            .Day(today.AddDays(-1), PrayerStatus.Prayed, PrayerStatus.Missed, PrayerStatus.Prayed, PrayerStatus.Prayed, PrayerStatus.Prayed)
            .Day(today, PrayerStatus.Prayed, PrayerStatus.Prayed, PrayerStatus.Missed, PrayerStatus.Prayed, PrayerStatus.Prayed);

        var stats = PrayerStatistics.Calculate(builder.Items, new StatisticsFilter(today.AddDays(-1), today), today);

        Assert.Equal(100, stats.ByPrayer[Prayer.Fajr].ConsistencyPercent);
        Assert.Equal(50, stats.ByPrayer[Prayer.Dhuhr].ConsistencyPercent);
        Assert.Equal(50, stats.ByPrayer[Prayer.Asr].ConsistencyPercent);
        Assert.Equal(100, stats.ByPrayer[Prayer.Maghrib].ConsistencyPercent);
    }

    [Fact]
    public void Streaks_CountOnlyCompleteDays()
    {
        var today = new DateOnly(2026, 11, 10);
        var builder = new Builder();
        for (var i = 7; i >= 1; i--)
        {
            var status = i == 4 ? PrayerStatus.Missed : PrayerStatus.Prayed;
            builder.Day(today.AddDays(-i), status, status, status, status, status);
        }

        builder.Day(today, PrayerStatus.Prayed, PrayerStatus.Unknown, PrayerStatus.Unknown, PrayerStatus.Unknown, PrayerStatus.Unknown);

        var stats = PrayerStatistics.Calculate(builder.Items, new StatisticsFilter(today.AddDays(-7), today), today);

        Assert.Equal(3, stats.CurrentStreak);
        Assert.Equal(3, stats.LongestStreak);
    }

    [Fact]
    public void InProgressToday_DoesNotBreakCurrentStreak()
    {
        var today = new DateOnly(2026, 11, 10);
        var builder = new Builder()
            .Day(today.AddDays(-2))
            .Day(today.AddDays(-1))
            .Day(today, PrayerStatus.Prayed, PrayerStatus.Unknown, PrayerStatus.Unknown, PrayerStatus.Unknown, PrayerStatus.Unknown);

        var stats = PrayerStatistics.Calculate(builder.Items, new StatisticsFilter(today.AddDays(-2), today), today);

        Assert.Equal(2, stats.CurrentStreak);
        Assert.Equal(2, stats.LongestStreak);
    }

    [Fact]
    public void QazaToday_BreaksCurrentStreakImmediately()
    {
        var today = new DateOnly(2026, 11, 10);
        var builder = new Builder()
            .Day(today.AddDays(-2))
            .Day(today.AddDays(-1))
            .Day(today, PrayerStatus.Prayed, PrayerStatus.Qaza, PrayerStatus.Unknown, PrayerStatus.Unknown, PrayerStatus.Unknown);

        var stats = PrayerStatistics.Calculate(builder.Items, new StatisticsFilter(today.AddDays(-2), today), today);

        Assert.Equal(0, stats.CurrentStreak);
        Assert.Equal(2, stats.LongestStreak);
    }

    [Fact]
    public void PrayerFilter_LimitsCounts()
    {
        var today = new DateOnly(2026, 11, 10);
        var builder = new Builder()
            .Day(today, PrayerStatus.Prayed, PrayerStatus.Missed, PrayerStatus.Missed, PrayerStatus.Missed, PrayerStatus.Missed);

        var stats = PrayerStatistics.Calculate(
            builder.Items,
            new StatisticsFilter(today, today, Prayer.Fajr),
            today);

        Assert.Equal(1, stats.Overall.Total);
        Assert.Equal(1, stats.Overall.Prayed);
        Assert.Equal(0, stats.CurrentStreak);
    }

    [Fact]
    public void Tahajjud_IsRecordedButNeverCountedAsObligatory()
    {
        var today = new DateOnly(2026, 11, 10);
        var builder = new Builder()
            .Tahajjud(today, PrayerStatus.Prayed)
            .Day(today, PrayerStatus.Prayed, PrayerStatus.Prayed, PrayerStatus.Prayed, PrayerStatus.Prayed, PrayerStatus.Prayed);

        var stats = PrayerStatistics.Calculate(builder.Items, new StatisticsFilter(today, today), today);

        Assert.Equal(5, stats.Overall.Total);
        Assert.Equal(5, stats.Overall.Prayed);
        Assert.Equal(100, stats.OverallRate);
        Assert.Equal(5, Assert.Single(stats.Days).Total);
        Assert.True(stats.Days[0].IsComplete);
        Assert.Equal(1, stats.CurrentStreak);
    }

    [Fact]
    public void TahajjudFilter_CountsOnlyTahajjud()
    {
        var today = new DateOnly(2026, 11, 10);
        var builder = new Builder()
            .Tahajjud(today, PrayerStatus.Prayed)
            .Day(today, PrayerStatus.Prayed, PrayerStatus.Prayed, PrayerStatus.Prayed, PrayerStatus.Prayed, PrayerStatus.Prayed);

        var stats = PrayerStatistics.Calculate(
            builder.Items,
            new StatisticsFilter(today, today, Prayer.Tahajjud),
            today);

        Assert.Equal(1, stats.Overall.Total);
        Assert.Equal(1, stats.Overall.Prayed);
        Assert.Equal(0, stats.CurrentStreak);
    }

    [Fact]
    public void DateRange_ExcludesOutsideDays()
    {
        var today = new DateOnly(2026, 11, 10);
        var builder = new Builder()
            .Day(today.AddDays(-10))
            .Day(today.AddDays(-1))
            .Day(today);

        var stats = PrayerStatistics.Calculate(builder.Items, new StatisticsFilter(today.AddDays(-2), today), today);

        Assert.Equal(10, stats.Overall.Total);
        Assert.Equal(2, stats.Days.Count);
    }
}
