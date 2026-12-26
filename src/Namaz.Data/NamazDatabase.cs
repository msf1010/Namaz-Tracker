using Microsoft.Data.Sqlite;

namespace Namaz.Data;

public sealed class NamazDatabase
{
    private const int SchemaVersion = 2;

    public NamazDatabase(string filePath)
    {
        FilePath = Path.GetFullPath(filePath);
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true
        }.ToString();
    }

    public string FilePath { get; }

    public string ConnectionString { get; }

    public SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    public void Initialize()
    {
        using var connection = OpenConnection();
        using (var mode = connection.CreateCommand())
        {
            mode.CommandText = "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;";
            mode.ExecuteNonQuery();
        }

        var version = GetUserVersion(connection);
        if (version < SchemaVersion)
        {
            using var transaction = connection.BeginTransaction();
            using var create = connection.CreateCommand();
            create.Transaction = transaction;
            if (version == 0)
            {
                create.CommandText = SchemaV1;
                create.ExecuteNonQuery();
            }

            create.CommandText = "ALTER TABLE occurrences ADD COLUMN made_up_utc TEXT;";
            create.ExecuteNonQuery();
            create.CommandText = $"PRAGMA user_version = {SchemaVersion};";
            create.ExecuteNonQuery();
            transaction.Commit();
        }
        else if (version > SchemaVersion)
        {
            throw new InvalidOperationException(
                $"This database was created by a newer version of Namaz (schema {version}).");
        }
    }

    public bool CheckIntegrity(out string message)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        var result = command.ExecuteScalar()?.ToString() ?? "unknown";
        message = result;
        return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
    }

    public void Checkpoint()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        command.ExecuteNonQuery();
    }

    private static int GetUserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private const string SchemaV1 = """
        CREATE TABLE IF NOT EXISTS locations (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            city TEXT NOT NULL,
            region TEXT NOT NULL DEFAULT '',
            country TEXT NOT NULL DEFAULT '',
            country_code TEXT NOT NULL DEFAULT '',
            latitude REAL NOT NULL,
            longitude REAL NOT NULL,
            timezone_id TEXT NOT NULL,
            source INTEGER NOT NULL DEFAULT 0,
            accuracy_meters REAL NULL,
            label TEXT NOT NULL DEFAULT '',
            is_primary INTEGER NOT NULL DEFAULT 0,
            created_utc TEXT NOT NULL,
            last_used_utc TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS occurrences (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            local_date TEXT NOT NULL,
            prayer INTEGER NOT NULL,
            scheduled_utc TEXT NOT NULL,
            scheduled_local_text TEXT NOT NULL,
            scheduled_offset_minutes INTEGER NOT NULL DEFAULT 0,
            timezone_id TEXT NOT NULL,
            city TEXT NOT NULL DEFAULT '',
            region TEXT NOT NULL DEFAULT '',
            country TEXT NOT NULL DEFAULT '',
            country_code TEXT NOT NULL DEFAULT '',
            latitude REAL NOT NULL,
            longitude REAL NOT NULL,
            location_source INTEGER NOT NULL DEFAULT 0,
            accuracy_meters REAL NULL,
            calc_method TEXT NOT NULL,
            asr_madhab INTEGER NOT NULL,
            status INTEGER NOT NULL DEFAULT 0,
            confirmed_utc TEXT NULL,
            confirmation_source INTEGER NOT NULL DEFAULT 0,
            is_retroactive INTEGER NOT NULL DEFAULT 0,
            is_recovered INTEGER NOT NULL DEFAULT 0,
            notes TEXT NULL,
            created_utc TEXT NOT NULL,
            updated_utc TEXT NOT NULL,
            UNIQUE(local_date, prayer)
        );

        CREATE INDEX IF NOT EXISTS ix_occurrences_date ON occurrences(local_date);
        CREATE INDEX IF NOT EXISTS ix_occurrences_scheduled ON occurrences(scheduled_utc);
        CREATE INDEX IF NOT EXISTS ix_occurrences_status ON occurrences(status);

        CREATE TABLE IF NOT EXISTS reminder_state (
            occurrence_id INTEGER PRIMARY KEY,
            next_due_utc TEXT NULL,
            snooze_until_utc TEXT NULL,
            last_shown_utc TEXT NULL,
            reminder_count INTEGER NOT NULL DEFAULT 0,
            stopped INTEGER NOT NULL DEFAULT 0,
            stop_reason TEXT NULL,
            updated_utc TEXT NOT NULL,
            FOREIGN KEY(occurrence_id) REFERENCES occurrences(id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS settings (
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS app_state (
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );
        """;
}
