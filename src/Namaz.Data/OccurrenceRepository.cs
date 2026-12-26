using Microsoft.Data.Sqlite;
using Namaz.Core.Domain;
using Namaz.Core.Reminders;

namespace Namaz.Data;

public sealed class OccurrenceRepository : IReminderStore
{
    private readonly NamazDatabase _database;

    public OccurrenceRepository(NamazDatabase database) => _database = database;

    private const string SelectColumns = """
        id, local_date, prayer, scheduled_utc, scheduled_local_text, scheduled_offset_minutes,
        timezone_id, city, region, country, country_code, latitude, longitude, location_source,
        accuracy_meters, calc_method, asr_madhab, status, confirmed_utc, confirmation_source,
        is_retroactive, is_recovered, notes, created_utc, updated_utc, made_up_utc
        """;

    /// <summary>Inserts only missing (date, prayer) rows. Existing schedule snapshots are never
    /// overwritten, which is what keeps historical prayer times immutable.</summary>
    public int InsertMissing(IEnumerable<PrayerOccurrence> occurrences)
    {
        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        var inserted = 0;

        foreach (var occurrence in occurrences)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR IGNORE INTO occurrences (
                    local_date, prayer, scheduled_utc, scheduled_local_text, scheduled_offset_minutes,
                    timezone_id, city, region, country, country_code, latitude, longitude,
                    location_source, accuracy_meters, calc_method, asr_madhab, status, confirmed_utc,
                    confirmation_source, is_retroactive, is_recovered, notes, created_utc, updated_utc, made_up_utc)
                VALUES (
                    $date, $prayer, $scheduledUtc, $scheduledLocal, $offset,
                    $tz, $city, $region, $country, $countryCode, $lat, $lon,
                    $locSource, $accuracy, $method, $madhab, $status, $confirmed,
                    $confirmationSource, $retroactive, $recovered, $notes, $created, $updated, $madeUp);
                """;
            AddOccurrenceParameters(command, occurrence);
            var rows = command.ExecuteNonQuery();
            if (rows > 0)
            {
                inserted++;
                using var idCommand = connection.CreateCommand();
                idCommand.Transaction = transaction;
                idCommand.CommandText = "SELECT last_insert_rowid();";
                occurrence.Id = Convert.ToInt64(idCommand.ExecuteScalar());
            }
        }

        transaction.Commit();
        return inserted;
    }

    public PrayerOccurrence? GetByPrayerDate(DateOnly date, Prayer prayer)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM occurrences WHERE local_date = $date AND prayer = $prayer;";
        command.Parameters.AddWithValue("$date", DbConvert.Date(date));
        command.Parameters.AddWithValue("$prayer", (int)prayer);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    public IReadOnlyList<PrayerOccurrence> GetByDate(DateOnly date)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM occurrences WHERE local_date = $date ORDER BY prayer;";
        command.Parameters.AddWithValue("$date", DbConvert.Date(date));
        return ReadAll(command);
    }

    public IReadOnlyList<PrayerOccurrence> GetRange(DateOnly from, DateOnly to)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns} FROM occurrences
            WHERE local_date >= $from AND local_date <= $to
            ORDER BY local_date, prayer;
            """;
        command.Parameters.AddWithValue("$from", DbConvert.Date(from));
        command.Parameters.AddWithValue("$to", DbConvert.Date(to));
        return ReadAll(command);
    }

