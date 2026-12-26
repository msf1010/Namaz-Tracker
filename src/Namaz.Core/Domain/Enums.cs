namespace Namaz.Core.Domain;

/// <summary>
/// Recorded state of a single prayer occurrence. Unknown means "no information yet";
/// it is never treated as missed.
/// </summary>
public enum PrayerStatus
{
    Unknown = 0,
    Pending = 1,
    Prayed = 2,
    Missed = 3,

    // 4 was the retired "Excused" status. It is deliberately not reused: rows written
    // by older builds still carry that value and are read back as Missed.
    /// <summary>Missed on time and set aside for make-up. Completion is tracked separately.</summary>
    Qaza = 5
}

public static class PrayerStatusExtensions
{
    public static bool IsResolved(this PrayerStatus status) =>
        status is PrayerStatus.Prayed or PrayerStatus.Missed or PrayerStatus.Qaza;

    public static bool IsUnresolved(this PrayerStatus status) =>
        status is PrayerStatus.Unknown or PrayerStatus.Pending;

    public static string ToDisplayName(this PrayerStatus status) => status switch
    {
        PrayerStatus.Unknown => "Not recorded",
        PrayerStatus.Pending => "Awaiting confirmation",
        PrayerStatus.Prayed => "Prayed",
        PrayerStatus.Missed => "Missed",
        PrayerStatus.Qaza => "Qaza",
        _ => status.ToString()
    };
}

public enum ConfirmationSource
{
    None = 0,
    Reminder = 1,
    Manual = 2,
    Recovery = 3,
    Import = 4
}

public enum AsrMadhab
{
    Shafii = 0,
    Hanafi = 1
}

public enum HighLatitudeRule
{
    MiddleOfTheNight = 0,
    SeventhOfTheNight = 1,
    TwilightAngle = 2
}

public enum LocationSource
{
    Manual = 0,
    WindowsGeolocation = 1,
    IpGeolocation = 2,
    CityDatabase = 3,
    DeviceTimeZone = 4
}

public enum LocationMode
{
    Automatic = 0,
    Manual = 1
}

public enum ThemeMode
{
    System = 0,
    Light = 1,
    Dark = 2
}

public enum ClockFormat
{
    TwelveHour = 0,
    TwentyFourHour = 1
}
