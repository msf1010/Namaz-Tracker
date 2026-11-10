using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Namaz.Data;

internal static class DbConvert
{
    public static string Iso(DateTimeOffset value)
        => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    public static string Iso(DateTime value)
        => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static string? Iso(DateTimeOffset? value)
        => value?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    public static DateTimeOffset ParseInstant(string value)
        => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();

    public static DateTimeOffset? ParseNullableInstant(object? value)
        => value is null or DBNull ? null : ParseInstant((string)value);

    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateOnly ParseDate(string value)
        => DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateTimeOffset ReadScheduled(string localText, int offsetMinutes)
    {
        if (DateTime.TryParseExact(
                localText,
                "yyyy-MM-dd HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var wall))
        {
            return new DateTimeOffset(DateTime.SpecifyKind(wall, DateTimeKind.Unspecified),
                TimeSpan.FromMinutes(offsetMinutes));
        }

        return DateTimeOffset.Parse(localText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    }

    public static string? Nullable(object? value) => value is null or DBNull ? null : (string)value;
}
