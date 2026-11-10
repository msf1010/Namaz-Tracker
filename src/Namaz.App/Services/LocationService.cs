using System.Net.Http;
using System.Text.Json;
using Namaz.App.Infrastructure;
using Namaz.Core.Domain;
using Namaz.Core.Time;
using Windows.Devices.Geolocation;

namespace Namaz.App.Services;

public sealed record LocationResult(GeoLocation? Location, string? Error = null, bool PermissionDenied = false)
{
    public bool Success => Location is not null;
}

/// <summary>
/// Location acquisition in the order the app promises: Windows device location, then IP-based
/// lookup (disclosed as approximate), then manual selection. Nothing runs in the background;
/// each method is invoked by an explicit user action.
/// </summary>
public sealed class LocationService
{
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(8) };

    public async Task<LocationResult> DetectWindowsLocationAsync()
    {
        try
        {
            var access = await Geolocator.RequestAccessAsync();
            if (access != GeolocationAccessStatus.Allowed)
            {
                return new LocationResult(null,
                    access == GeolocationAccessStatus.Denied
                        ? "Windows location access is turned off for this app. You can enable it in Settings > Privacy & security > Location."
                        : "Windows location services are not available on this device.",
                    PermissionDenied: access == GeolocationAccessStatus.Denied);
            }

            var locator = new Geolocator { DesiredAccuracyInMeters = 1000 };
            var position = await locator.GetGeopositionAsync(TimeSpan.FromMinutes(4), TimeSpan.FromSeconds(15));
            var coordinate = position.Coordinate;
            var latitude = coordinate.Point.Position.Latitude;
            var longitude = coordinate.Point.Position.Longitude;
            var accuracy = coordinate.Accuracy;

            var nearest = CityDatabase.Instance.FindNearest(latitude, longitude, 200);
            var timeZone = nearest?.TimeZoneId ?? TimeZoneInfo.Local.Id;
            var location = new GeoLocation
            {
                City = nearest is not null && DistanceKm(latitude, longitude, nearest.Latitude, nearest.Longitude) <= 100
                    ? nearest.Name
                    : "Current location",
                Region = nearest?.Region ?? string.Empty,
                Country = nearest?.Country ?? string.Empty,
                CountryCode = nearest?.CountryCode ?? string.Empty,
                Latitude = latitude,
                Longitude = longitude,
                TimeZoneId = timeZone,
                Source = LocationSource.WindowsGeolocation,
                AccuracyMeters = accuracy
            };

            return new LocationResult(location);
        }
        catch (UnauthorizedAccessException ex)
        {
            Logger.Warn($"Windows location unavailable: {ex.Message}");
            return new LocationResult(null, "Windows location access was not granted.", PermissionDenied: true);
        }
        catch (Exception ex)
        {
            Logger.Warn($"Windows location failed: {ex.Message}");
            return new LocationResult(null,
                "Windows could not determine your location. You can try IP-based detection or choose a city manually.");
        }
    }

    /// <summary>IP lookup is approximate and requires an internet request. Callers must show the
    /// disclosure before invoking this.</summary>
    public async Task<LocationResult> DetectIpLocationAsync()
    {
        var fromIpWho = await TryIpWhoIsAsync();
        if (fromIpWho.Success)
        {
            return fromIpWho;
        }

        var fromIpApi = await TryIpApiAsync();
        return fromIpApi.Success ? fromIpApi : new LocationResult(null,
            "IP-based location could not be determined. Check your connection or choose a city manually.");
    }

    private static async Task<LocationResult> TryIpWhoIsAsync()
    {
        try
        {
            using var response = await HttpClient.GetAsync("https://ipwho.is/");
            if (!response.IsSuccessStatusCode)
            {
                return new LocationResult(null);
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = document.RootElement;
            if (root.TryGetProperty("success", out var success) && !success.GetBoolean())
            {
                return new LocationResult(null);
            }

            var latitude = root.GetProperty("latitude").GetDouble();
            var longitude = root.GetProperty("longitude").GetDouble();
            var city = root.TryGetProperty("city", out var c) ? c.GetString() ?? "Current location" : "Current location";
            var region = root.TryGetProperty("region", out var r) ? r.GetString() ?? string.Empty : string.Empty;
            var country = root.TryGetProperty("country", out var co) ? co.GetString() ?? string.Empty : string.Empty;
            var code = root.TryGetProperty("country_code", out var cc) ? cc.GetString() ?? string.Empty : string.Empty;
            var timezone = root.TryGetProperty("timezone", out var tz)
                           && tz.TryGetProperty("id", out var id)
                ? id.GetString() ?? string.Empty
                : string.Empty;

            return new LocationResult(new GeoLocation
            {
                City = city,
                Region = region,
                Country = country,
                CountryCode = code,
                Latitude = latitude,
                Longitude = longitude,
                TimeZoneId = string.IsNullOrWhiteSpace(timezone) ? TimeZoneResolver.SuggestZoneId(longitude) : timezone,
                Source = LocationSource.IpGeolocation,
                AccuracyMeters = null
            });
        }
        catch (Exception ex)
        {
            Logger.Warn($"IP location (ipwho.is) failed: {ex.Message}");
            return new LocationResult(null);
        }
    }

    private static async Task<LocationResult> TryIpApiAsync()
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://ipapi.co/json/");
            request.Headers.UserAgent.ParseAdd("Namaz/1.0");
            using var response = await HttpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                return new LocationResult(null);
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = document.RootElement;
            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.True)
            {
                return new LocationResult(null);
            }

            var latitude = root.GetProperty("latitude").GetDouble();
            var longitude = root.GetProperty("longitude").GetDouble();
            return new LocationResult(new GeoLocation
            {
                City = root.TryGetProperty("city", out var c) ? c.GetString() ?? "Current location" : "Current location",
                Region = root.TryGetProperty("region", out var r) ? r.GetString() ?? string.Empty : string.Empty,
                Country = root.TryGetProperty("country_name", out var co) ? co.GetString() ?? string.Empty : string.Empty,
                CountryCode = root.TryGetProperty("country_code", out var cc) ? cc.GetString() ?? string.Empty : string.Empty,
                Latitude = latitude,
                Longitude = longitude,
                TimeZoneId = root.TryGetProperty("timezone", out var tz) && !string.IsNullOrWhiteSpace(tz.GetString())
                    ? tz.GetString()!
                    : TimeZoneResolver.SuggestZoneId(longitude),
                Source = LocationSource.IpGeolocation
            });
        }
        catch (Exception ex)
        {
            Logger.Warn($"IP location (ipapi.co) failed: {ex.Message}");
            return new LocationResult(null);
        }
    }

    public static GeoLocation FromCity(CityRecord city) => new()
    {
        City = city.Name,
        Region = city.Region,
        Country = city.Country,
        CountryCode = city.CountryCode,
        Latitude = city.Latitude,
        Longitude = city.Longitude,
        TimeZoneId = city.TimeZoneId,
        Source = LocationSource.CityDatabase
    };

    public static GeoLocation Manual(double latitude, double longitude, string timeZoneId, string name)
        => new()
        {
            City = string.IsNullOrWhiteSpace(name) ? "Custom location" : name.Trim(),
            Latitude = latitude,
            Longitude = longitude,
            TimeZoneId = timeZoneId,
            Source = LocationSource.Manual
        };

    public static bool IsValidCoordinate(double latitude, double longitude)
        => latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;

    private static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double radius = 6371.0;
        double ToRad(double degrees) => degrees * Math.PI / 180.0;
        var dLat = ToRad(lat2 - lat1);
        var dLon = ToRad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * radius * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}
