using Namaz.Core.Domain;

namespace Namaz.Data;

public sealed class LocationRepository
{
    private readonly NamazDatabase _database;

    public LocationRepository(NamazDatabase database) => _database = database;

    public IReadOnlyList<SavedLocation> GetAll()
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, city, region, country, country_code, latitude, longitude, timezone_id,
                   source, accuracy_meters, label, is_primary, created_utc, last_used_utc
            FROM locations
            ORDER BY is_primary DESC, city COLLATE NOCASE;
            """;
        using var reader = command.ExecuteReader();
        var result = new List<SavedLocation>();
        while (reader.Read())
        {
            result.Add(new SavedLocation
            {
                Id = reader.GetInt64(0),
                Location = new GeoLocation
                {
                    City = reader.GetString(1),
                    Region = reader.GetString(2),
                    Country = reader.GetString(3),
                    CountryCode = reader.GetString(4),
                    Latitude = reader.GetDouble(5),
                    Longitude = reader.GetDouble(6),
                    TimeZoneId = reader.GetString(7),
                    Source = (LocationSource)reader.GetInt32(8),
                    AccuracyMeters = reader.IsDBNull(9) ? null : reader.GetDouble(9)
                },
                Label = reader.GetString(10),
                IsPrimary = reader.GetInt32(11) != 0,
                CreatedAt = DbConvert.ParseInstant(reader.GetString(12)),
                LastUsedAt = reader.IsDBNull(13) ? null : DbConvert.ParseInstant(reader.GetString(13))
            });
        }

        return result;
    }

    public SavedLocation? Get(long id) => GetAll().FirstOrDefault(l => l.Id == id);

    public SavedLocation? GetPrimary() => GetAll().FirstOrDefault(l => l.IsPrimary);

    public long Add(GeoLocation location, string label = "", bool makePrimary = false)
    {
        var now = DateTimeOffset.UtcNow;
        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        if (makePrimary)
        {
            SetPrimaryInternal(connection, transaction, null);
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO locations (
                city, region, country, country_code, latitude, longitude, timezone_id,
                source, accuracy_meters, label, is_primary, created_utc)
            VALUES ($city, $region, $country, $countryCode, $lat, $lon, $tz,
                    $source, $accuracy, $label, $primary, $created);
            """;
        BindLocation(command, location);
        command.Parameters.AddWithValue("$label", label ?? string.Empty);
        command.Parameters.AddWithValue("$primary", makePrimary ? 1 : 0);
        command.Parameters.AddWithValue("$created", DbConvert.Iso(now));
        command.ExecuteNonQuery();

        using var idCommand = connection.CreateCommand();
        idCommand.Transaction = transaction;
        idCommand.CommandText = "SELECT last_insert_rowid();";
        var id = Convert.ToInt64(idCommand.ExecuteScalar());
        transaction.Commit();
        return id;
    }

    public void Update(long id, GeoLocation location, string label)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE locations SET
                city = $city, region = $region, country = $country, country_code = $countryCode,
                latitude = $lat, longitude = $lon, timezone_id = $tz,
                source = $source, accuracy_meters = $accuracy, label = $label
            WHERE id = $id;
            """;
        BindLocation(command, location);
        command.Parameters.AddWithValue("$label", label ?? string.Empty);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void Delete(long id)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM locations WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void SetPrimary(long id)
    {
        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        SetPrimaryInternal(connection, transaction, id);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE locations SET is_primary = 1 WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public void MarkUsed(long id, DateTimeOffset usedAt)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE locations SET last_used_utc = $used WHERE id = $id;";
        command.Parameters.AddWithValue("$used", DbConvert.Iso(usedAt));
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    private static void SetPrimaryInternal(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        Microsoft.Data.Sqlite.SqliteTransaction transaction,
        long? keepId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = keepId is null
            ? "UPDATE locations SET is_primary = 0;"
            : "UPDATE locations SET is_primary = 0 WHERE id <> $id;";
        if (keepId is not null)
        {
            command.Parameters.AddWithValue("$id", keepId.Value);
        }

        command.ExecuteNonQuery();
    }

    private static void BindLocation(Microsoft.Data.Sqlite.SqliteCommand command, GeoLocation location)
    {
        command.Parameters.AddWithValue("$city", location.City);
        command.Parameters.AddWithValue("$region", location.Region);
        command.Parameters.AddWithValue("$country", location.Country);
        command.Parameters.AddWithValue("$countryCode", location.CountryCode);
        command.Parameters.AddWithValue("$lat", location.Latitude);
        command.Parameters.AddWithValue("$lon", location.Longitude);
        command.Parameters.AddWithValue("$tz", location.TimeZoneId);
        command.Parameters.AddWithValue("$source", (int)location.Source);
        command.Parameters.AddWithValue("$accuracy", (object?)location.AccuracyMeters ?? DBNull.Value);
    }
}