    public IReadOnlyList<PrayerOccurrence> GetAll()
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM occurrences ORDER BY local_date, prayer;";
        return ReadAll(command);
    }

    public IReadOnlyList<PrayerOccurrence> GetQaza()
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns} FROM occurrences
            WHERE status = $qaza ORDER BY local_date, prayer;
            """;
        command.Parameters.AddWithValue("$qaza", (int)PrayerStatus.Qaza);
        return ReadAll(command);
    }

    public bool SetMadeUpAt(long occurrenceId, DateTimeOffset? madeUpAt)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE occurrences SET made_up_utc = $madeUp, updated_utc = $updated
            WHERE id = $id AND status = $qaza AND made_up_utc IS NOT $madeUp;
            """;
        command.Parameters.AddWithValue("$id", occurrenceId);
        command.Parameters.AddWithValue("$qaza", (int)PrayerStatus.Qaza);
        command.Parameters.AddWithValue("$madeUp", (object?)DbConvert.Iso(madeUpAt) ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", DbConvert.Iso(DateTimeOffset.UtcNow));
        return command.ExecuteNonQuery() > 0;
    }

    public IReadOnlyList<PrayerOccurrence> GetUnresolved(DateOnly from, DateOnly to)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns} FROM occurrences
            WHERE local_date >= $from AND local_date <= $to
              AND status IN ({(int)PrayerStatus.Unknown}, {(int)PrayerStatus.Pending})
            ORDER BY local_date, prayer;
            """;
        command.Parameters.AddWithValue("$from", DbConvert.Date(from));
        command.Parameters.AddWithValue("$to", DbConvert.Date(to));
        return ReadAll(command);
    }

    public IReadOnlyList<DateOnly> GetExistingDates(DateOnly from, DateOnly to)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DISTINCT local_date FROM occurrences
            WHERE local_date >= $from AND local_date <= $to
            ORDER BY local_date;
            """;
        command.Parameters.AddWithValue("$from", DbConvert.Date(from));
        command.Parameters.AddWithValue("$to", DbConvert.Date(to));
        using var reader = command.ExecuteReader();
        var result = new List<DateOnly>();
        while (reader.Read())
        {
            result.Add(DbConvert.ParseDate(reader.GetString(0)));
        }

        return result;
    }

    /// <summary>Updates only the mutable status fields. Scheduled times and location snapshot
    /// are intentionally absent from this statement.</summary>
    public void UpdateStatus(
        long occurrenceId,
        PrayerStatus status,
        ConfirmationSource source,
        DateTimeOffset? confirmedAt,
        bool retroactive,
        string? notes = null,
        bool updateNotes = false,
        DateTimeOffset? madeUpAt = null)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE occurrences SET
                status = $status,
                made_up_utc = CASE WHEN $status = $qaza THEN COALESCE($madeUp, made_up_utc) ELSE NULL END,
                confirmed_utc = $confirmed,
                confirmation_source = $source,
                is_retroactive = $retroactive,
                notes = CASE WHEN $updateNotes = 1 THEN $notes ELSE notes END,
                updated_utc = $updated
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$status", (int)status);
        command.Parameters.AddWithValue("$qaza", (int)PrayerStatus.Qaza);
        command.Parameters.AddWithValue("$madeUp", (object?)DbConvert.Iso(madeUpAt) ?? DBNull.Value);
        command.Parameters.AddWithValue("$confirmed", (object?)DbConvert.Iso(confirmedAt) ?? DBNull.Value);
        command.Parameters.AddWithValue("$source", (int)source);
        command.Parameters.AddWithValue("$retroactive", retroactive ? 1 : 0);
        command.Parameters.AddWithValue("$notes", (object?)notes ?? DBNull.Value);
        command.Parameters.AddWithValue("$updateNotes", updateNotes ? 1 : 0);
        command.Parameters.AddWithValue("$updated", DbConvert.Iso(DateTimeOffset.UtcNow));
        command.Parameters.AddWithValue("$id", occurrenceId);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<long> UpdateUnresolvedStatuses(IEnumerable<long> ids, PrayerStatus status,
        ConfirmationSource source, DateTimeOffset now)
    {
        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            UPDATE occurrences SET status = $status, confirmation_source = $source,
                confirmed_utc = $confirmed, is_retroactive = $retroactive, updated_utc = $now
            WHERE id = $id AND scheduled_utc <= $now
              AND status IN ({(int)PrayerStatus.Unknown}, {(int)PrayerStatus.Pending});
            """;
        command.Parameters.AddWithValue("$status", (int)status);
        command.Parameters.AddWithValue("$source", (int)(status == PrayerStatus.Unknown ? ConfirmationSource.None : source));
        command.Parameters.AddWithValue("$confirmed", status == PrayerStatus.Prayed ? (object)DbConvert.Iso(now) : DBNull.Value);
        command.Parameters.AddWithValue("$retroactive", status.IsResolved() ? 1 : 0);
        command.Parameters.AddWithValue("$now", DbConvert.Iso(now));
        var idParameter = command.Parameters.AddWithValue("$id", 0L);
        var updated = new List<long>();
        foreach (var id in ids.Distinct())
        {
            idParameter.Value = id;
            if (command.ExecuteNonQuery() > 0) updated.Add(id);
        }

        transaction.Commit();
        return updated;
    }

    public bool UpdateFutureSchedule(PrayerOccurrence replacement, DateTimeOffset now, bool moveUnresolvedToFuture = false)
    {
        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE occurrences SET
                scheduled_utc = $scheduledUtc,
                scheduled_local_text = $scheduledLocal,
                scheduled_offset_minutes = $offset,
                timezone_id = $tz,
                city = $city,
                region = $region,
                country = $country,
                country_code = $countryCode,
                latitude = $lat,
                longitude = $lon,
                location_source = $locSource,
                accuracy_meters = $accuracy,
                calc_method = $method,
                asr_madhab = $madhab,
                updated_utc = $updated
            WHERE id = $id
              AND status IN (0, 1)
              AND confirmed_utc IS NULL
              AND (scheduled_utc > $now OR ($moveUnresolved = 1 AND $scheduledUtc > $now));
            """;
        command.Parameters.AddWithValue("$scheduledUtc", DbConvert.Iso(replacement.Scheduled));
        command.Parameters.AddWithValue("$moveUnresolved", moveUnresolvedToFuture ? 1 : 0);
        command.Parameters.AddWithValue("$scheduledLocal", replacement.ScheduledLocalText);
        command.Parameters.AddWithValue("$offset", (int)replacement.Scheduled.Offset.TotalMinutes);
        command.Parameters.AddWithValue("$tz", replacement.Location.TimeZoneId);
        command.Parameters.AddWithValue("$city", replacement.Location.City);
        command.Parameters.AddWithValue("$region", replacement.Location.Region);
        command.Parameters.AddWithValue("$country", replacement.Location.Country);
        command.Parameters.AddWithValue("$countryCode", replacement.Location.CountryCode);
        command.Parameters.AddWithValue("$lat", replacement.Location.Latitude);
        command.Parameters.AddWithValue("$lon", replacement.Location.Longitude);
        command.Parameters.AddWithValue("$locSource", (int)replacement.Location.Source);
        command.Parameters.AddWithValue("$accuracy", (object?)replacement.Location.AccuracyMeters ?? DBNull.Value);
        command.Parameters.AddWithValue("$method", replacement.CalculationMethodId);
        command.Parameters.AddWithValue("$madhab", (int)replacement.Madhab);
        command.Parameters.AddWithValue("$updated", DbConvert.Iso(now));
        command.Parameters.AddWithValue("$id", replacement.Id);
        command.Parameters.AddWithValue("$now", DbConvert.Iso(now));
        var updated = command.ExecuteNonQuery() > 0;

        if (updated)
        {
            using var clear = connection.CreateCommand();
            clear.Transaction = transaction;
            clear.CommandText = "DELETE FROM reminder_state WHERE occurrence_id = $id;";
            clear.Parameters.AddWithValue("$id", replacement.Id);
            clear.ExecuteNonQuery();
        }

        transaction.Commit();
        return updated;
    }

    public void DeleteAll()
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM reminder_state; DELETE FROM occurrences;";
        command.ExecuteNonQuery();
    }

    public int Count()
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM occurrences;";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public Task<IReadOnlyList<PrayerOccurrence>> GetUnresolvedOccurrencesAsync(
        DateTimeOffset sinceUtc,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns} FROM occurrences
            WHERE status IN ({(int)PrayerStatus.Unknown}, {(int)PrayerStatus.Pending})
              AND scheduled_utc >= $since
              AND scheduled_utc <= $now
            ORDER BY scheduled_utc;
            """;
        command.Parameters.AddWithValue("$since", DbConvert.Iso(sinceUtc));
        command.Parameters.AddWithValue("$now", DbConvert.Iso(nowUtc));
        return Task.FromResult(ReadAll(command));
    }

    public Task<PrayerOccurrence?> GetOccurrenceAsync(long occurrenceId, CancellationToken cancellationToken = default)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM occurrences WHERE id = $id;";
        command.Parameters.AddWithValue("$id", occurrenceId);
        using var reader = command.ExecuteReader();
        return Task.FromResult(reader.Read() ? Read(reader) : null);
    }

    public Task<ReminderState?> GetReminderStateAsync(long occurrenceId, CancellationToken cancellationToken = default)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT occurrence_id, next_due_utc, snooze_until_utc, last_shown_utc,
                   reminder_count, stopped, stop_reason, updated_utc
            FROM reminder_state WHERE occurrence_id = $id;
            """;
        command.Parameters.AddWithValue("$id", occurrenceId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return Task.FromResult<ReminderState?>(null);
        }

        return Task.FromResult<ReminderState?>(new ReminderState
        {
            OccurrenceId = reader.GetInt64(0),
            NextDueAt = DbConvert.ParseNullableInstant(reader.IsDBNull(1) ? null : reader.GetString(1)),
            SnoozeUntil = DbConvert.ParseNullableInstant(reader.IsDBNull(2) ? null : reader.GetString(2)),
            LastShownAt = DbConvert.ParseNullableInstant(reader.IsDBNull(3) ? null : reader.GetString(3)),
            ReminderCount = reader.GetInt32(4),
            Stopped = reader.GetInt32(5) != 0,
            StopReason = reader.IsDBNull(6) ? null : reader.GetString(6),
            UpdatedAt = DbConvert.ParseInstant(reader.GetString(7))
        });
    }

    public Task SaveReminderStateAsync(ReminderState state, CancellationToken cancellationToken = default)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO reminder_state (
                occurrence_id, next_due_utc, snooze_until_utc, last_shown_utc,
                reminder_count, stopped, stop_reason, updated_utc)
            VALUES ($id, $next, $snooze, $shown, $count, $stopped, $reason, $updated)
            ON CONFLICT(occurrence_id) DO UPDATE SET
                next_due_utc = excluded.next_due_utc,
                snooze_until_utc = excluded.snooze_until_utc,
                last_shown_utc = excluded.last_shown_utc,
                reminder_count = excluded.reminder_count,
                stopped = excluded.stopped,
                stop_reason = excluded.stop_reason,
                updated_utc = excluded.updated_utc;
            """;
        command.Parameters.AddWithValue("$id", state.OccurrenceId);
        command.Parameters.AddWithValue("$next", (object?)DbConvert.Iso(state.NextDueAt) ?? DBNull.Value);
        command.Parameters.AddWithValue("$snooze", (object?)DbConvert.Iso(state.SnoozeUntil) ?? DBNull.Value);
        command.Parameters.AddWithValue("$shown", (object?)DbConvert.Iso(state.LastShownAt) ?? DBNull.Value);
        command.Parameters.AddWithValue("$count", state.ReminderCount);
        command.Parameters.AddWithValue("$stopped", state.Stopped ? 1 : 0);
        command.Parameters.AddWithValue("$reason", (object?)state.StopReason ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", DbConvert.Iso(state.UpdatedAt));
        command.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    public Task MarkPrayedAsync(
        long occurrenceId,
        DateTimeOffset confirmedAtUtc,
        ConfirmationSource source,
        CancellationToken cancellationToken = default)
    {
        UpdateStatus(occurrenceId, PrayerStatus.Prayed, source, confirmedAtUtc, retroactive: false);
        return Task.CompletedTask;
    }

    public Task MarkPendingAsync(long occurrenceId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE occurrences SET status = $pending, updated_utc = $updated
            WHERE id = $id AND status IN (0, 1);
            """;
        command.Parameters.AddWithValue("$pending", (int)PrayerStatus.Pending);
        command.Parameters.AddWithValue("$updated", DbConvert.Iso(nowUtc));
        command.Parameters.AddWithValue("$id", occurrenceId);
        command.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    private static void AddOccurrenceParameters(SqliteCommand command, PrayerOccurrence occurrence)
    {
        command.Parameters.AddWithValue("$date", DbConvert.Date(occurrence.LocalDate));
        command.Parameters.AddWithValue("$prayer", (int)occurrence.Prayer);
        command.Parameters.AddWithValue("$scheduledUtc", DbConvert.Iso(occurrence.Scheduled));
        command.Parameters.AddWithValue("$scheduledLocal", occurrence.ScheduledLocalText);
        command.Parameters.AddWithValue("$offset", (int)occurrence.Scheduled.Offset.TotalMinutes);
        command.Parameters.AddWithValue("$tz", occurrence.Location.TimeZoneId);
        command.Parameters.AddWithValue("$city", occurrence.Location.City);
        command.Parameters.AddWithValue("$region", occurrence.Location.Region);
        command.Parameters.AddWithValue("$country", occurrence.Location.Country);
        command.Parameters.AddWithValue("$countryCode", occurrence.Location.CountryCode);
        command.Parameters.AddWithValue("$lat", occurrence.Location.Latitude);
        command.Parameters.AddWithValue("$lon", occurrence.Location.Longitude);
        command.Parameters.AddWithValue("$locSource", (int)occurrence.Location.Source);
        command.Parameters.AddWithValue("$accuracy", (object?)occurrence.Location.AccuracyMeters ?? DBNull.Value);
        command.Parameters.AddWithValue("$method", occurrence.CalculationMethodId);
        command.Parameters.AddWithValue("$madhab", (int)occurrence.Madhab);
        command.Parameters.AddWithValue("$status", (int)occurrence.Status);
        command.Parameters.AddWithValue("$confirmed", (object?)DbConvert.Iso(occurrence.ConfirmedAt) ?? DBNull.Value);
        command.Parameters.AddWithValue("$confirmationSource", (int)occurrence.ConfirmationSource);
        command.Parameters.AddWithValue("$retroactive", occurrence.IsRetroactive ? 1 : 0);
        command.Parameters.AddWithValue("$recovered", occurrence.IsRecovered ? 1 : 0);
        command.Parameters.AddWithValue("$notes", (object?)occurrence.Notes ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", DbConvert.Iso(occurrence.CreatedAt));
        command.Parameters.AddWithValue("$updated", DbConvert.Iso(occurrence.UpdatedAt));
        command.Parameters.AddWithValue("$madeUp", occurrence.Status == PrayerStatus.Qaza
            ? (object?)DbConvert.Iso(occurrence.MadeUpAt) ?? DBNull.Value : DBNull.Value);
    }

    private static IReadOnlyList<PrayerOccurrence> ReadAll(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var result = new List<PrayerOccurrence>();
        while (reader.Read())
        {
            result.Add(Read(reader));
        }

        return result;
    }

    public Task MarkNotRecordedAsync(long occurrenceId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE occurrences SET
                status = $unknown,
                confirmed_utc = NULL,
                confirmation_source = 0,
                updated_utc = $updated
            WHERE id = $id AND status IN (0, 1);
            """;
        command.Parameters.AddWithValue("$unknown", (int)PrayerStatus.Unknown);
        command.Parameters.AddWithValue("$updated", DbConvert.Iso(nowUtc));
        command.Parameters.AddWithValue("$id", occurrenceId);
        command.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    private static PrayerOccurrence Read(SqliteDataReader reader)
    {
        var localText = reader.GetString(4);
        var offset = reader.GetInt32(5);

        return new PrayerOccurrence
        {
            Id = reader.GetInt64(0),
            LocalDate = DbConvert.ParseDate(reader.GetString(1)),
            Prayer = (Prayer)reader.GetInt32(2),
            Scheduled = DbConvert.ReadScheduled(localText, offset),
            ScheduledLocalText = localText,
            Location = new GeoLocation
            {
                City = reader.GetString(7),
                Region = reader.GetString(8),
                Country = reader.GetString(9),
                CountryCode = reader.GetString(10),
                Latitude = reader.GetDouble(11),
                Longitude = reader.GetDouble(12),
                Source = (LocationSource)reader.GetInt32(13),
                AccuracyMeters = reader.IsDBNull(14) ? null : reader.GetDouble(14),
                TimeZoneId = reader.GetString(6)
            },
            CalculationMethodId = reader.GetString(15),
            Madhab = (AsrMadhab)reader.GetInt32(16),
            Status = ReadStatus(reader.GetInt32(17)),
            ConfirmedAt = reader.IsDBNull(18) ? null : DbConvert.ParseInstant(reader.GetString(18)),
            ConfirmationSource = (ConfirmationSource)reader.GetInt32(19),
            IsRetroactive = reader.GetInt32(20) != 0,
            IsRecovered = reader.GetInt32(21) != 0,
            Notes = reader.IsDBNull(22) ? null : reader.GetString(22),
            CreatedAt = DbConvert.ParseInstant(reader.GetString(23)),
            UpdatedAt = DbConvert.ParseInstant(reader.GetString(24)),
            MadeUpAt = reader.IsDBNull(25) ? null : DbConvert.ParseInstant(reader.GetString(25))
        };
    }

    /// <summary>Status 4 was "Excused" in older builds. It is retired, so such rows are
    /// surfaced as Missed instead of an undefined enum value.</summary>
    private static PrayerStatus ReadStatus(int raw) => raw switch
    {
        4 => PrayerStatus.Missed,
        _ when Enum.IsDefined(typeof(PrayerStatus), raw) => (PrayerStatus)raw,
        _ => PrayerStatus.Unknown
    };
}
