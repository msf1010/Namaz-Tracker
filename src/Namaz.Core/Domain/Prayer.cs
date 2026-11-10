namespace Namaz.Core.Domain;

public enum Prayer
{
    Fajr = 0,
    Dhuhr = 1,
    Asr = 2,
    Maghrib = 3,
    Isha = 4,
    Tahajjud = 5
}

public static class PrayerExtensions
{
    /// <summary>The five obligatory prayers. The order matches the persisted reminder settings.</summary>
    public static readonly Prayer[] Obligatory = { Prayer.Fajr, Prayer.Dhuhr, Prayer.Asr, Prayer.Maghrib, Prayer.Isha };

    /// <summary>Every trackable entry in the order it appears on a day: Tahajjud is the optional
    /// night prayer that precedes Fajr.</summary>
    public static readonly Prayer[] Tracked = { Prayer.Tahajjud, Prayer.Fajr, Prayer.Dhuhr, Prayer.Asr, Prayer.Maghrib, Prayer.Isha };

    public static string ToDisplayName(this Prayer prayer) => prayer switch
    {
        Prayer.Tahajjud => "Tahajjud",
        Prayer.Fajr => "Fajr",
        Prayer.Dhuhr => "Dhuhr",
        Prayer.Asr => "Asr",
        Prayer.Maghrib => "Maghrib",
        Prayer.Isha => "Isha",
        _ => prayer.ToString()
    };

    public static string ToArabicName(this Prayer prayer) => prayer switch
    {
        Prayer.Tahajjud => "التهجد",
        Prayer.Fajr => "الفجر",
        Prayer.Dhuhr => "الظهر",
        Prayer.Asr => "العصر",
        Prayer.Maghrib => "المغرب",
        Prayer.Isha => "العشاء",
        _ => string.Empty
    };

    public static bool IsObligatory(this Prayer prayer) => prayer is >= Prayer.Fajr and <= Prayer.Isha;

    public static int DisplayOrder(this Prayer prayer) => prayer == Prayer.Tahajjud ? 0 : (int)prayer + 1;

    public static bool IsValid(this Prayer prayer) => Enum.IsDefined(prayer);
}
