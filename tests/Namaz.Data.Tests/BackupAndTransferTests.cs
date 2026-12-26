using Namaz.Core.Domain;
using Namaz.Data;
using Xunit;

namespace Namaz.Data.Tests;

public sealed class BackupAndTransferTests
{
    private static readonly DateOnly Day = new(2026, 6, 1);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QazaCompletionRoundTripsThroughExportAndImport(bool csv)
    {
        using var source = new TestDatabase();
        using var destination = new TestDatabase();
        var prayer = TestDatabase.Occurrence(Day, Prayer.Fajr,
            new DateTimeOffset(2026, 6, 1, 5, 26, 0, TimeSpan.FromHours(5)));
        source.Occurrences.InsertMissing(new[] { prayer });
        source.Occurrences.UpdateStatus(prayer.Id, PrayerStatus.Qaza, ConfirmationSource.Manual, null, true);
        var madeUp = prayer.Scheduled.AddDays(3);
        source.Occurrences.SetMadeUpAt(prayer.Id, madeUp);
        var exporter = new ExportService();
        var importer = new ImportService(destination.Occurrences);
        var path = Path.Combine(source.Directory, csv ? "records.csv" : "records.json");
        if (csv)
        {
            exporter.ExportCsv(source.Occurrences.GetAll(), path);
            importer.ImportCsv(path);
        }
        else
        {
            exporter.ExportJson(source.Occurrences.GetAll(), path);
            importer.ImportJson(path);
        }

        Assert.Equal(madeUp, Assert.Single(destination.Occurrences.GetQaza()).MadeUpAt);
    }

    [Fact]
    public void Backup_ProducesVerifiableCopyContainingData()
    {
        using var fixture = new TestDatabase();
        var backupDir = Path.Combine(fixture.Directory, "backups");
        var backups = new BackupService(fixture.Database, backupDir);

        fixture.Occurrences.InsertMissing(new[]
        {
            TestDatabase.Occurrence(Day, Prayer.Fajr, new DateTimeOffset(2026, 6, 1, 5, 26, 0, TimeSpan.FromHours(5)))
        });

        var result = backups.CreateBackup("manual");
        Assert.True(File.Exists(result.Path));
        Assert.True(result.SizeBytes > 0);
        Assert.True(backups.Verify(result.Path, out var message), message);
        Assert.Single(backups.ListBackups());
    }

    [Fact]
    public void Restore_BringsBackTheBackedUpState_AndKeepsASafetyCopy()
    {
        using var fixture = new TestDatabase();
        var backups = new BackupService(fixture.Database, Path.Combine(fixture.Directory, "backups"));

        fixture.Occurrences.InsertMissing(new[]
        {
            TestDatabase.Occurrence(Day, Prayer.Fajr, new DateTimeOffset(2026, 6, 1, 5, 26, 0, TimeSpan.FromHours(5)))
        });
        var snapshot = backups.CreateBackup("manual");

        fixture.Occurrences.InsertMissing(new[]
        {
            TestDatabase.Occurrence(Day, Prayer.Dhuhr, new DateTimeOffset(2026, 6, 1, 12, 17, 0, TimeSpan.FromHours(5)))
        });
        Assert.Equal(2, fixture.Occurrences.Count());

        backups.Restore(snapshot.Path);

        Assert.Equal(1, fixture.Occurrences.Count());
        Assert.NotNull(fixture.Occurrences.GetByPrayerDate(Day, Prayer.Fajr));
        Assert.Null(fixture.Occurrences.GetByPrayerDate(Day, Prayer.Dhuhr));
        Assert.Contains(backups.ListBackups(), b => b.FileName.Contains("pre-restore", StringComparison.Ordinal));
    }

    [Fact]
    public void Prune_KeepsNewestAutomaticBackups_AndLeavesSafetyCopies()
    {
        using var fixture = new TestDatabase();
        var backups = new BackupService(fixture.Database, Path.Combine(fixture.Directory, "backups"));

        for (var i = 0; i < 4; i++)
        {
            backups.CreateBackup();
        }

        var manualTarget = Path.Combine(backups.BackupDirectory, "namaz-manual-keep.db");
        File.Copy(backups.ListBackups()[0].Path, manualTarget);

        var removed = backups.Prune(2);

        Assert.Equal(2, removed);
        Assert.Equal(2, backups.ListBackups().Count(b => !b.FileName.Contains("manual", StringComparison.OrdinalIgnoreCase)));
        Assert.True(File.Exists(manualTarget));
    }

    [Fact]
    public void CsvExport_QuotesCommasAndRoundTripsThroughImport()
    {
        using var fixture = new TestDatabase();
        var occurrence = TestDatabase.Occurrence(Day, Prayer.Dhuhr,
            new DateTimeOffset(2026, 6, 1, 12, 17, 0, TimeSpan.FromHours(5)), city: "Karachi, Clifton");
        fixture.Occurrences.InsertMissing(new[] { occurrence });
        fixture.Occurrences.UpdateStatus(occurrence.Id, PrayerStatus.Prayed, ConfirmationSource.Manual,
            occurrence.Scheduled.AddMinutes(15), retroactive: false, "prayed, alhamdulillah", updateNotes: true);

        var exporter = new ExportService();
        var csvPath = Path.Combine(fixture.Directory, "history.csv");
        var exportResult = exporter.ExportCsv(fixture.Occurrences.GetAll(), csvPath);
        Assert.Equal(1, exportResult.RecordCount);

        var text = File.ReadAllText(csvPath);
        Assert.Contains("\"Karachi, Clifton\"", text);
        Assert.Contains("\"prayed, alhamdulillah\"", text);

        using var destination = new TestDatabase();
        var import = new ImportService(destination.Occurrences).ImportCsv(csvPath);

        Assert.Equal(1, import.Inserted);
        var imported = destination.Occurrences.GetByPrayerDate(Day, Prayer.Dhuhr)!;
        Assert.Equal(PrayerStatus.Prayed, imported.Status);
        Assert.Equal("Karachi, Clifton", imported.Location.City);
        Assert.Equal(occurrence.Scheduled, imported.Scheduled);
        Assert.Equal("prayed, alhamdulillah", imported.Notes);
        Assert.True(imported.IsRetroactive);
        Assert.Equal(ConfirmationSource.Import, imported.ConfirmationSource);
    }

