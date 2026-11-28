using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Namaz.Data;

public sealed record BackupFile(string Path, DateTimeOffset CreatedAt, long SizeBytes)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

public sealed record BackupResult(string Path, long SizeBytes);

/// <summary>
/// Local-only backup/restore. Backups are ordinary SQLite files created through the engine's
/// online backup API, so a live WAL database is copied consistently.
/// </summary>
public sealed class BackupService
{
    private readonly NamazDatabase _database;
    private readonly string _backupDirectory;

    public BackupService(NamazDatabase database, string backupDirectory)
    {
        _database = database;
        _backupDirectory = Path.GetFullPath(backupDirectory);
        Directory.CreateDirectory(_backupDirectory);
    }

    public string BackupDirectory => _backupDirectory;

    public BackupResult CreateBackup(string? label = null)
    {
        _database.Checkpoint();
        var stamp = DateTimeOffset.Now.ToString("yyyy-MM-dd-HHmmssff", CultureInfo.InvariantCulture);
        var suffix = string.IsNullOrWhiteSpace(label) ? string.Empty : "-" + Sanitize(label);
        var target = Path.Combine(_backupDirectory, $"namaz-{stamp}{suffix}.db");
        var counter = 1;
        while (File.Exists(target))
        {
            target = Path.Combine(_backupDirectory, $"namaz-{stamp}{suffix}-{counter++}.db");
        }

        using (var source = _database.OpenConnection())
        using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder
               {
                   DataSource = target,
                   Mode = SqliteOpenMode.ReadWriteCreate,
                   Pooling = false
               }.ToString()))
        {
            destination.Open();
            source.BackupDatabase(destination);
        }

        var info = new FileInfo(target);
        return new BackupResult(target, info.Exists ? info.Length : 0);
    }

    public IReadOnlyList<BackupFile> ListBackups()
    {
        if (!Directory.Exists(_backupDirectory))
        {
            return Array.Empty<BackupFile>();
        }

        return Directory.EnumerateFiles(_backupDirectory, "namaz-*.db")
            .Select(path => new FileInfo(path))
            .Where(info => info.Exists)
            .OrderByDescending(info => info.CreationTimeUtc)
            .Select(info => new BackupFile(info.FullName, info.CreationTimeUtc, info.Length))
            .ToList();
    }

    public bool Verify(string backupPath, out string message)
    {
        if (!File.Exists(backupPath))
        {
            message = "The backup file does not exist.";
            return false;
        }

        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = backupPath,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA integrity_check;";
            var result = command.ExecuteScalar()?.ToString() ?? "unknown";
            message = result;
            return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return false;
        }
    }

    /// <summary>Replaces the live database with the given backup. A safety copy of the current
    /// database is written first so a bad restore can be undone.</summary>
    public BackupResult Restore(string backupPath, bool createSafetyBackup = true)
    {
        if (!File.Exists(backupPath))
        {
            throw new FileNotFoundException("Backup file not found.", backupPath);
        }

        if (!Verify(backupPath, out var message))
        {
            throw new InvalidOperationException($"Backup failed its integrity check: {message}");
        }

        BackupResult? safety = null;
        if (createSafetyBackup)
        {
            safety = CreateBackup("pre-restore");
        }

        _database.Checkpoint();
        SqliteConnection.ClearAllPools();
        File.Copy(backupPath, _database.FilePath, overwrite: true);

        foreach (var sidecar in new[] { _database.FilePath + "-wal", _database.FilePath + "-shm" })
        {
            if (File.Exists(sidecar))
            {
                File.Delete(sidecar);
            }
        }

        _database.Initialize();
        return safety ?? new BackupResult(backupPath, new FileInfo(backupPath).Length);
    }

    /// <summary>Keeps the newest <paramref name="retention"/> automatic backups. Manual backups
    /// without a stamp suffix and safety copies are left untouched.</summary>
    public int Prune(int retention)
    {
        retention = Math.Max(1, retention);
        var automatic = ListBackups()
            .Where(file => file.FileName.StartsWith("namaz-", StringComparison.Ordinal)
                           && !file.FileName.Contains("manual", StringComparison.OrdinalIgnoreCase)
                           && !file.FileName.Contains("pre-restore", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var removed = 0;
        foreach (var file in automatic.Skip(retention))
        {
            try
            {
                File.Delete(file.Path);
                removed++;
            }
            catch (IOException)
            {
                // A locked backup is harmless; the next prune pass will retry it.
            }
        }

        return removed;
    }

    private static string Sanitize(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(value.Where(c => !invalid.Contains(c) && c != ' ').ToArray());
        return cleaned.Length > 32 ? cleaned[..32] : cleaned;
    }
}
