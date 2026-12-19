using Namaz.Core.Calculation;
using Namaz.Core.Domain;
using Namaz.Core.Time;
using Xunit;

namespace Namaz.Core.Tests;

public class PrayerCalculatorTests
{
    private static readonly GeoLocation Karachi = new()
    {
        City = "Karachi",
        Country = "Pakistan",
        Latitude = 24.8607,
        Longitude = 67.0011,
        TimeZoneId = "Asia/Karachi"
    };

    private static readonly GeoLocation NewYork = new()
    {
        City = "New York",
        Country = "United States",
        Latitude = 40.7128,
        Longitude = -74.0060,
        TimeZoneId = "America/New_York"
    };

    [Fact]
    public void KarachI_ReferenceSchedule_MatchesKnownTimes()
    {
        var times = PrayerCalculator.Calculate(
            new DateOnly(2026, 11, 10),
            Karachi,
            new CalculationOptions { MethodId = "KARACHI", Madhab = AsrMadhab.Shafii });

        Assert.Equal(TimeOnly.Parse("05:26"), TimeOnly.FromDateTime(times.Fajr.DateTime));
        Assert.Equal(TimeOnly.Parse("06:45"), TimeOnly.FromDateTime(times.Sunrise.DateTime));
        Assert.Equal(TimeOnly.Parse("12:17"), TimeOnly.FromDateTime(times.Dhuhr.DateTime));
        Assert.Equal(TimeOnly.Parse("15:24"), TimeOnly.FromDateTime(times.Asr.DateTime));
        Assert.Equal(TimeOnly.Parse("17:47"), TimeOnly.FromDateTime(times.Maghrib.DateTime));
        Assert.Equal(TimeOnly.Parse("19:05"), TimeOnly.FromDateTime(times.Isha.DateTime));
    }

    [Theory]
    [InlineData(4, 25)]
    [InlineData(5, 0)]
    public void JumuahAdjustmentOverridesDhuhrOnlyOnFriday(int day, int expectedMinutes)
    {
        var date = new DateOnly(2026, 12, day);
        var baseline = PrayerCalculator.Calculate(date, Karachi, new CalculationOptions { DhuhrAdjustmentMinutes = 5 });
        var adjusted = PrayerCalculator.Calculate(date, Karachi,
            new CalculationOptions { DhuhrAdjustmentMinutes = 5, JumuahAdjustmentMinutes = 30 });

        Assert.Equal(baseline.Dhuhr.AddMinutes(expectedMinutes), adjusted.Dhuhr);
        Assert.Equal(baseline.Asr, adjusted.Asr);
    }

    [Theory]
    [InlineData(6, 1, 30)]
    [InlineData(12, 4, 45)]
    [InlineData(12, 5, 30)]
    public void FixedTimesOverrideMinuteAdjustmentsAndAllowAFridayOverride(int month, int day, int minute)
    {
        var date = new DateOnly(2026, month, day);
        var options = new CalculationOptions { DhuhrAdjustmentMinutes = 10 };
        var calculated = PrayerCalculator.Calculate(date, Karachi, options);
        var times = PrayerCalculator.Calculate(date, Karachi, options with
        {
            FixedTimes = new FixedPrayerTimes { Dhuhr = new TimeOnly(13, 30), Jumuah = new TimeOnly(13, 45),
                Maghrib = new TimeOnly(19, 30) }
        });

        Assert.Equal(new TimeOnly(13, minute), TimeOnly.FromDateTime(times.Dhuhr.DateTime));
        Assert.Equal(TimeSpan.FromHours(5), times.Dhuhr.Offset);
        Assert.Equal(new TimeOnly(19, 30), TimeOnly.FromDateTime(times.Maghrib.DateTime));
        Assert.Equal(calculated.Maghrib, times.FastingMaghrib);
        Assert.Equal(calculated.Asr, times.Asr);
    }

    [Fact]
    public void HanafiAsr_IsLaterThanShafiiAsr()
    {
        var shafii = PrayerCalculator.Calculate(
            new DateOnly(2026, 6, 21), Karachi,
            new CalculationOptions { MethodId = "KARACHI", Madhab = AsrMadhab.Shafii });
        var hanafi = PrayerCalculator.Calculate(
            new DateOnly(2026, 6, 21), Karachi,
            new CalculationOptions { MethodId = "KARACHI", Madhab = AsrMadhab.Hanafi });

        var difference = hanafi.Asr - shafii.Asr;
        Assert.True(difference > TimeSpan.FromMinutes(20),
            $"Hanafi Asr should be materially later, was {difference}.");
        Assert.Equal(shafii.Fajr, hanafi.Fajr);
        Assert.Equal(shafii.Maghrib, hanafi.Maghrib);
    }

    [Fact]
    public void CalculationMethodChangesFajrAndIshaAngles()
    {
        var isna = PrayerCalculator.Calculate(
            new DateOnly(2026, 6, 21), Karachi,
            new CalculationOptions { MethodId = "ISNA" });
        var karachi = PrayerCalculator.Calculate(
            new DateOnly(2026, 6, 21), Karachi,
            new CalculationOptions { MethodId = "KARACHI" });

        Assert.True(isna.Fajr > karachi.Fajr, "ISNA's 15° Fajr is later than Karachi's 18°.");
        Assert.True(isna.Isha < karachi.Isha, "ISNA's 15° Isha is earlier than Karachi's 18°.");
    }

    [Fact]
    public void UmmAlQura_UsesNinetyMinuteIshaInterval()
    {
        var times = PrayerCalculator.Calculate(
            new DateOnly(2026, 2, 1), Karachi,
            new CalculationOptions { MethodId = "UMM_AL_QURA" });

        Assert.Equal(TimeSpan.FromMinutes(90), (times.Isha - times.Maghrib));
    }