    [Fact]
    public void CsvExport_RoundTripsTheOptionalTahajjudEntry()
    {
        using var fixture = new TestDatabase();
        var occurrence = TestDatabase.Occurrence(Day, Prayer.Tahajjud,
            new DateTimeOffset(2026, 6, 1, 1, 33, 0, TimeSpan.FromHours(5)));
        fixture.Occurrences.InsertMissing(new[] { occurrence });

        var csvPath = Path.Combine(fixture.Directory, "tahajjud.csv");
        new ExportService().ExportCsv(fixture.Occurrences.GetAll(), csvPath);
        Assert.Contains(",Tahajjud,", File.ReadAllText(csvPath));

        using var destination = new TestDatabase();
        var import = new ImportService(destination.Occurrences).ImportCsv(csvPath);

        Assert.Equal(1, import.Inserted);
        var imported = destination.Occurrences.GetByPrayerDate(Day, Prayer.Tahajjud)!;
        Assert.Equal(occurrence.Scheduled, imported.Scheduled);
    }

    [Fact]
    public void JsonExport_RoundTripsAndPreservesExistingScheduleOnMerge()
    {
        using var fixture = new TestDatabase();
        var occurrence = TestDatabase.Occurrence(Day, Prayer.Isha,
            new DateTimeOffset(2026, 6, 1, 20, 26, 0, TimeSpan.FromHours(5)));
        fixture.Occurrences.InsertMissing(new[] { occurrence });
        fixture.Occurrences.UpdateStatus(occurrence.Id, PrayerStatus.Qaza, ConfirmationSource.Manual,
            null, retroactive: true, "travelling", updateNotes: true);

        var jsonPath = Path.Combine(fixture.Directory, "history.json");
        new ExportService().ExportJson(fixture.Occurrences.GetAll(), jsonPath);

        var merge = new ImportService(fixture.Occurrences).ImportJson(jsonPath);
        Assert.Equal(0, merge.Inserted);
        Assert.Equal(1, merge.Updated);

        var stored = fixture.Occurrences.GetByPrayerDate(Day, Prayer.Isha)!;
        Assert.Equal(PrayerStatus.Qaza, stored.Status);
        Assert.Equal(occurrence.Scheduled, stored.Scheduled);
        Assert.Equal(ConfirmationSource.Import, stored.ConfirmationSource);
    }

    [Fact]
    public void Import_NeverDowngradesResolvedStatusWithAnUnknownRow()
    {
        using var fixture = new TestDatabase();
        var occurrence = TestDatabase.Occurrence(Day, Prayer.Maghrib,
            new DateTimeOffset(2026, 6, 1, 19, 6, 0, TimeSpan.FromHours(5)));
        fixture.Occurrences.InsertMissing(new[] { occurrence });
        fixture.Occurrences.UpdateStatus(occurrence.Id, PrayerStatus.Prayed, ConfirmationSource.Reminder,
            occurrence.Scheduled, retroactive: false);

        var csvPath = Path.Combine(fixture.Directory, "unknown.csv");
        File.WriteAllText(csvPath,
            "date,prayer,status,scheduled_local\r\n2026-06-01,Maghrib,Unknown,2026-06-01 19:06\r\n");

        var summary = new ImportService(fixture.Occurrences).ImportCsv(csvPath);
        Assert.Equal(1, summary.Skipped);

        var stored = fixture.Occurrences.GetByPrayerDate(Day, Prayer.Maghrib)!;
        Assert.Equal(PrayerStatus.Prayed, stored.Status);
    }

    [Fact]
    public void Import_TreatsRetiredExcusedStatusAsMissed()
    {
        using var fixture = new TestDatabase();
        var csvPath = Path.Combine(fixture.Directory, "excused.csv");
        File.WriteAllText(csvPath,
            "date,prayer,status,scheduled_local\r\n2026-06-01,Dhuhr,Excused,2026-06-01 12:17\r\n");

        var summary = new ImportService(fixture.Occurrences).ImportCsv(csvPath);
        Assert.Equal(1, summary.Inserted);

        var stored = fixture.Occurrences.GetByPrayerDate(Day, Prayer.Dhuhr)!;
        Assert.Equal(PrayerStatus.Missed, stored.Status);
    }

    [Fact]
    public void Import_RejectsFilesThatAreNotExports()
    {
        using var fixture = new TestDatabase();
        var path = Path.Combine(fixture.Directory, "random.csv");
        File.WriteAllText(path, "name,age\r\nAli,30\r\n");
        Assert.Throws<InvalidDataException>(() => new ImportService(fixture.Occurrences).ImportCsv(path));
    }
}
