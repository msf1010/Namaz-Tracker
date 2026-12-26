using Namaz.Core.Domain;
using Namaz.Core.Reminders;
using Namaz.Core.Settings;
using Namaz.Data;
using Xunit;

namespace Namaz.Data.Tests;

public sealed class OccurrenceRepositoryTests
{
    private static readonly DateOnly Day = new(2026, 6, 1);

    [Fact]
    public void QazaCompletionSurvivesMigrationAndPreservesOriginalRecord()
    {
        using var fixture = new TestDatabase();
        var prayer = TestDatabase.Occurrence(Day, Prayer.Dhuhr,
            new DateTimeOffset(2026, 6, 1, 13, 30, 0, TimeSpan.FromHours(5)));
        fixture.Occurrences.InsertMissing(new[] { prayer });
        fixture.Occurrences.UpdateStatus(prayer.Id, PrayerStatus.Qaza, ConfirmationSource.Manual,
            null, true, "Original note", updateNotes: true);
        using (var connection = fixture.Database.OpenConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "ALTER TABLE occurrences DROP COLUMN made_up_utc; PRAGMA user_version = 1;";
            command.ExecuteNonQuery();
        }

        fixture.Database.Initialize();
        Assert.Null(Assert.Single(fixture.Occurrences.GetQaza()).MadeUpAt);
        var madeUp = prayer.Scheduled.AddDays(2);
        Assert.True(fixture.Occurrences.SetMadeUpAt(prayer.Id, madeUp));
        var stored = Assert.Single(fixture.Occurrences.GetQaza());
        Assert.Equal(madeUp, stored.MadeUpAt);
        Assert.Equal(PrayerStatus.Qaza, stored.Status);
        Assert.Equal("Original note", stored.Notes);
        Assert.True(fixture.Occurrences.SetMadeUpAt(prayer.Id, null));
        Assert.Null(Assert.Single(fixture.Occurrences.GetQaza()).MadeUpAt);

        fixture.Occurrences.SetMadeUpAt(prayer.Id, madeUp);
        fixture.Occurrences.UpdateStatus(prayer.Id, PrayerStatus.Prayed, ConfirmationSource.Manual, madeUp, true);
        Assert.Null(fixture.Occurrences.GetByPrayerDate(Day, Prayer.Dhuhr)!.MadeUpAt);
        Assert.False(fixture.Occurrences.SetMadeUpAt(prayer.Id, madeUp));
    }

    [Fact]
    public void BulkStatusUpdatesOnlyDueUnresolvedRecordsAndPreservesNotes()
    {
        using var fixture = new TestDatabase();
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var pending = TestDatabase.Occurrence(Day, Prayer.Fajr, now.AddHours(-6));
        var resolved = TestDatabase.Occurrence(Day, Prayer.Dhuhr, now.AddHours(-1));
        var future = TestDatabase.Occurrence(Day, Prayer.Asr, now.AddHours(1));
        fixture.Occurrences.InsertMissing(new[] { pending, resolved, future });
        fixture.Occurrences.UpdateStatus(pending.Id, PrayerStatus.Pending, ConfirmationSource.None,
            null, false, "Keep this note", updateNotes: true);
        fixture.Occurrences.UpdateStatus(resolved.Id, PrayerStatus.Qaza, ConfirmationSource.Manual, null, false);

        var updated = fixture.Occurrences.UpdateUnresolvedStatuses(new[] { pending.Id, resolved.Id, future.Id, pending.Id },
            PrayerStatus.Prayed, ConfirmationSource.Recovery, now);

        Assert.Equal(new[] { pending.Id }, updated);
        var stored = fixture.Occurrences.GetByPrayerDate(Day, Prayer.Fajr)!;
        Assert.Equal(PrayerStatus.Prayed, stored.Status);
        Assert.Equal(now, stored.ConfirmedAt);
        Assert.Equal("Keep this note", stored.Notes);
        Assert.Equal(PrayerStatus.Qaza, fixture.Occurrences.GetByPrayerDate(Day, Prayer.Dhuhr)!.Status);
        Assert.Equal(PrayerStatus.Unknown, fixture.Occurrences.GetByPrayerDate(Day, Prayer.Asr)!.Status);
    }

