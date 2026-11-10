using Microsoft.Data.Sqlite;
using Namaz.Core.Domain;
using Namaz.Data;

namespace Namaz.Data.Tests;

/// <summary>Creates an isolated database file per test and deletes it afterwards.</summary>
public sealed class TestDatabase : IDisposable
{
    public TestDatabase()
    {
        Directory = Path.Combine(Path.GetTempPath(), "namaz-tests", Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Directory);
        Database = new NamazDatabase(Path.Combine(Directory, "namaz.db"));
        Database.Initialize();
        Occurrences = new OccurrenceRepository(Database);
        Locations = new LocationRepository(Database);
        Settings = new SettingsRepository(Database);
        State = new AppStateRepository(Database);
    }

    public string Directory { get; }

    public NamazDatabase Database { get; }

    public OccurrenceRepository Occurrences { get; }

    public LocationRepository Locations { get; }

    public SettingsRepository Settings { get; }

    public AppStateRepository State { get; }

    public static PrayerOccurrence Occurrence(
        DateOnly date,
        Prayer prayer,
        DateTimeOffset scheduled,
        string city = "Karachi",
        string timeZone = "Asia/Karachi")
        => new()
        {
            LocalDate = date,
            Prayer = prayer,
            Scheduled = scheduled,
            ScheduledLocalText = scheduled.ToString("yyyy-MM-dd HH:mm"),
            Location = new GeoLocation
            {
                City = city,
                Region = "Sindh",
                Country = "Pakistan",
                CountryCode = "PK",
                Latitude = 24.8607,
                Longitude = 67.0011,
                TimeZoneId = timeZone,
                Source = LocationSource.Manual
            },
            CalculationMethodId = "KARACHI",
            Madhab = AsrMadhab.Hanafi,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort cleanup on Windows; a stray temp folder is harmless.
        }
    }
}
