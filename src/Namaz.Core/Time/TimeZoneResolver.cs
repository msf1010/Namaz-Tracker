using Namaz.Core.Domain;

namespace Namaz.Core.Time;

public static class TimeZoneResolver
{
    /// <summary>
    /// Resolves IANA or Windows timezone identifiers. .NET on Windows accepts IANA ids
    /// through ICU; a small fallback keeps old systems working.
    /// </summary>
    public static TimeZoneInfo Resolve(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }

        return TimeZoneInfo.Local;
    }

    public static bool TryResolve(string? id, out TimeZoneInfo zone)
    {
        zone = TimeZoneInfo.Local;
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }

    /// <summary>Best-effort timezone guess from a longitude, used only as a starting point
    /// in the manual location editor. Users always confirm the timezone.</summary>
    public static string SuggestZoneId(double longitude)
    {
        var offset = Math.Clamp((int)Math.Round(longitude / 15.0), -12, 14);
        var candidates = TimeZoneInfo.GetSystemTimeZones()
            .Where(z => z.BaseUtcOffset.TotalHours == offset && z.Id.Contains('/'))
            .ToList();

        if (candidates.Count > 0)
        {
            return candidates[0].Id;
        }

        var byOffset = TimeZoneInfo.GetSystemTimeZones()
            .OrderBy(z => Math.Abs(z.BaseUtcOffset.TotalHours - offset))
            .ThenBy(z => z.Id, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        return byOffset?.Id ?? TimeZoneInfo.Local.Id;
    }

    public static DateTimeOffset ToLocal(DateTimeOffset instant, TimeZoneInfo zone)
        => TimeZoneInfo.ConvertTime(instant, zone);

    public static DateTimeOffset NowIn(TimeZoneInfo zone)
        => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone);
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public sealed class FixedClock : IClock
{
    public FixedClock(DateTimeOffset utcNow) => UtcNow = utcNow;

    public DateTimeOffset UtcNow { get; set; }
}
