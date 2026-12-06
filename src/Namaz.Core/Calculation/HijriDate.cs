using System.Globalization;

namespace Namaz.Core.Calculation;

public static class HijriDate
{
    private static readonly string[] Months =
    {
        "Muharram", "Safar", "Rabi al-Awwal", "Rabi al-Thani", "Jumada al-Ula", "Jumada al-Thani",
        "Rajab", "Sha'ban", "Ramadan", "Shawwal", "Dhu al-Qi'dah", "Dhu al-Hijjah"
    };

    public static string MonthName(int month) => Months[month - 1];

    public static DateOnly Adjust(DateOnly date, int days)
        => DateOnly.FromDayNumber(Math.Clamp(date.DayNumber + days, 0, DateOnly.MaxValue.DayNumber));

    public static bool IsRamadan(DateOnly civilDate, int adjustment)
    {
        var calendar = new UmAlQuraCalendar();
        var date = Adjust(civilDate, adjustment).ToDateTime(TimeOnly.MinValue);
        return date >= calendar.MinSupportedDateTime && date <= calendar.MaxSupportedDateTime
            && calendar.GetMonth(date) == 9;
    }

    public static DateOnly ReferenceDate(DateOnly localDate, DateTimeOffset now, DateTimeOffset? maghrib)
        => maghrib is { } sunset && now >= sunset && localDate < DateOnly.MaxValue
            ? localDate.AddDays(1)
            : localDate;

    public static string? Format(DateOnly referenceDate)
    {
        var calendar = new UmAlQuraCalendar();
        var date = referenceDate.ToDateTime(TimeOnly.MinValue);
        if (date < calendar.MinSupportedDateTime || date > calendar.MaxSupportedDateTime)
        {
            return null;
        }

        return $"{calendar.GetDayOfMonth(date)} {MonthName(calendar.GetMonth(date))} {calendar.GetYear(date)} AH";
    }
}