    [Fact]
    public void PrayerAdjustments_ShiftOnlyTheChosenPrayer()
    {
        var baseline = PrayerCalculator.Calculate(
            new DateOnly(2026, 4, 12), Karachi,
            new CalculationOptions { MethodId = "MWL" });

        var adjusted = PrayerCalculator.Calculate(
            new DateOnly(2026, 4, 12), Karachi,
            new CalculationOptions
            {
                MethodId = "MWL",
                FajrAdjustmentMinutes = 2,
                DhuhrAdjustmentMinutes = -3,
                AsrAdjustmentMinutes = 4,
                MaghribAdjustmentMinutes = -1,
                IshaAdjustmentMinutes = 5
            });

        Assert.Equal(baseline.Fajr.AddMinutes(2), adjusted.Fajr);
        Assert.Equal(baseline.Dhuhr.AddMinutes(-3), adjusted.Dhuhr);
        Assert.Equal(baseline.Asr.AddMinutes(4), adjusted.Asr);
        Assert.Equal(baseline.Maghrib.AddMinutes(-1), adjusted.Maghrib);
        Assert.Equal(baseline.Isha.AddMinutes(5), adjusted.Isha);
        Assert.Equal(baseline.Sunrise, adjusted.Sunrise);
    }

    [Fact]
    public void DaylightSaving_IsResolvedFromThePlatformTimeZone()
    {
        var before = PrayerCalculator.Calculate(new DateOnly(2026, 3, 7), NewYork);
        var after = PrayerCalculator.Calculate(new DateOnly(2026, 3, 9), NewYork);

        Assert.Equal(TimeSpan.FromHours(-5), before.Fajr.Offset);
        Assert.Equal(TimeSpan.FromHours(-4), after.Fajr.Offset);
        Assert.Equal(TimeSpan.FromHours(-5), PrayerCalculator
            .Calculate(new DateOnly(2026, 11, 2), NewYork).Fajr.Offset);
        Assert.Equal(TimeSpan.FromHours(-4), PrayerCalculator
            .Calculate(new DateOnly(2026, 10, 31), NewYork).Fajr.Offset);
    }

    [Fact]
    public void Times_StayInOrderAcrossDatesAndMethodChoices()
    {
        var locations = new[]
        {
            Karachi, NewYork,
            new GeoLocation { City = "Sydney", Latitude = -33.8688, Longitude = 151.2093, TimeZoneId = "Australia/Sydney" },
            new GeoLocation { City = "Auckland", Latitude = -36.8485, Longitude = 174.7633, TimeZoneId = "Pacific/Auckland" },
            new GeoLocation { City = "London", Latitude = 51.5074, Longitude = -0.1278, TimeZoneId = "Europe/London" },
            new GeoLocation { City = "Tromso", Latitude = 69.6492, Longitude = 18.9553, TimeZoneId = "Europe/Oslo" }
        };

        foreach (var location in locations)
        {
            if (Math.Abs(location.Latitude) > 66.5)
            {
                // In polar day/night some events do not physically occur; ordering is covered
                // separately by PolarLocations_ProduceUsableTimesInsteadOfFailing.
                continue;
            }

            for (var day = new DateOnly(2026, 1, 1); day <= new DateOnly(2026, 12, 31); day = day.AddDays(17))
            {
                foreach (var method in CalculationMethodCatalog.All)
                {
                    var times = PrayerCalculator.Calculate(day, location, new CalculationOptions { MethodId = method.Id });
                    var ordered = new[] { times.Fajr, times.Sunrise, times.Dhuhr, times.Asr, times.Maghrib, times.Isha };
                    Assert.All(ordered, value => Assert.False(double.IsNaN(value.UtcDateTime.Ticks)));
                    for (var i = 1; i < ordered.Length; i++)
                    {
                        Assert.True(ordered[i] >= ordered[i - 1],
                            $"{location.City} {day} {method.Id}: times out of order at index {i}");
                    }
                }
            }
        }
    }

    [Fact]
    public void PolarLocations_ProduceUsableTimesInsteadOfFailing()
    {
        var tromso = new GeoLocation
        {
            City = "Tromso",
            Latitude = 69.6492,
            Longitude = 18.9553,
            TimeZoneId = "Europe/Oslo"
        };

        foreach (var date in new[] { new DateOnly(2026, 6, 21), new DateOnly(2026, 12, 21) })
        {
            var times = PrayerCalculator.Calculate(date, tromso, new CalculationOptions { MethodId = "MWL" });
            Assert.True(times.Fajr < times.Dhuhr);
            Assert.True(times.Dhuhr < times.Isha);
            Assert.Equal(date, DateOnly.FromDateTime(times.Fajr.DateTime));
        }
    }

    [Fact]
    public void DifferentLocations_ProduceDifferentTimes()
    {
        var makkah = new GeoLocation { City = "Makkah", Latitude = 21.4225, Longitude = 39.8262, TimeZoneId = "Asia/Riyadh" };
        var times = PrayerCalculator.Calculate(new DateOnly(2026, 11, 10), makkah, new CalculationOptions { MethodId = "UMM_AL_QURA" });
        var karachi = PrayerCalculator.Calculate(new DateOnly(2026, 11, 10), Karachi, new CalculationOptions { MethodId = "UMM_AL_QURA" });

        Assert.NotEqual(karachi.Dhuhr.TimeOfDay, times.Dhuhr.TimeOfDay);
        Assert.Equal(TimeSpan.FromMinutes(90), (times.Isha - times.Maghrib));
    }
}
