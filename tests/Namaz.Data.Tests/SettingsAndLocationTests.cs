using Namaz.Core.Calculation;
using Namaz.Core.Domain;
using Namaz.Core.Settings;
using Namaz.Data;
using Xunit;

namespace Namaz.Data.Tests;

public sealed class SettingsAndLocationTests
{
    [Fact]
    public void Settings_RoundTripAllCategories()
    {
        using var fixture = new TestDatabase();
        var settings = AppSettings.CreateDefault();
        settings.Theme = ThemeMode.Dark;
        settings.ClockFormat = ClockFormat.TwentyFourHour;
        settings.CalculationMethodId = "ISNA";
        settings.AsrMadhab = AsrMadhab.Hanafi;
        settings.HighLatitudeRule = HighLatitudeRule.SeventhOfTheNight;
        settings.FajrAdjustmentMinutes = 2;
        settings.IshaAdjustmentMinutes = -1;
        settings.ReminderIntervalMinutes = 5;
        settings.PrayerRemindersEnabled = new[] { true, false, true, true, false };
        settings.CustomSoundPath = @"C:\sounds\adhan.wav";
        settings.ActiveLocationId = 42;

        fixture.Settings.Save(settings);
        var loaded = fixture.Settings.Load();

        Assert.Equal(ThemeMode.Dark, loaded.Theme);
        Assert.Equal(ClockFormat.TwentyFourHour, loaded.ClockFormat);
        Assert.Equal("ISNA", loaded.CalculationMethodId);
        Assert.Equal(AsrMadhab.Hanafi, loaded.AsrMadhab);
        Assert.Equal(HighLatitudeRule.SeventhOfTheNight, loaded.HighLatitudeRule);
        Assert.Equal(2, loaded.FajrAdjustmentMinutes);
        Assert.Equal(-1, loaded.IshaAdjustmentMinutes);
        Assert.Equal(5, loaded.ReminderIntervalMinutes);
        Assert.Equal(new[] { true, false, true, true, false }, loaded.PrayerRemindersEnabled);
        Assert.Equal(@"C:\sounds\adhan.wav", loaded.CustomSoundPath);
        Assert.Equal(42, loaded.ActiveLocationId);
    }

    [Fact]
    public void Settings_NormalizesOutOfRangeValuesOnSave()
    {
        using var fixture = new TestDatabase();
        var settings = AppSettings.CreateDefault();
        settings.ReminderIntervalMinutes = 0;
        settings.SnoozeMinutes = 5000;
        settings.SoundVolume = 250;
        settings.FajrAdjustmentMinutes = -900;
        settings.CalculationMethodId = "NOT_A_METHOD";

        fixture.Settings.Save(settings);
        var loaded = fixture.Settings.Load();

        Assert.Equal(1, loaded.ReminderIntervalMinutes);
        Assert.Equal(720, loaded.SnoozeMinutes);
        Assert.Equal(100, loaded.SoundVolume);
        Assert.Equal(-120, loaded.FajrAdjustmentMinutes);
        Assert.Equal(CalculationMethodCatalog.DefaultId, loaded.CalculationMethodId);
    }

    [Fact]
    public void Settings_ReturnDefaultsWhenNothingSaved()
    {
        using var fixture = new TestDatabase();
        var settings = fixture.Settings.Load();
        Assert.Equal(2, settings.ReminderIntervalMinutes);
        Assert.True(settings.PersistentPopup);
        Assert.True(settings.RemindersEnabled);
        Assert.False(settings.QuietHoursEnabled);
    }

    [Fact]
    public void AppState_RoundTripsTimestampsAndClears()
    {
        using var fixture = new TestDatabase();
        var now = new DateTimeOffset(2026, 6, 1, 8, 30, 0, TimeSpan.Zero);

        fixture.State.LastHeartbeat = now;
        fixture.State.LastBackup = now.AddHours(-1);
        fixture.State.InstalledVersion = "1.0.0";

        Assert.Equal(now, fixture.State.LastHeartbeat);
        Assert.Equal(now.AddHours(-1), fixture.State.LastBackup);
        Assert.Equal("1.0.0", fixture.State.InstalledVersion);

        fixture.State.ClearRuntimeMarkers();
        Assert.Null(fixture.State.LastHeartbeat);
        Assert.Null(fixture.State.LastBackup);
        Assert.Equal("1.0.0", fixture.State.InstalledVersion);
    }

    [Fact]
    public void Locations_SupportCrudAndSinglePrimary()
    {
        using var fixture = new TestDatabase();
        var karachi = new GeoLocation
        {
            City = "Karachi",
            Region = "Sindh",
            Country = "Pakistan",
            CountryCode = "PK",
            Latitude = 24.8607,
            Longitude = 67.0011,
            TimeZoneId = "Asia/Karachi"
        };

        var karachiId = fixture.Locations.Add(karachi, makePrimary: true);
        var istanbul = karachi with
        {
            City = "Istanbul",
            Region = "Istanbul",
            Country = "Türkiye",
            CountryCode = "TR",
            Latitude = 41.0082,
            Longitude = 28.9784,
            TimeZoneId = "Europe/Istanbul"
        };
        var istanbulId = fixture.Locations.Add(istanbul, "Home", makePrimary: false);

        var all = fixture.Locations.GetAll();
        Assert.Equal(2, all.Count);
        Assert.Equal(karachiId, fixture.Locations.GetPrimary()!.Id);
        Assert.Equal("Home", fixture.Locations.Get(istanbulId)!.Title);
        Assert.Equal("Karachi", fixture.Locations.Get(karachiId)!.Title);

        fixture.Locations.SetPrimary(istanbulId);
        Assert.Equal(istanbulId, fixture.Locations.GetPrimary()!.Id);
        Assert.Single(fixture.Locations.GetAll(), l => l.IsPrimary);

        fixture.Locations.Update(istanbulId, istanbul with { City = "Istanbul", Latitude = 41.01 }, "Work");
        var updated = fixture.Locations.Get(istanbulId)!;
        Assert.Equal("Work", updated.Label);
        Assert.Equal(41.01, updated.Location.Latitude);

        fixture.Locations.Delete(karachiId);
        Assert.Single(fixture.Locations.GetAll());
    }

    [Fact]
    public void Database_ReportsIntegrity()
    {
        using var fixture = new TestDatabase();
        Assert.True(fixture.Database.CheckIntegrity(out var message), message);
        Assert.Equal("ok", message);
    }
}
