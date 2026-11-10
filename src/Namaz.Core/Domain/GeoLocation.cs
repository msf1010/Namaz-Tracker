using System.Globalization;

namespace Namaz.Core.Domain;

/// <summary>
/// A geographic location together with the timezone used to display its prayer times.
/// Instances are snapshotted onto each prayer occurrence, so later location changes never
/// rewrite history.
/// </summary>
public sealed record GeoLocation
{
    public required string City { get; init; }
    public string Region { get; init; } = string.Empty;
    public string Country { get; init; } = string.Empty;
    public string CountryCode { get; init; } = string.Empty;
    public required double Latitude { get; init; }
    public required double Longitude { get; init; }
    public required string TimeZoneId { get; init; }
    public LocationSource Source { get; init; } = LocationSource.Manual;
    public double? AccuracyMeters { get; init; }

    public string DisplayName
    {
        get
        {
            var parts = new[] { City, Region, Country }
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            return string.Join(", ", parts);
        }
    }

    public string CoordinatesText =>
        string.Create(CultureInfo.InvariantCulture, $"{Latitude:0.0000}°, {Longitude:0.0000}°");

    public TimeZoneInfo ResolveTimeZone() => Time.TimeZoneResolver.Resolve(TimeZoneId);

    public static GeoLocation FromCoordinates(double latitude, double longitude, string timeZoneId, string city = "Custom location")
        => new()
        {
            City = city,
            Latitude = latitude,
            Longitude = longitude,
            TimeZoneId = timeZoneId,
            Source = LocationSource.Manual
        };
}

public sealed class SavedLocation
{
    public long Id { get; set; }
    public required GeoLocation Location { get; set; }
    public string Label { get; set; } = string.Empty;
    public bool IsPrimary { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }

    public string Title => string.IsNullOrWhiteSpace(Label) ? Location.City : Label;
}