    [Fact]
    public void InsertMissing_IsIdempotent_AndNeverRewritesTheSchedule()
    {
        using var fixture = new TestDatabase();
        var original = TestDatabase.Occurrence(Day, Prayer.Fajr,
            new DateTimeOffset(2026, 6, 1, 5, 26, 0, TimeSpan.FromHours(5)));

        Assert.Equal(1, fixture.Occurrences.InsertMissing(new[] { original }));
        Assert.Equal(0, fixture.Occurrences.InsertMissing(new[] { original }));

        var replacement = TestDatabase.Occurrence(Day, Prayer.Fajr,
            new DateTimeOffset(2026, 6, 1, 6, 10, 0, TimeSpan.FromHours(5)),
            city: "Lahore", timeZone: "Asia/Karachi");
        replacement.Location = replacement.Location with { Latitude = 31.5204, Longitude = 74.3587 };

        Assert.Equal(0, fixture.Occurrences.InsertMissing(new[] { replacement }));

        var stored = fixture.Occurrences.GetByPrayerDate(Day, Prayer.Fajr);
        Assert.NotNull(stored);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 5, 26, 0, TimeSpan.FromHours(5)), stored!.Scheduled);
        Assert.Equal("Karachi", stored.Location.City);
        Assert.Equal(24.8607, stored.Location.Latitude);
        Assert.Equal("Asia/Karachi", stored.Location.TimeZoneId);
    }

    [Fact]
    public void InsertMissing_PersistsLocalTextAndOffset_SoWallClockSurvivesRoundTrip()
    {
        using var fixture = new TestDatabase();
        var occurrence = TestDatabase.Occurrence(Day, Prayer.Maghrib,
            new DateTimeOffset(2026, 6, 1, 19, 6, 0, TimeSpan.FromHours(5)));

        fixture.Occurrences.InsertMissing(new[] { occurrence });
        var stored = fixture.Occurrences.GetByPrayerDate(Day, Prayer.Maghrib)!;

        Assert.Equal("2026-06-01 19:06", stored.ScheduledLocalText);
        Assert.Equal(TimeSpan.FromHours(5), stored.Scheduled.Offset);
        Assert.Equal(occurrence.Scheduled, stored.Scheduled);
    }

    [Fact]
    public void RetiredExcusedStatus_IsReadBackAsMissed()
    {
        using var fixture = new TestDatabase();
        var occurrence = TestDatabase.Occurrence(Day, Prayer.Asr,
            new DateTimeOffset(2026, 6, 1, 16, 20, 0, TimeSpan.FromHours(5)));
        fixture.Occurrences.InsertMissing(new[] { occurrence });

        fixture.Occurrences.UpdateStatus(occurrence.Id, (PrayerStatus)4, ConfirmationSource.Manual,
            null, retroactive: false);

        var stored = fixture.Occurrences.GetByPrayerDate(Day, Prayer.Asr)!;
        Assert.Equal(PrayerStatus.Missed, stored.Status);
    }

    [Fact]
    public void UpdateStatus_ChangesOnlyUserState()
    {
        using var fixture = new TestDatabase();
        var occurrence = TestDatabase.Occurrence(Day, Prayer.Dhuhr,
            new DateTimeOffset(2026, 6, 1, 12, 17, 0, TimeSpan.FromHours(5)));
        fixture.Occurrences.InsertMissing(new[] { occurrence });

        var confirmed = new DateTimeOffset(2026, 6, 1, 12, 40, 0, TimeSpan.FromHours(5));
        fixture.Occurrences.UpdateStatus(occurrence.Id, PrayerStatus.Prayed, ConfirmationSource.Manual,
            confirmed, retroactive: false, "prayed at work", updateNotes: true);

        var stored = fixture.Occurrences.GetByPrayerDate(Day, Prayer.Dhuhr)!;
        Assert.Equal(PrayerStatus.Prayed, stored.Status);
        Assert.Equal(confirmed, stored.ConfirmedAt);
        Assert.Equal(ConfirmationSource.Manual, stored.ConfirmationSource);
        Assert.Equal("prayed at work", stored.Notes);
        Assert.Equal(occurrence.Scheduled, stored.Scheduled);
        Assert.Equal(occurrence.Location, stored.Location);
    }

    [Fact]
    public void PreviewRowCanBeMaterialisedAndEdited_WithoutTouchingOtherPrayers()
    {
        using var fixture = new TestDatabase();
        var preview = TestDatabase.Occurrence(Day, Prayer.Maghrib,
            new DateTimeOffset(2026, 6, 1, 19, 6, 0, TimeSpan.FromHours(5)));
        Assert.Equal(0, preview.Id);

        fixture.Occurrences.InsertMissing(new[] { preview });
        Assert.True(preview.Id > 0);

        var confirmed = new DateTimeOffset(2026, 6, 1, 19, 20, 0, TimeSpan.FromHours(5));
        fixture.Occurrences.UpdateStatus(preview.Id, PrayerStatus.Prayed, ConfirmationSource.Manual,
            confirmed, retroactive: true, "edited from history", updateNotes: true);

        var stored = fixture.Occurrences.GetByPrayerDate(Day, Prayer.Maghrib)!;
        Assert.Equal(PrayerStatus.Prayed, stored.Status);
        Assert.True(stored.IsRetroactive);
        Assert.Equal("edited from history", stored.Notes);
        Assert.Single(fixture.Occurrences.GetByDate(Day));
    }

    [Fact]
    public void UpdateStatus_CanCorrectHistoryRetroactively()    {
        using var fixture = new TestDatabase();
        var occurrence = TestDatabase.Occurrence(Day, Prayer.Isha,
            new DateTimeOffset(2026, 6, 1, 20, 26, 0, TimeSpan.FromHours(5)));
        fixture.Occurrences.InsertMissing(new[] { occurrence });

        fixture.Occurrences.UpdateStatus(occurrence.Id, PrayerStatus.Missed, ConfirmationSource.Manual,
            confirmedAt: null, retroactive: true, notes: null, updateNotes: false);

        var stored = fixture.Occurrences.GetByPrayerDate(Day, Prayer.Isha)!;
        Assert.Equal(PrayerStatus.Missed, stored.Status);
        Assert.True(stored.IsRetroactive);
        Assert.Null(stored.ConfirmedAt);
    }

    [Fact]
    public void QazaStatus_RoundTrips_AndIsNoLongerUnresolved()
    {
        using var fixture = new TestDatabase();
        var occurrence = TestDatabase.Occurrence(Day, Prayer.Maghrib,
            new DateTimeOffset(2026, 6, 1, 19, 6, 0, TimeSpan.FromHours(5)));
        fixture.Occurrences.InsertMissing(new[] { occurrence });

        fixture.Occurrences.UpdateStatus(occurrence.Id, PrayerStatus.Qaza, ConfirmationSource.Manual,
            confirmedAt: null, retroactive: true);

        var stored = fixture.Occurrences.GetByPrayerDate(Day, Prayer.Maghrib)!;
        Assert.Equal(PrayerStatus.Qaza, stored.Status);
        Assert.True(stored.Status.IsResolved());
        Assert.Null(stored.ConfirmedAt);
        Assert.Empty(fixture.Occurrences.GetUnresolved(Day, Day));
    }

    [Fact]
    public void UpdateFutureSchedule_ReschedulesUnresolvedFutureOnly()
    {
        using var fixture = new TestDatabase();
        var now = new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);
        var future = TestDatabase.Occurrence(Day, Prayer.Dhuhr,
            now.AddHours(4));
        var past = TestDatabase.Occurrence(Day, Prayer.Fajr,
            now.AddHours(-3));
        fixture.Occurrences.InsertMissing(new[] { future, past });

        var newTime = now.AddHours(5);
        var replacement = TestDatabase.Occurrence(Day, Prayer.Dhuhr, newTime,
            city: "Istanbul", timeZone: "Europe/Istanbul");
        replacement.Id = future.Id;

        Assert.True(fixture.Occurrences.UpdateFutureSchedule(replacement, now));

        var stored = fixture.Occurrences.GetByPrayerDate(Day, Prayer.Dhuhr)!;
        Assert.Equal(newTime, stored.Scheduled);
        Assert.Equal("Istanbul", stored.Location.City);
        Assert.Equal("Europe/Istanbul", stored.Location.TimeZoneId);

        var pastReplacement = TestDatabase.Occurrence(Day, Prayer.Fajr, now.AddHours(-1));
        pastReplacement.Id = past.Id;
        Assert.False(fixture.Occurrences.UpdateFutureSchedule(pastReplacement, now));

        var storedPast = fixture.Occurrences.GetByPrayerDate(Day, Prayer.Fajr)!;
        Assert.Equal(past.Scheduled, storedPast.Scheduled);

        var postponed = TestDatabase.Occurrence(Day, Prayer.Fajr, now.AddHours(1));
        postponed.Id = past.Id;
        Assert.True(fixture.Occurrences.UpdateFutureSchedule(postponed, now, moveUnresolvedToFuture: true));
        Assert.Equal(postponed.Scheduled, fixture.Occurrences.GetByPrayerDate(Day, Prayer.Fajr)!.Scheduled);
    }

    [Fact]
    public async Task UpdateFutureSchedule_RefusesResolvedPrayers_AndClearsReminderState()
    {
        using var fixture = new TestDatabase();
        var now = new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);
        var occurrence = TestDatabase.Occurrence(Day, Prayer.Asr, now.AddHours(5));
        fixture.Occurrences.InsertMissing(new[] { occurrence });

        var state = new ReminderState
        {
            OccurrenceId = occurrence.Id,
            NextDueAt = now.AddHours(1),
            ReminderCount = 2,
            UpdatedAt = now
        };
        await fixture.Occurrences.SaveReminderStateAsync(state);

        fixture.Occurrences.UpdateStatus(occurrence.Id, PrayerStatus.Prayed, ConfirmationSource.Reminder,
            now, retroactive: false);

        var replacement = TestDatabase.Occurrence(Day, Prayer.Asr, now.AddHours(6));
        replacement.Id = occurrence.Id;
        Assert.False(fixture.Occurrences.UpdateFutureSchedule(replacement, now));
    }

    [Fact]
    public async Task UpdateFutureSchedule_RemovesPendingReminderState()
    {
        using var fixture = new TestDatabase();
        var now = new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);
        var occurrence = TestDatabase.Occurrence(Day, Prayer.Asr, now.AddHours(5));
        fixture.Occurrences.InsertMissing(new[] { occurrence });
        await fixture.Occurrences.SaveReminderStateAsync(new ReminderState
        {
            OccurrenceId = occurrence.Id,
            NextDueAt = now.AddHours(5),
            UpdatedAt = now
        });

        var replacement = TestDatabase.Occurrence(Day, Prayer.Asr, now.AddHours(6));
        replacement.Id = occurrence.Id;
        Assert.True(fixture.Occurrences.UpdateFutureSchedule(replacement, now));
        Assert.Null(await fixture.Occurrences.GetReminderStateAsync(occurrence.Id));
    }

    [Fact]
    public async Task ReminderState_RoundTripsThroughTheDatabase()
    {
        using var fixture = new TestDatabase();
        var occurrence = TestDatabase.Occurrence(Day, Prayer.Fajr,
            new DateTimeOffset(2026, 6, 1, 5, 26, 0, TimeSpan.FromHours(5)));
        fixture.Occurrences.InsertMissing(new[] { occurrence });

        var due = DateTimeOffset.UtcNow.AddMinutes(2);
        await fixture.Occurrences.SaveReminderStateAsync(new ReminderState
        {
            OccurrenceId = occurrence.Id,
            NextDueAt = due,
            SnoozeUntil = due.AddMinutes(10),
            LastShownAt = DateTimeOffset.UtcNow,
            ReminderCount = 3,
            Stopped = true,
            StopReason = "confirmed",
            UpdatedAt = DateTimeOffset.UtcNow
        });

        var stored = await fixture.Occurrences.GetReminderStateAsync(occurrence.Id);
        Assert.NotNull(stored);
        Assert.Equal(due, stored!.NextDueAt);
        Assert.Equal(3, stored.ReminderCount);
        Assert.True(stored.Stopped);
        Assert.Equal("confirmed", stored.StopReason);
    }

    [Fact]
    public void Queries_ReturnUnresolvedSeparatelyFromMissed()
    {
        using var fixture = new TestDatabase();
        var start = new DateTimeOffset(2026, 6, 1, 5, 0, 0, TimeSpan.FromHours(5));
        var items = PrayerExtensions.Obligatory
            .Select((prayer, index) => TestDatabase.Occurrence(Day, prayer, start.AddHours(index * 3)))
            .ToList();
        fixture.Occurrences.InsertMissing(items);

        fixture.Occurrences.UpdateStatus(items[0].Id, PrayerStatus.Missed, ConfirmationSource.Manual,
            null, retroactive: true);
        fixture.Occurrences.UpdateStatus(items[1].Id, PrayerStatus.Prayed, ConfirmationSource.Manual,
            start.AddHours(3), retroactive: false);

        var unresolved = fixture.Occurrences.GetUnresolved(Day, Day);
        Assert.Equal(3, unresolved.Count);
        Assert.DoesNotContain(unresolved, o => o.Prayer is Prayer.Fajr or Prayer.Dhuhr);
    }

    [Fact]
    public void GetExistingDates_ReportsMaterializedDaysOnly()
    {
        using var fixture = new TestDatabase();
        fixture.Occurrences.InsertMissing(new[]
        {
            TestDatabase.Occurrence(Day, Prayer.Fajr, new DateTimeOffset(2026, 6, 1, 5, 26, 0, TimeSpan.FromHours(5))),
            TestDatabase.Occurrence(Day.AddDays(2), Prayer.Fajr,
                new DateTimeOffset(2026, 6, 3, 5, 25, 0, TimeSpan.FromHours(5)))
        });

        var dates = fixture.Occurrences.GetExistingDates(Day.AddDays(-1), Day.AddDays(3));
        Assert.Equal(new[] { Day, Day.AddDays(2) }, dates);
    }
}
