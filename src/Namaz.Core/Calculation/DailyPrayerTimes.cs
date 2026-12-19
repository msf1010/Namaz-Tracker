using Namaz.Core.Domain;

namespace Namaz.Core.Calculation;

public sealed class DailyPrayerTimes
{
    public required DateOnly Date { get; init; }
    public required GeoLocation Location { get; init; }
    public required string MethodId { get; init; }
    public required string MethodName { get; init; }
    public required AsrMadhab Madhab { get; init; }
    public required HighLatitudeRule HighLatitudeRule { get; init; }
    public bool HighLatitudeAdjusted { get; init; }
    public bool ExtremeLatitudeEstimated { get; init; }

    public required DateTimeOffset Fajr { get; init; }
    public required DateTimeOffset Sunrise { get; init; }
    public required DateTimeOffset Dhuhr { get; init; }
    public required DateTimeOffset Asr { get; init; }
    public required DateTimeOffset Maghrib { get; init; }
    public required DateTimeOffset Isha { get; init; }
    public DateTimeOffset? CalculatedFajr { get; init; }
    public DateTimeOffset? CalculatedMaghrib { get; init; }
    public DateTimeOffset FastingFajr => CalculatedFajr ?? Fajr;
    public DateTimeOffset FastingMaghrib => CalculatedMaghrib ?? Maghrib;

    /// <summary>Start of the last third of the night that ends at this date's Fajr. Tahajjud is
    /// optional and is recorded from this point until Fajr.</summary>
    public required DateTimeOffset Tahajjud { get; init; }

    public DateTimeOffset TimeFor(Prayer prayer) => prayer switch
    {
        Prayer.Tahajjud => Tahajjud,
        Prayer.Fajr => Fajr,
        Prayer.Dhuhr => Dhuhr,
        Prayer.Asr => Asr,
        Prayer.Maghrib => Maghrib,
        Prayer.Isha => Isha,
        _ => throw new ArgumentOutOfRangeException(nameof(prayer))
    };

    public IEnumerable<(Prayer Prayer, DateTimeOffset Time)> Obligatory =>
        PrayerExtensions.Obligatory.Select(p => (p, TimeFor(p)));

    /// <summary>Returns the next obligatory prayer after <paramref name="now"/>, or null.</summary>
    public (Prayer Prayer, DateTimeOffset Time)? NextPrayer(DateTimeOffset now)
    {
        foreach (var (prayer, time) in Obligatory.OrderBy(item => item.Time))
        {
            if (time > now)
            {
                return (prayer, time);
            }
        }

        return null;
    }
}
