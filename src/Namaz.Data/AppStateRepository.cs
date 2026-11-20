namespace Namaz.Data;

public sealed class AppStateRepository
{
    private const string LastHeartbeatKey = "last_heartbeat_utc";
    private const string LastBackupKey = "last_backup_utc";
    private const string LastStartupCheckKey = "last_startup_check_utc";
    private const string LastRecoveryNoticeKey = "last_recovery_notice_utc";
    private const string InstalledVersionKey = "installed_version";

    private readonly NamazDatabase _database;

    public AppStateRepository(NamazDatabase database) => _database = database;

    public string? GetString(string key)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM app_state WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    public void SetString(string key, string value)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO app_state (key, value) VALUES ($key, $value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    /// <summary>Whether the Dhuhr slot on this Friday was prayed as Jumuah rather than Dhuhr.
    /// Kept beside the prayer record so history keeps the choice.</summary>
    /// <returns>True/false when the user chose; null when nothing was chosen (the Friday
    /// slot then defaults to Jumuah).</returns>
    public bool? GetJumuahChoice(DateOnly date) => GetString(JumuahKey(date)) switch
    {
        "1" => true,
        "0" => false,
        _ => null
    };

    public void SetJumuahChoice(DateOnly date, bool? jumuah)
        => SetString(JumuahKey(date), jumuah is null ? string.Empty : jumuah.Value ? "1" : "0");

    private static string JumuahKey(DateOnly date) => "jumuah:" + date.ToString("yyyy-MM-dd");

    public DateTimeOffset? GetInstant(string key)
    {
        var text = GetString(key);
        return string.IsNullOrWhiteSpace(text) ? null : DbConvert.ParseInstant(text);
    }

    public void SetInstant(string key, DateTimeOffset value) => SetString(key, DbConvert.Iso(value));

    public DateTimeOffset? LastHeartbeat
    {
        get => GetInstant(LastHeartbeatKey);
        set
        {
            if (value is null) SetString(LastHeartbeatKey, string.Empty);
            else SetInstant(LastHeartbeatKey, value.Value);
        }
    }

    public DateTimeOffset? LastBackup
    {
        get => GetInstant(LastBackupKey);
        set
        {
            if (value is null) SetString(LastBackupKey, string.Empty);
            else SetInstant(LastBackupKey, value.Value);
        }
    }

    public DateTimeOffset? LastStartupCheck
    {
        get => GetInstant(LastStartupCheckKey);
        set
        {
            if (value is null) SetString(LastStartupCheckKey, string.Empty);
            else SetInstant(LastStartupCheckKey, value.Value);
        }
    }

    public DateTimeOffset? LastRecoveryNotice
    {
        get => GetInstant(LastRecoveryNoticeKey);
        set
        {
            if (value is null) SetString(LastRecoveryNoticeKey, string.Empty);
            else SetInstant(LastRecoveryNoticeKey, value.Value);
        }
    }

    public string? InstalledVersion
    {
        get => GetString(InstalledVersionKey);
        set => SetString(InstalledVersionKey, value ?? string.Empty);
    }

    /// <summary>Removes run markers so the next start treats a long gap as an offline window.
    /// Used when the user deliberately clears data.</summary>
    public void ClearRuntimeMarkers()
    {
        LastHeartbeat = null;
        LastBackup = null;
        LastStartupCheck = null;
        LastRecoveryNotice = null;
    }
}
