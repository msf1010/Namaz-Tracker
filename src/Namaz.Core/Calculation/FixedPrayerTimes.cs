using Namaz.Core.Domain;

namespace Namaz.Core.Calculation;

public sealed record FixedPrayerTimes
{
    public TimeOnly? Fajr { get; init; }
    public TimeOnly? Dhuhr { get; init; }
    public TimeOnly? Jumuah { get; init; }
    public TimeOnly? Asr { get; init; }
    public TimeOnly? Maghrib { get; init; }
    public TimeOnly? Isha { get; init; }

    public TimeOnly? For(Prayer prayer, DateOnly date) => prayer switch
    {
        Prayer.Fajr => Fajr,
        Prayer.Dhuhr when date.DayOfWeek == DayOfWeek.Friday => Jumuah ?? Dhuhr,
        Prayer.Dhuhr => Dhuhr,
        Prayer.Asr => Asr,
        Prayer.Maghrib => Maghrib,
        Prayer.Isha => Isha,
        _ => null
    };
}
