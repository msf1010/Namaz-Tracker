using Namaz.Core.Domain;

namespace Namaz.Core.Reminders;

public sealed record ReminderPolicy
{
    public bool Enabled { get; init; } = true;
    public int IntervalMinutes { get; init; } = 2;
    public int SnoozeMinutes { get; init; } = 10;
    public bool QuietHoursEnabled { get; init; }
    public int QuietStartMinuteOfDay { get; init; } = 22 * 60 + 30;
    public int QuietEndMinuteOfDay { get; init; } = 5 * 60;
    public bool[] PrayerEnabled { get; init; } = { true, true, true, true, true };
    public bool PersistentPopup { get; init; } = true;
    public bool ContinueAfterDismiss { get; init; } = true;

    public bool IsEnabledFor(Prayer prayer)
    {
        if (!prayer.IsObligatory())
        {
            return false;
        }

        var index = (int)prayer;
        return PrayerEnabled is { Length: 5 } && index >= 0 && index < 5 && PrayerEnabled[index];
    }

    /// <summary>Checks a wall-clock time against the configured quiet window, including
    /// windows that span midnight.</summary>
    public bool IsQuietAt(DateTimeOffset localNow)
    {
        if (!QuietHoursEnabled)
        {
            return false;
        }

        var minute = localNow.Hour * 60 + localNow.Minute;
        var start = Math.Clamp(QuietStartMinuteOfDay, 0, 1439);
        var end = Math.Clamp(QuietEndMinuteOfDay, 0, 1439);

        if (start == end)
        {
            return false;
        }

        return start < end
            ? minute >= start && minute < end
            : minute >= start || minute < end;
    }
}
