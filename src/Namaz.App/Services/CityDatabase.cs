using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace Namaz.App.Services;

public sealed record CityRecord(
    string Name,
    string Region,
    string Country,
    string CountryCode,
    double Latitude,
    double Longitude,
    string TimeZoneId,
    int Population)
{
    public string SearchName { get; init; } = string.Empty;
    public string SearchPlace { get; init; } = string.Empty;

    public string DisplayName
    {
        get
        {
            var parts = new[] { Name, Region, Country }
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            return string.Join(", ", parts);
        }
    }

    public string Subtitle => string.Join(", ", new[] { Region, Country }
        .Where(p => !string.IsNullOrWhiteSpace(p))
        .Distinct(StringComparer.OrdinalIgnoreCase));

    public override string ToString() => DisplayName;
}

/// <summary>Offline city lookup from the bundled GeoNames extract (~34,000 cities).
/// Nothing is downloaded at runtime.</summary>
public sealed class CityDatabase
{
    private static readonly Lazy<CityDatabase> InstanceHolder = new(() => new CityDatabase());
    private readonly List<CityRecord> _cities = new();

    private CityDatabase()
    {
        Load();
    }

    public static CityDatabase Instance => InstanceHolder.Value;

    public int Count => _cities.Count;

    public IReadOnlyList<CityRecord> Search(string query, int limit = 25)
    {
        var normalized = Normalize(query);
        if (normalized.Length == 0)
        {
            return Array.Empty<CityRecord>();
        }

        var tokens = normalized.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var nameToken = tokens[0];
        var placeToken = tokens.Length > 1 ? tokens[1] : null;

        return _cities
            .Where(city =>
            {
                if (!city.SearchName.StartsWith(nameToken, StringComparison.Ordinal) &&
                    !city.SearchName.Contains(nameToken, StringComparison.Ordinal))
                {
                    return false;
                }

                return placeToken is null
                       || city.SearchPlace.Contains(placeToken, StringComparison.Ordinal);
            })
            .OrderByDescending(city => city.Name.StartsWith(nameToken, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(city => city.Population)
            .Take(limit)
            .ToList();
    }

    public CityRecord? FindNearest(double latitude, double longitude, double maxKilometers = 250)
    {
        CityRecord? best = null;
        var bestDistance = double.MaxValue;
        foreach (var city in _cities)
        {
            var distance = Haversine(latitude, longitude, city.Latitude, city.Longitude);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = city;
            }
        }

        return bestDistance <= maxKilometers ? best : null;
    }

    private void Load()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith("cities.tsv", StringComparison.OrdinalIgnoreCase));
        if (resourceName is null)
        {
            return;
        }

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split('\t');
            if (parts.Length < 8)
            {
                continue;
            }

            if (!double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var latitude)
                || !double.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var longitude)
                || !int.TryParse(parts[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out var population))
            {
                continue;
            }

            var city = new CityRecord(
                parts[0], parts[1], parts[2], parts[3], latitude, longitude, parts[6], population)
            {
                SearchName = Normalize(parts[0]),
                SearchPlace = Normalize(parts[1] + " " + parts[2] + " " + parts[3])
            };
            _cities.Add(city);
        }
    }

    public static string Normalize(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var decomposed = value.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c);
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    private static double Haversine(double lat1, double lon1, double lat2, double lon2)
    {
        const double earthRadiusKm = 6371.0;
        var dLat = ToRadians(lat2 - lat1);
        var dLon = ToRadians(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2))
                * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * earthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180.0;
}
