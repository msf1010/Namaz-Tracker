using Namaz.Core.Calculation;
using Namaz.Core.Domain;

namespace Namaz.Core.Settings;

public enum PopupPosition
{
    Center = 0,
    TopRight = 1,
    BottomRight = 2,
    BottomLeft = 3
}

public enum AppUpdateMode { Automatic, Manual }

public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    // General
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    public ClockFormat ClockFormat { get; set; } = ClockFormat.TwelveHour;
    public string Language { get; set; } = "en";
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public bool CloseToTray { get; set; } = true;

    // A scheduled task restarts Namaz (in the tray) if it stops unexpectedly.
    public bool AutoRestartWatchdog { get; set; } = true;
    public bool ShowSunrise { get; set; } = true;
    public bool OnboardingCompleted { get; set; }
    public AppUpdateMode? UpdateMode { get; set; }

    // Displays (device names such as \\.\DISPLAY1; null means the primary monitor)
    public string? AppWindowScreen { get; set; }
    public string? ReminderScreen { get; set; }

    // Width of the left navigation sidebar in device-independent pixels (drag its edge to resize).
    public double SidebarWidth { get; set; } = DefaultSidebarWidth;

    public const double DefaultSidebarWidth = 252;
    public const double MinSidebarWidth = 200;
    public const double MaxSidebarWidth = 520;

    // Location
    public LocationMode LocationMode { get; set; } = LocationMode.Automatic;
    public long? ActiveLocationId { get; set; }
    public bool RefreshLocationDaily { get; set; } = true;

    // Calculation
    public string CalculationMethodId { get; set; } = CalculationMethodCatalog.DefaultId;
    public AsrMadhab AsrMadhab { get; set; } = AsrMadhab.Shafii;
    public HighLatitudeRule HighLatitudeRule { get; set; } = HighLatitudeRule.MiddleOfTheNight;
    public double? CustomFajrAngle { get; set; }
    public double? CustomIshaAngle { get; set; }
    public int? CustomIshaIntervalMinutes { get; set; }
    public int FajrAdjustmentMinutes { get; set; }
    public int SunriseAdjustmentMinutes { get; set; }
    public int DhuhrAdjustmentMinutes { get; set; }
    public int? JumuahAdjustmentMinutes { get; set; }
    public int HijriAdjustmentDays { get; set; }
    public int RamadanReminderMinutes { get; set; }
    public int AsrAdjustmentMinutes { get; set; }
    public int MaghribAdjustmentMinutes { get; set; }
    public int IshaAdjustmentMinutes { get; set; }
    public FixedPrayerTimes FixedTimes { get; set; } = new();

    // Reminders
    public bool RemindersEnabled { get; set; } = true;
    public bool RemindersPaused { get; set; }
    public int ReminderIntervalMinutes { get; set; } = 2;
    public bool PersistentPopup { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = true;
    public bool AllowDismiss { get; set; } = true;

    // Show a short authentic hadith about the prayer in each reminder.
    public bool ShowHadith { get; set; } = true;

    // Ids (their sources) of ahadith the user switched off in Settings.
    public List<string> DisabledHadith { get; set; } = new();
    public bool RemindAfterDismiss { get; set; } = true;
    public int PopupDurationSeconds { get; set; }
    public PopupPosition PopupPosition { get; set; } = PopupPosition.Center;
    public bool SoundEnabled { get; set; } = true;
    public string? CustomSoundPath { get; set; }
    public int SoundVolume { get; set; } = 70;
    public int SnoozeMinutes { get; set; } = 10;
    /// <summary>Seconds the "Not yet" button must be held down. 0 means a normal click.</summary>
    public int NotYetHoldSeconds { get; set; } = 5;
    /// <summary>Seconds the "Remind me later" button must be held down. 0 means a normal click.</summary>
    public int SnoozeHoldSeconds { get; set; } = 10;
    public bool QuietHoursEnabled { get; set; }
    public int QuietStartMinutes { get; set; } = 22 * 60 + 30;
    public int QuietEndMinutes { get; set; } = 5 * 60;
    public bool[] PrayerRemindersEnabled { get; set; } = { true, true, true, true, true };

    // Data
    public bool AutoBackupEnabled { get; set; } = true;
    public int AutoBackupEveryDays { get; set; } = 1;
    public int BackupRetention { get; set; } = 14;

    public static AppSettings CreateDefault() => new();

    public bool IsReminderEnabled(Prayer prayer)
    {
        if (!prayer.IsObligatory())
        {
            return false;
        }

        var index = (int)prayer;
        return PrayerRemindersEnabled is { Length: 5 } values
               && index >= 0 && index < values.Length
               && values[index];
    }

    public void SetReminderEnabled(Prayer prayer, bool enabled)
    {
        if (!prayer.IsObligatory())
        {
            return;
        }

        if (PrayerRemindersEnabled is not { Length: 5 })
        {
            PrayerRemindersEnabled = new[] { true, true, true, true, true };
        }

        PrayerRemindersEnabled[(int)prayer] = enabled;
    }

    public CalculationOptions ToCalculationOptions() => new()
    {
        MethodId = CalculationMethodId,
        Madhab = AsrMadhab,
        HighLatitudeRule = HighLatitudeRule,
        CustomFajrAngle = CustomFajrAngle,
        CustomIshaAngle = CustomIshaAngle,
        CustomIshaIntervalMinutes = CustomIshaIntervalMinutes,
        FajrAdjustmentMinutes = FajrAdjustmentMinutes,
        SunriseAdjustmentMinutes = SunriseAdjustmentMinutes,
        DhuhrAdjustmentMinutes = DhuhrAdjustmentMinutes,
        JumuahAdjustmentMinutes = JumuahAdjustmentMinutes,
        AsrAdjustmentMinutes = AsrAdjustmentMinutes,
        MaghribAdjustmentMinutes = MaghribAdjustmentMinutes,
        IshaAdjustmentMinutes = IshaAdjustmentMinutes,
        FixedTimes = FixedTimes
    };

    public Reminders.ReminderPolicy ToReminderPolicy() => new()
    {
        Enabled = RemindersEnabled && !RemindersPaused,
        IntervalMinutes = ReminderIntervalMinutes,
        SnoozeMinutes = SnoozeMinutes,
        QuietHoursEnabled = QuietHoursEnabled,
        QuietStartMinuteOfDay = QuietStartMinutes,
        QuietEndMinuteOfDay = QuietEndMinutes,
        PrayerEnabled = PrayerRemindersEnabled is { Length: 5 }
            ? (bool[])PrayerRemindersEnabled.Clone()
            : new[] { true, true, true, true, true },
        PersistentPopup = PersistentPopup,
        ContinueAfterDismiss = RemindAfterDismiss
    };

    public AppSettings Clone()
    {
        var clone = (AppSettings)MemberwiseClone();
        clone.DisabledHadith = new List<string>(DisabledHadith ?? new List<string>());
        clone.PrayerRemindersEnabled = PrayerRemindersEnabled is { Length: 5 }
            ? (bool[])PrayerRemindersEnabled.Clone()
            : new[] { true, true, true, true, true };
        return clone;
    }

    /// <summary>Clamps values that can be entered manually. Called on load and save.</summary>
    public void Normalize()
    {
        ReminderIntervalMinutes = Math.Clamp(ReminderIntervalMinutes, 1, 720);
        SnoozeMinutes = Math.Clamp(SnoozeMinutes, 1, 720);
        NotYetHoldSeconds = Math.Clamp(NotYetHoldSeconds, 0, 60);
        SnoozeHoldSeconds = Math.Clamp(SnoozeHoldSeconds, 0, 60);
        PopupDurationSeconds = Math.Clamp(PopupDurationSeconds, 0, 3600);
        SoundVolume = Math.Clamp(SoundVolume, 0, 100);
        QuietStartMinutes = Math.Clamp(QuietStartMinutes, 0, 1439);
        QuietEndMinutes = Math.Clamp(QuietEndMinutes, 0, 1439);
        BackupRetention = Math.Clamp(BackupRetention, 1, 365);
        AutoBackupEveryDays = Math.Clamp(AutoBackupEveryDays, 1, 365);

        FajrAdjustmentMinutes = Math.Clamp(FajrAdjustmentMinutes, -120, 120);
        SunriseAdjustmentMinutes = Math.Clamp(SunriseAdjustmentMinutes, -120, 120);
        DhuhrAdjustmentMinutes = Math.Clamp(DhuhrAdjustmentMinutes, -120, 120);
        if (JumuahAdjustmentMinutes is { } jumuah) JumuahAdjustmentMinutes = Math.Clamp(jumuah, -120, 120);
        HijriAdjustmentDays = Math.Clamp(HijriAdjustmentDays, -2, 2);
        RamadanReminderMinutes = Math.Clamp(RamadanReminderMinutes, 0, 60);
        AsrAdjustmentMinutes = Math.Clamp(AsrAdjustmentMinutes, -120, 120);
        MaghribAdjustmentMinutes = Math.Clamp(MaghribAdjustmentMinutes, -120, 120);
        IshaAdjustmentMinutes = Math.Clamp(IshaAdjustmentMinutes, -120, 120);
        FixedTimes ??= new();

        if (CustomFajrAngle is < 0 or > 30) CustomFajrAngle = null;
        if (CustomIshaAngle is < 0 or > 30) CustomIshaAngle = null;
        if (CustomIshaIntervalMinutes is < 1 or > 240) CustomIshaIntervalMinutes = null;

        if (!CalculationMethodCatalog.IsKnown(CalculationMethodId))
        {
            CalculationMethodId = CalculationMethodCatalog.DefaultId;
        }

        DisabledHadith = DisabledHadith is null
            ? new List<string>()
            : DisabledHadith.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        SidebarWidth = double.IsFinite(SidebarWidth)
            ? Math.Clamp(SidebarWidth, MinSidebarWidth, MaxSidebarWidth)
            : DefaultSidebarWidth;
        AppWindowScreen = NormalizeScreen(AppWindowScreen);
        ReminderScreen = NormalizeScreen(ReminderScreen);

        if (PrayerRemindersEnabled is not { Length: 5 })
        {
            PrayerRemindersEnabled = new[] { true, true, true, true, true };
        }

        if (!Enum.IsDefined(Theme)) Theme = ThemeMode.System;
        if (UpdateMode is { } mode && !Enum.IsDefined(mode)) UpdateMode = null;
        if (!Enum.IsDefined(ClockFormat)) ClockFormat = ClockFormat.TwelveHour;
        if (!Enum.IsDefined(AsrMadhab)) AsrMadhab = AsrMadhab.Shafii;
        if (!Enum.IsDefined(HighLatitudeRule)) HighLatitudeRule = HighLatitudeRule.MiddleOfTheNight;
        if (!Enum.IsDefined(LocationMode)) LocationMode = LocationMode.Automatic;
        if (!Enum.IsDefined(PopupPosition)) PopupPosition = PopupPosition.Center;
    }

    private static string? NormalizeScreen(string? deviceName)
        => string.IsNullOrWhiteSpace(deviceName) ? null : deviceName.Trim();
}
