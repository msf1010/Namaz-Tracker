using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.App.Views.Dialogs;
using Namaz.Core.Calculation;
using Namaz.Core.Domain;
using Namaz.Core.Scheduling;
using Namaz.Core.Settings;
using Namaz.Core.Time;
using Namaz.Data;

namespace Namaz.App.Views.Pages;

public partial class SettingsView : UserControl, IPageView
{
    private static readonly string[] AdjustmentKeys = { "fajr", "sunrise", "dhuhr", "jumuah", "asr", "maghrib", "isha" };
    private static readonly string[] HighLatitudeLabels =
    {
        "Middle of the night",
        "One seventh of the night",
        "Twilight angle"
    };

    private static readonly string[] PositionLabels =
    {
        "Center of the screen",
        "Top right",
        "Bottom right",
        "Bottom left"
    };

    private readonly AppServices _services;
    private readonly ShellWindow _shell;
    private readonly Dictionary<string, TextBox> _adjustments = new();
    private readonly Dictionary<string, TextBox> _fixedTimes = new();
    private IReadOnlyList<ScreenOption> _screenChoices = Array.Empty<ScreenOption>();
    private string? _customSoundPath;
    private bool _loading;
    private bool _ready;
    private DispatcherTimer? _statusTimer;
    private ReminderPopup? _testPopup;

    public SettingsView(AppServices services, ShellWindow shell)
    {
        _services = services;
        _shell = shell;
        InitializeComponent();

        MethodBox.ItemsSource = CalculationMethodCatalog.All;
        MethodBox.DisplayMemberPath = nameof(CalculationMethodDefinition.Name);
        MethodBox.SelectedValuePath = nameof(CalculationMethodDefinition.Id);

        HighLatitudeBox.ItemsSource = HighLatitudeLabels;
        PositionBox.ItemsSource = PositionLabels;

        BuildAdjustmentRows();

        _loading = true;
        LoadFromSettings();
        _loading = false;
        _ready = true;

        _services.LocationChanged += (_, _) => UpdateLocationUi();
        _services.Updater.Changed += (_, _) => RefreshUpdateControls();
        _services.SettingsSaved += (_, _) => RefreshUpdateControls();
        _services.StateChanged += (_, _) =>
        {
            if (_ready)
            {
                RefreshDataSummary();
            }
        };

        UpdateLocationUi();
        RefreshUpdateControls();
        RefreshDynamic();
    }

    public void Refresh() => RefreshDynamic();

    private void RefreshUpdateControls()
    {
        var updater = _services.Updater;
        var mode = _services.Settings.UpdateMode;
        UpdateControls.Visibility = updater.IsInstalled ? Visibility.Visible : Visibility.Collapsed;
        UpdateModeBox.SelectedIndex = mode switch
        {
            AppUpdateMode.Automatic => 1,
            AppUpdateMode.Manual => 2,
            _ => 0
        };
        UpdateStatusText.Text = !updater.IsInstalled ? "In-app updates are available when Namaz is installed with the Windows setup."
            : mode is null ? "Choose how you want Namaz to handle updates." : updater.Status;
        CheckUpdatesButton.IsEnabled = mode is not null && !updater.IsBusy;
        InstallUpdateButton.Visibility = mode == AppUpdateMode.Manual && updater.AvailableVersion is not null
            ? Visibility.Visible : Visibility.Collapsed;
        InstallUpdateButton.IsEnabled = !updater.IsBusy;
    }

    private async void UpdateMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || UpdateModeBox.SelectedIndex is not (1 or 2)) return;

        var mode = UpdateModeBox.SelectedIndex == 1 ? AppUpdateMode.Automatic : AppUpdateMode.Manual;
        if (_services.Settings.UpdateMode == mode) return;

        var settings = _services.Settings.Clone();
        settings.UpdateMode = mode;
        _services.SaveSettings(settings, applySchedule: false);
        await _services.Updater.CheckAsync(() => _services.Settings.UpdateMode);
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
        => await _services.Updater.CheckAsync(() => _services.Settings.UpdateMode);

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
        => await ((App)Application.Current).InstallUpdateAsync();

    private bool _syncingTabs;

    private FrameworkElement SectionFor(string section) => section switch
    {
        "location" => LocationSection,
        "calculation" => CalculationSection,
        "reminders" => RemindersSection,
        "data" => DataSection,
        "about" => AboutSection,
        _ => GeneralSection
    };

    public void ScrollToSection(string section)
    {
        var target = SectionFor(section);
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (target is null || !target.IsLoaded)
            {
                return;
            }

            // Put the section's top edge at the top of the page.
            var top = target.TransformToAncestor(RootPanel).Transform(new Point(0, 0)).Y;
            SettingsScroller.ScrollToVerticalOffset(top);
        }));
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        // Ignore the tab changes made by following the scroll position.
        if (_ready && !_syncingTabs && sender is RadioButton { Tag: string section })
        {
            ScrollToSection(section);
        }
    }

    /// <summary>Highlights the tab of the section currently at the top of the page.</summary>
    private void SettingsScroller_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!_ready || e.VerticalChange == 0)
        {
            return;
        }

        var offset = SettingsScroller.VerticalOffset + 24;
        var atBottom = SettingsScroller.VerticalOffset >= SettingsScroller.ScrollableHeight - 2;
        string current = "general";
        foreach (var tab in SettingsTabs.Children.OfType<RadioButton>())
        {
            var key = (string)tab.Tag;
            var top = SectionFor(key).TransformToAncestor(RootPanel).Transform(new Point(0, 0)).Y;
            if (top <= offset)
            {
                current = key;
            }
        }

        // The last sections are shorter than the page, so reaching the bottom selects the last tab.
        if (atBottom && SettingsScroller.ScrollableHeight > 0)
        {
            current = "about";
        }

        var match = SettingsTabs.Children.OfType<RadioButton>().First(tab => (string)tab.Tag == current);
        if (match.IsChecked != true)
        {
            _syncingTabs = true;
            match.IsChecked = true;
            _syncingTabs = false;
        }
    }

    // ---------- Loading ----------

    private void LoadFromSettings()
    {
        var settings = _services.Settings;

        ThemeSystem.IsChecked = settings.Theme == ThemeMode.System;
        ThemeLight.IsChecked = settings.Theme == ThemeMode.Light;
        ThemeDark.IsChecked = settings.Theme == ThemeMode.Dark;

        Clock12.IsChecked = settings.ClockFormat == ClockFormat.TwelveHour;
        Clock24.IsChecked = settings.ClockFormat == ClockFormat.TwentyFourHour;

        StartWithWindowsToggle.IsChecked = settings.StartWithWindows;
        StartMinimizedToggle.IsChecked = settings.StartMinimized;
        CloseToTrayToggle.IsChecked = settings.CloseToTray;
        AutoRestartToggle.IsChecked = settings.AutoRestartWatchdog;
        ShowSunriseToggle.IsChecked = settings.ShowSunrise;

        MethodBox.SelectedValue = settings.CalculationMethodId;
        if (MethodBox.SelectedIndex < 0)
        {
            MethodBox.SelectedIndex = 0;
        }

        MadhabShafii.IsChecked = settings.AsrMadhab == AsrMadhab.Shafii;
        MadhabHanafi.IsChecked = settings.AsrMadhab == AsrMadhab.Hanafi;
        HighLatitudeBox.SelectedIndex = (int)settings.HighLatitudeRule;

        _adjustments["fajr"].Text = settings.FajrAdjustmentMinutes.ToString(CultureInfo.InvariantCulture);
        _adjustments["sunrise"].Text = settings.SunriseAdjustmentMinutes.ToString(CultureInfo.InvariantCulture);
        _adjustments["dhuhr"].Text = settings.DhuhrAdjustmentMinutes.ToString(CultureInfo.InvariantCulture);
        _adjustments["jumuah"].Text = settings.JumuahAdjustmentMinutes?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        _adjustments["asr"].Text = settings.AsrAdjustmentMinutes.ToString(CultureInfo.InvariantCulture);
        _adjustments["maghrib"].Text = settings.MaghribAdjustmentMinutes.ToString(CultureInfo.InvariantCulture);
        _adjustments["isha"].Text = settings.IshaAdjustmentMinutes.ToString(CultureInfo.InvariantCulture);
        SetFixedTime("Fajr", settings.FixedTimes.Fajr);
        SetFixedTime("Dhuhr", settings.FixedTimes.Dhuhr);
        SetFixedTime("Jumuah", settings.FixedTimes.Jumuah);
        SetFixedTime("Asr", settings.FixedTimes.Asr);
        SetFixedTime("Maghrib", settings.FixedTimes.Maghrib);
        SetFixedTime("Isha", settings.FixedTimes.Isha);

        CustomFajrBox.Text = settings.CustomFajrAngle?.ToString("0.#", CultureInfo.InvariantCulture) ?? string.Empty;
        CustomIshaBox.Text = settings.CustomIshaAngle?.ToString("0.#", CultureInfo.InvariantCulture) ?? string.Empty;
        CustomIntervalBox.Text = settings.CustomIshaIntervalMinutes?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

        RemindersEnabledToggle.IsChecked = settings.RemindersEnabled;
        PauseToggle.IsChecked = settings.RemindersPaused;
        IntervalBox.Text = settings.ReminderIntervalMinutes.ToString(CultureInfo.InvariantCulture);
        SnoozeBox.Text = settings.SnoozeMinutes.ToString(CultureInfo.InvariantCulture);
        NotYetHoldBox.Text = settings.NotYetHoldSeconds.ToString(CultureInfo.InvariantCulture);
        SnoozeHoldBox.Text = settings.SnoozeHoldSeconds.ToString(CultureInfo.InvariantCulture);

        RemindFajr.IsChecked = settings.IsReminderEnabled(Prayer.Fajr);
        RemindDhuhr.IsChecked = settings.IsReminderEnabled(Prayer.Dhuhr);
        RemindAsr.IsChecked = settings.IsReminderEnabled(Prayer.Asr);
        RemindMaghrib.IsChecked = settings.IsReminderEnabled(Prayer.Maghrib);
        RemindIsha.IsChecked = settings.IsReminderEnabled(Prayer.Isha);

        QuietEnabledToggle.IsChecked = settings.QuietHoursEnabled;
        QuietStartBox.Text = FormatMinutes(settings.QuietStartMinutes);
        QuietEndBox.Text = FormatMinutes(settings.QuietEndMinutes);

        PositionBox.SelectedIndex = (int)settings.PopupPosition;
        DurationBox.Text = settings.PopupDurationSeconds.ToString(CultureInfo.InvariantCulture);
        PersistentToggle.IsChecked = settings.PersistentPopup;
        TopmostToggle.IsChecked = settings.AlwaysOnTop;
        AllowDismissToggle.IsChecked = settings.AllowDismiss;
        ShowHadithToggle.IsChecked = settings.ShowHadith;
        BuildHadithList(settings.DisabledHadith);
        RemindAfterDismissToggle.IsChecked = settings.RemindAfterDismiss;

        SoundEnabledToggle.IsChecked = settings.SoundEnabled;
        VolumeSlider.Value = settings.SoundVolume;
        _customSoundPath = settings.CustomSoundPath;
        UpdateVolumeText();
        UpdateSoundPathText();

        AutoBackupToggle.IsChecked = settings.AutoBackupEnabled;
        BackupEveryBox.Text = settings.AutoBackupEveryDays.ToString(CultureInfo.InvariantCulture);
        RetentionBox.Text = settings.BackupRetention.ToString(CultureInfo.InvariantCulture);

        RefreshLocationToggle.IsChecked = settings.RefreshLocationDaily;

        SyncScreenChoices(resetSelection: true);

        UpdateMethodDescription();
        UpdateCustomPanel();
        UpdatePreview();
        ClearDirty();
    }

    private void SyncScreenChoices(bool resetSelection)
    {
        DisplaysPanel.Visibility = ScreenTargets.MultipleDisplays ? Visibility.Visible : Visibility.Collapsed;
        if (!ScreenTargets.MultipleDisplays)
        {
            return;
        }

        var options = ScreenTargets.Options();
        if (!_screenChoices.SequenceEqual(options))
        {
            _screenChoices = options;
            WindowScreenBox.ItemsSource = options;
            ReminderScreenBox.ItemsSource = options;
            resetSelection = true;
        }

        if (resetSelection)
        {
            WindowScreenBox.SelectedValue = ScreenTargets.KeyOf(ScreenTargets.Resolve(_services.Settings.AppWindowScreen));
            ReminderScreenBox.SelectedValue = ScreenTargets.KeyOf(ScreenTargets.Resolve(_services.Settings.ReminderScreen));
            return;
        }

        if (WindowScreenBox.SelectedIndex < 0)
        {
            WindowScreenBox.SelectedValue = ScreenTargets.PrimaryKey;
        }

        if (ReminderScreenBox.SelectedIndex < 0)
        {
            ReminderScreenBox.SelectedValue = ScreenTargets.PrimaryKey;
        }
    }

    // ---------- Saving ----------

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateForm(out var error))
        {
            MessageDialog.Show(Window.GetWindow(this), "Check your settings", error, "OK");
            return;
        }

        var settings = _services.Settings.Clone();
        ApplyForm(settings);
        _services.SaveSettings(settings);

        _loading = true;
        LoadFromSettings();
        _loading = false;

        ShowStatus("Saved");
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        _loading = true;
        LoadFromSettings();
        _loading = false;
        ShowStatus("Changes discarded");
    }

    private bool ValidateForm(out string error)
    {
        error = string.Empty;

        if (!TryInt(IntervalBox, 1, 720, out _, out _))
        {
            error = "Repeat interval must be a whole number between 1 and 720 minutes.";
            return false;
        }

        if (!TryInt(SnoozeBox, 1, 720, out _, out _))
        {
            error = "Snooze length must be a whole number between 1 and 720 minutes.";
            return false;
        }

        if (!TryInt(NotYetHoldBox, 0, 60, out _, out _))
        {
            error = "Not yet hold time must be a whole number between 0 and 60 seconds.";
            return false;
        }

        if (!TryInt(SnoozeHoldBox, 0, 60, out _, out _))
        {
            error = "Remind me later hold time must be a whole number between 0 and 60 seconds.";
            return false;
        }

        if (!TryInt(DurationBox, 0, 3600, out _, out _))
        {
            error = "Auto-close must be between 0 and 3600 seconds.";
            return false;
        }

        if (!TryInt(BackupEveryBox, 1, 365, out _, out _))
        {
            error = "Backups must run every 1 to 365 days.";
            return false;
        }

        if (!TryInt(RetentionBox, 1, 365, out _, out _))
        {
            error = "Keep between 1 and 365 backups.";
            return false;
        }

        foreach (var key in AdjustmentKeys)
        {
            if (key == "jumuah" && string.IsNullOrWhiteSpace(_adjustments[key].Text))
            {
                continue;
            }

            if (!int.TryParse(_adjustments[key].Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                || value is < -120 or > 120)
            {
                error = $"The {key} adjustment must be a whole number between -120 and 120 minutes.";
                return false;
            }
        }

        foreach (var (name, box) in _fixedTimes)
        {
            if (!string.IsNullOrWhiteSpace(box.Text) && ReadFixedTime(name) is null)
            {
                error = $"Enter {name} as a 24-hour time, such as 13:30, or leave it blank.";
                return false;
            }
        }

        if (!TryParseClock(QuietStartBox.Text, out _) || !TryParseClock(QuietEndBox.Text, out _))
        {
            error = "Quiet hours must use the 24-hour HH:mm format, for example 22:30.";
            return false;
        }

        if (string.Equals(MethodBox.SelectedValue as string, "CUSTOM", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(CustomFajrBox.Text)
                && (!double.TryParse(CustomFajrBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fajr)
                    || fajr is < 0 or > 30))
            {
                error = "The custom Fajr angle must be between 0° and 30°.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(CustomIshaBox.Text)
                && (!double.TryParse(CustomIshaBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var isha)
                    || isha is < 0 or > 30))
            {
                error = "The custom Isha angle must be between 0° and 30°.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(CustomIntervalBox.Text)
                && (!int.TryParse(CustomIntervalBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval)
                    || interval is < 1 or > 240))
            {
                error = "The custom Isha interval must be between 1 and 240 minutes.";
                return false;
            }
        }

        return true;
    }

    private void ApplyForm(AppSettings settings)
    {
        settings.Theme = ThemeDark.IsChecked == true
            ? ThemeMode.Dark
            : ThemeLight.IsChecked == true
                ? ThemeMode.Light
                : ThemeMode.System;
        settings.ClockFormat = Clock24.IsChecked == true ? ClockFormat.TwentyFourHour : ClockFormat.TwelveHour;
        settings.StartWithWindows = StartWithWindowsToggle.IsChecked == true;
        settings.StartMinimized = StartMinimizedToggle.IsChecked == true;
        settings.CloseToTray = CloseToTrayToggle.IsChecked == true;
        settings.AutoRestartWatchdog = AutoRestartToggle.IsChecked == true;
        settings.ShowSunrise = ShowSunriseToggle.IsChecked == true;
        settings.RefreshLocationDaily = RefreshLocationToggle.IsChecked == true;

        if (DisplaysPanel.Visibility == Visibility.Visible)
        {
            settings.AppWindowScreen = WindowScreenBox.SelectedValue as string;
            settings.ReminderScreen = ReminderScreenBox.SelectedValue as string;
        }

        settings.CalculationMethodId = MethodBox.SelectedValue as string ?? CalculationMethodCatalog.DefaultId;
        settings.AsrMadhab = MadhabHanafi.IsChecked == true ? AsrMadhab.Hanafi : AsrMadhab.Shafii;
        settings.HighLatitudeRule = HighLatitudeBox.SelectedIndex switch
        {
            1 => HighLatitudeRule.SeventhOfTheNight,
            2 => HighLatitudeRule.TwilightAngle,
            _ => HighLatitudeRule.MiddleOfTheNight
        };

        settings.FajrAdjustmentMinutes = ReadInt(_adjustments["fajr"], settings.FajrAdjustmentMinutes);
        settings.SunriseAdjustmentMinutes = ReadInt(_adjustments["sunrise"], settings.SunriseAdjustmentMinutes);
        settings.DhuhrAdjustmentMinutes = ReadInt(_adjustments["dhuhr"], settings.DhuhrAdjustmentMinutes);
        settings.JumuahAdjustmentMinutes = int.TryParse(_adjustments["jumuah"].Text, out var jumuah) ? jumuah : null;
        settings.AsrAdjustmentMinutes = ReadInt(_adjustments["asr"], settings.AsrAdjustmentMinutes);
        settings.MaghribAdjustmentMinutes = ReadInt(_adjustments["maghrib"], settings.MaghribAdjustmentMinutes);
        settings.IshaAdjustmentMinutes = ReadInt(_adjustments["isha"], settings.IshaAdjustmentMinutes);
        settings.FixedTimes = new FixedPrayerTimes
        {
            Fajr = ReadFixedTime("Fajr"), Dhuhr = ReadFixedTime("Dhuhr"), Jumuah = ReadFixedTime("Jumuah"),
            Asr = ReadFixedTime("Asr"), Maghrib = ReadFixedTime("Maghrib"), Isha = ReadFixedTime("Isha")
        };

        settings.CustomFajrAngle = ReadDoubleOrNull(CustomFajrBox.Text);
        settings.CustomIshaAngle = ReadDoubleOrNull(CustomIshaBox.Text);
        settings.CustomIshaIntervalMinutes = ReadIntOrNull(CustomIntervalBox.Text);

        settings.RemindersEnabled = RemindersEnabledToggle.IsChecked == true;
        settings.RemindersPaused = PauseToggle.IsChecked == true;
        settings.ReminderIntervalMinutes = ReadInt(IntervalBox, settings.ReminderIntervalMinutes);
        settings.SnoozeMinutes = ReadInt(SnoozeBox, settings.SnoozeMinutes);
        settings.NotYetHoldSeconds = ReadInt(NotYetHoldBox, settings.NotYetHoldSeconds);
        settings.SnoozeHoldSeconds = ReadInt(SnoozeHoldBox, settings.SnoozeHoldSeconds);

        settings.SetReminderEnabled(Prayer.Fajr, RemindFajr.IsChecked == true);
        settings.SetReminderEnabled(Prayer.Dhuhr, RemindDhuhr.IsChecked == true);
        settings.SetReminderEnabled(Prayer.Asr, RemindAsr.IsChecked == true);
        settings.SetReminderEnabled(Prayer.Maghrib, RemindMaghrib.IsChecked == true);
        settings.SetReminderEnabled(Prayer.Isha, RemindIsha.IsChecked == true);

        settings.QuietHoursEnabled = QuietEnabledToggle.IsChecked == true;
        if (TryParseClock(QuietStartBox.Text, out var quietStart))
        {
            settings.QuietStartMinutes = quietStart;
        }

        if (TryParseClock(QuietEndBox.Text, out var quietEnd))
        {
            settings.QuietEndMinutes = quietEnd;
        }

        settings.PopupPosition = PositionBox.SelectedIndex switch
        {
            1 => PopupPosition.TopRight,
            2 => PopupPosition.BottomRight,
            3 => PopupPosition.BottomLeft,
            _ => PopupPosition.Center
        };
        settings.PopupDurationSeconds = ReadInt(DurationBox, settings.PopupDurationSeconds);
        settings.PersistentPopup = PersistentToggle.IsChecked == true;
        settings.AlwaysOnTop = TopmostToggle.IsChecked == true;
        settings.AllowDismiss = AllowDismissToggle.IsChecked == true;
        settings.ShowHadith = ShowHadithToggle.IsChecked == true;
        settings.DisabledHadith = HadithListStack.Children.OfType<CheckBox>()
            .Where(box => box.IsChecked != true)
            .Select(box => (string)box.Tag)
            .ToList();
        settings.RemindAfterDismiss = RemindAfterDismissToggle.IsChecked == true;

        settings.SoundEnabled = SoundEnabledToggle.IsChecked == true;
        settings.SoundVolume = (int)Math.Round(VolumeSlider.Value);
        settings.CustomSoundPath = string.IsNullOrWhiteSpace(_customSoundPath) ? null : _customSoundPath;

        settings.AutoBackupEnabled = AutoBackupToggle.IsChecked == true;
        settings.AutoBackupEveryDays = ReadInt(BackupEveryBox, settings.AutoBackupEveryDays);
        settings.BackupRetention = ReadInt(RetentionBox, settings.BackupRetention);
    }

    // ---------- Dirty state ----------

    // ---------- Hadith list ----------

    private void BuildHadithList(IReadOnlyCollection<string> disabled)
    {
        HadithListStack.Children.Clear();
        foreach (var (group, hadith) in HadithLibrary.Catalog)
        {
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
            text.Inlines.Add(new System.Windows.Documents.Run(group.ToUpperInvariant() + "  ")
            {
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (System.Windows.Media.Brush)FindResource("Accent")
            });
            text.Inlines.Add(new System.Windows.Documents.Run(hadith.Text));
            text.Inlines.Add(new System.Windows.Documents.Run("  — " + hadith.Source
                + (hadith.Grade is null ? string.Empty : " · " + hadith.Grade))
            {
                FontSize = 11.5,
                Foreground = (System.Windows.Media.Brush)FindResource("TextTertiary")
            });

            var box = new CheckBox
            {
                Content = text,
                Tag = hadith.Source,
                IsChecked = !disabled.Contains(hadith.Source),
                Margin = new Thickness(0, 0, 0, 10)
            };
            box.Checked += Control_Changed;
            box.Unchecked += Control_Changed;
            HadithListStack.Children.Add(box);
        }

        UpdateHadithButton();
    }

    private void UpdateHadithButton()
    {
        var boxes = HadithListStack.Children.OfType<CheckBox>().ToList();
        var shown = boxes.Count(box => box.IsChecked == true);
        HadithListButton.Content = $"Choose ahadees ({shown} of {boxes.Count} shown)";
    }

    private void HadithList_Click(object sender, RoutedEventArgs e)
        => HadithListPanel.Visibility = HadithListPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;

    private void HadithAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var box in HadithListStack.Children.OfType<CheckBox>())
        {
            box.IsChecked = true;
        }
    }

    private void Control_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            UpdateHadithButton();
        }

        if (_loading)
        {
            return;
        }

        MarkDirty();
        UpdateVolumeText();
        UpdatePreview();
    }

    private void Method_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        UpdateMethodDescription();
        UpdateCustomPanel();
        UpdatePreview();
        MarkDirty();
    }

    private void MarkDirty()
    {
        if (!_ready)
        {
            return;
        }

        DirtyText.Text = "Unsaved changes";
        DirtyText.Foreground = (System.Windows.Media.Brush)FindResource("Warning");
        DiscardButton.Visibility = Visibility.Visible;
        _statusTimer?.Stop();
    }

    private void ClearDirty()
    {
        DirtyText.Text = string.Empty;
        DiscardButton.Visibility = Visibility.Collapsed;
    }

    private void ShowStatus(string message)
    {
        ClearDirty();
        DirtyText.Text = message;
        DirtyText.Foreground = (System.Windows.Media.Brush)FindResource("Success");
        _statusTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _statusTimer.Tick -= StatusTimer_Tick;
        _statusTimer.Tick += StatusTimer_Tick;
        _statusTimer.Start();
    }

    private void StatusTimer_Tick(object? sender, EventArgs e)
    {
        _statusTimer?.Stop();
        ClearDirty();
    }

    // ---------- Calculation preview ----------

    private void BuildAdjustmentRows()
    {
        foreach (var (key, label) in new[]
                 {
                     ("fajr", "Fajr"), ("sunrise", "Sunrise"), ("dhuhr", "Dhuhr"), ("jumuah", "Jumuah (Friday)"),
                     ("asr", "Asr"), ("maghrib", "Maghrib"), ("isha", "Isha")
                 })
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            grid.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (System.Windows.Media.Brush)FindResource("TextSecondary")
            });

            var minus = new Button
            {
                Content = "−",
                Style = (Style)FindResource("GhostButton"),
                Width = 32,
                Height = 28,
                Padding = new Thickness(0),
                FontSize = 15
            };
            Grid.SetColumn(minus, 1);

            var box = new TextBox
            {
                Width = 58,
                TextAlignment = TextAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 6, 0)
            };
            box.TextChanged += Control_Changed;
            _adjustments[key] = box;
            if (key == "jumuah")
            {
                box.ToolTip = "Leave blank to use the Dhuhr adjustment on Friday.";
            }
            Grid.SetColumn(box, 2);

            var plus = new Button
            {
                Content = "+",
                Style = (Style)FindResource("GhostButton"),
                Width = 32,
                Height = 28,
                Padding = new Thickness(0),
                FontSize = 15
            };
            Grid.SetColumn(plus, 3);

            minus.Click += (_, _) => AdjustValue(box, -1);
            plus.Click += (_, _) => AdjustValue(box, 1);

            grid.Children.Add(minus);
            grid.Children.Add(box);
            grid.Children.Add(plus);
            AdjustmentsPanel.Children.Add(grid);
        }

        foreach (var name in new[] { "Fajr", "Dhuhr", "Jumuah", "Asr", "Maghrib", "Isha" })
        {
            var field = new StackPanel { Width = 94, Margin = new Thickness(0, 0, 12, 10) };
            var box = new TextBox { MaxLength = 5, ToolTip = "24-hour time (HH:mm)" };
            System.Windows.Automation.AutomationProperties.SetName(box, $"Fixed {name} time");
            box.TextChanged += Control_Changed;
            _fixedTimes[name] = box;
            field.Children.Add(new TextBlock { Text = name, Style = (Style)FindResource("Caption") });
            field.Children.Add(box);
            FixedTimesPanel.Children.Add(field);
        }
    }

    private void SetFixedTime(string name, TimeOnly? time)
        => _fixedTimes[name].Text = time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;

    private TimeOnly? ReadFixedTime(string name)
        => TimeOnly.TryParseExact(_fixedTimes[name].Text.Trim(), new[] { "H:mm", "HH:mm" },
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    private void AdjustValue(TextBox box, int delta)
    {
        var current = ReadInt(box, 0);
        box.Text = Math.Clamp(current + delta, -120, 120).ToString(CultureInfo.InvariantCulture);
    }

    private void UpdateMethodDescription()
    {
        var definition = CalculationMethodCatalog.Get(MethodBox.SelectedValue as string);
        MethodDescription.Text = definition.Description;
    }

    private void UpdateCustomPanel()
    {
        CustomPanel.Visibility = string.Equals(MethodBox.SelectedValue as string, "CUSTOM", StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdatePreview()
    {
        if (PreviewText is null)
        {
            return;
        }

        if (_services.Location is null)
        {
            PreviewText.Text = "Set a location to preview prayer times.";
            return;
        }

        var settings = _services.Settings.Clone();
        ApplyForm(settings);
        settings.Normalize();

        var times = PrayerCalendar.CalculateDay(_services.Schedule.TodayDate, _services.Location, settings);
        var format = Clock24.IsChecked == true ? ClockFormat.TwentyFourHour : ClockFormat.TwelveHour;
        PreviewText.Text =
            $"Fajr {PrayerScheduleService.FormatTime(times.Fajr, format)} · " +
            $"Sunrise {PrayerScheduleService.FormatTime(times.Sunrise, format)} · " +
            $"Dhuhr {PrayerScheduleService.FormatTime(times.Dhuhr, format)} · " +
            $"Asr {PrayerScheduleService.FormatTime(times.Asr, format)} · " +
            $"Maghrib {PrayerScheduleService.FormatTime(times.Maghrib, format)} · " +
            $"Isha {PrayerScheduleService.FormatTime(times.Isha, format)}";
    }

    // ---------- Location ----------

    private void UpdateLocationUi()
    {
        var location = _services.Location;
        CurrentLocationName.Text = location?.DisplayName ?? "No location set";
        CurrentLocationDetail.Text = location is null
            ? "Prayer times cannot be calculated until you choose a city or share your Windows location."
            : $"{location.CoordinatesText} · {location.TimeZoneId} · {SourceLabel(location.Source)}";

        BuildSavedLocations();
        UpdatePreview();
    }

    private void BuildSavedLocations()
    {
        SavedLocationsPanel.Children.Clear();
        var saved = _services.Locations.GetAll();
        if (saved.Count == 0)
        {
            SavedLocationsPanel.Children.Add(new TextBlock
            {
                Text = "No saved locations yet.",
                Style = (Style)FindResource("Caption")
            });
            return;
        }

        foreach (var item in saved)
        {
            var active = _services.Settings.ActiveLocationId == item.Id;
            var border = new Border
            {
                Background = (System.Windows.Media.Brush)FindResource(active ? "AccentSoft" : "SurfaceSunken"),
                BorderBrush = (System.Windows.Media.Brush)FindResource(active ? "AccentSoftBorder" : "Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = item.Title + (active ? " · active" : string.Empty),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold
            });
            info.Children.Add(new TextBlock
            {
                Text = $"{item.Location.DisplayName} · {item.Location.CoordinatesText}",
                Style = (Style)FindResource("Caption"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            grid.Children.Add(info);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!active)
            {
                var use = new Button
                {
                    Content = "Use",
                    Style = (Style)FindResource("GhostButton"),
                    Padding = new Thickness(10, 4, 10, 4),
                    FontSize = 12,
                    Tag = item
                };
                use.Click += UseSavedLocation_Click;
                actions.Children.Add(use);

                var remove = new Button
                {
                    Content = "Remove",
                    Style = (Style)FindResource("GhostButton"),
                    Padding = new Thickness(10, 4, 10, 4),
                    FontSize = 12,
                    Margin = new Thickness(4, 0, 0, 0),
                    Tag = item
                };
                remove.Click += RemoveSavedLocation_Click;
                actions.Children.Add(remove);
            }

            Grid.SetColumn(actions, 1);
            grid.Children.Add(actions);
            border.Child = grid;
            SavedLocationsPanel.Children.Add(border);
        }
    }

    private void UseSavedLocation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: SavedLocation saved })
        {
            _services.ActivateLocation(saved.Location, saved.Label);
            UpdateLocationUi();
            MarkDirty();
        }
    }

    private void RemoveSavedLocation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SavedLocation saved })
        {
            return;
        }

        var window = Window.GetWindow(this);
        if (!MessageDialog.Confirm(window, "Remove saved location",
                $"Remove \"{saved.Title}\" from your saved locations? Prayer history keeps its own copy of the location.",
                "Remove", danger: true))
        {
            return;
        }

        _services.DeleteLocation(saved.Id);
        UpdateLocationUi();
    }

    private void ChangeLocation_Click(object sender, RoutedEventArgs e)
    {
        var dialog = LocationPickerDialog.Create(Window.GetWindow(this));
        if (dialog.ShowDialog() == true && dialog.Result is { } location)
        {
            _services.ActivateLocation(location);
            UpdateLocationUi();
            MarkDirty();
        }
    }

    private async void WindowsLocation_Click(object sender, RoutedEventArgs e) => await DetectWindowsAsync();

    private async Task DetectWindowsAsync()
    {
        var window = Window.GetWindow(this);
        var result = await _services.LocationDetection.DetectWindowsLocationAsync();
        if (!result.Success || result.Location is null)
        {
            MessageDialog.Show(window, "Windows location unavailable",
                result.Error ?? "Windows could not determine your location.", "OK");
            return;
        }

        _services.ActivateLocation(result.Location);
        UpdateLocationUi();
        MarkDirty();
    }

    private async void IpLocation_Click(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        if (!MessageDialog.Confirm(window, "Use approximate IP location?",
                "This sends one request to a public IP lookup service (ipwho.is, with ipapi.co as fallback) " +
                "to estimate your city. The result is approximate and is only used if you accept it.\n\n" +
                "No other part of Namaz makes network requests unless you ask it to.",
                "Continue"))
        {
            return;
        }

        var result = await _services.LocationDetection.DetectIpLocationAsync();
        if (!result.Success || result.Location is null)
        {
            MessageDialog.Show(window, "IP location unavailable",
                result.Error ?? "The lookup did not return a location.", "OK");
            return;
        }

        _services.ActivateLocation(result.Location);
        UpdateLocationUi();
        MarkDirty();
    }

    // ---------- Sound ----------

    private void UpdateVolumeText()
    {
        if (VolumeText is null)
        {
            return;
        }

        VolumeText.Text = $"{(int)Math.Round(VolumeSlider.Value)}%";
    }

    private void UpdateSoundPathText()
    {
        SoundPathText.Text = string.IsNullOrWhiteSpace(_customSoundPath)
            ? "Using the built-in chime."
            : "Custom sound: " + _customSoundPath;
    }

    private void TestReminder_Click(object sender, RoutedEventArgs e)
    {
        if (_testPopup is not null)
        {
            _testPopup.Activate();
            return;
        }

        // Use the values on screen (saved or not) so hold times can be tried before saving.
        var preview = _services.Settings.Clone();
        ApplyForm(preview);
        preview.Normalize();

        var now = _services.Now;
        var location = _services.Location ?? new GeoLocation
        {
            City = "Test",
            Latitude = 0,
            Longitude = 0,
            TimeZoneId = TimeZoneInfo.Local.Id
        };
        var zone = TimeZoneResolver.Resolve(location.TimeZoneId);
        var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

        // A throwaway occurrence: it is never saved and no handler is attached to the popup's
        // ActionChosen event, so choosing a button here changes nothing in the app's data.
        var occurrence = new PrayerOccurrence
        {
            Id = -1,
            LocalDate = localToday,
            Prayer = Prayer.Dhuhr,
            Scheduled = now.AddMinutes(-2),
            Location = location,
            Status = PrayerStatus.Unknown
        };

        var popup = new ReminderPopup(occurrence, preview, 1, now);
        _testPopup = popup;
        TestReminderResult.Text = "Test popup is open…";
        popup.Closed += (_, _) =>
        {
            _testPopup = null;
            TestReminderResult.Text = "Test result: " + popup.Result switch
            {
                ReminderAction.Prayed => "I prayed",
                ReminderAction.NotYet => "Not yet (hold completed)",
                ReminderAction.Snooze => "Remind me later (hold completed)",
                ReminderAction.MarkManually => "Mark manually",
                ReminderAction.Dismiss => "Dismissed / timed out",
                _ => "closed"
            };
        };

        popup.Show();
        popup.PlaceOnScreen();

        try
        {
            SoundService.PlayReminder(preview);
        }
        catch (Exception ex)
        {
            Logger.Warn($"Test reminder sound failed: {ex.Message}");
        }
    }

    private void TestSound_Click(object sender, RoutedEventArgs e)
    {
        var preview = _services.Settings.Clone();
        ApplyForm(preview);
        SoundService.PlayReminder(preview);
    }

    private void ChooseSound_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a reminder sound",
            Filter = "Audio files (*.wav;*.mp3;*.wma;*.m4a)|*.wav;*.mp3;*.wma;*.m4a|All files (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        _customSoundPath = dialog.FileName;
        UpdateSoundPathText();
        MarkDirty();
    }

    // ---------- Data ----------

    private void RefreshDynamic()
    {
        if (!_ready)
        {
            return;
        }

        UpdateLocationUi();
        RefreshDataSummary();
        BuildBackupList();
        if (DiscardButton.Visibility != Visibility.Visible)
        {
            _loading = true;
            SyncScreenChoices(resetSelection: false);
            _loading = false;
        }

        VersionText.Text = $"Version {typeof(SettingsView).Assembly.GetName().Version?.ToString(3) ?? "1.0.0"} · " +
                           $"database schema v{_services.Settings.SchemaVersion}";
        PathsText.Text = $"Database: {AppPaths.DatabasePath}\nBackups: {AppPaths.BackupDirectory}\nExports: {AppPaths.ExportsDirectory}";
    }

    private void RefreshDataSummary()
    {
        var count = _services.Occurrences.Count();
        var size = 0L;
        try
        {
            var info = new FileInfo(_services.Database.FilePath);
            size = info.Exists ? info.Length : 0;
        }
        catch
        {
            // Size is informational only.
        }

        DataSummaryText.Text = count == 0
            ? "No prayer instances recorded yet. Times are created as each day begins."
            : $"{count} prayer instances recorded · database {FormatSize(size)} · stored at {_services.Database.FilePath}";
    }

    private void BuildBackupList()
    {
        BackupListPanel.Children.Clear();
        var backups = _services.Backups.ListBackups();
        if (backups.Count == 0)
        {
            BackupListPanel.Children.Add(new TextBlock
            {
                Text = "No backups yet.",
                Style = (Style)FindResource("Caption")
            });
            return;
        }

        BackupListPanel.Children.Add(new TextBlock
        {
            Text = $"{backups.Count} backup{(backups.Count == 1 ? string.Empty : "s")} · newest first",
            Style = (Style)FindResource("Caption"),
            Margin = new Thickness(0, 0, 0, 6)
        });

        foreach (var backup in backups.Take(5))
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel();
            info.Children.Add(new TextBlock
            {
                Text = backup.FileName,
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            info.Children.Add(new TextBlock
            {
                Text = $"{backup.CreatedAt.ToLocalTime():d MMM yyyy, HH:mm} · {FormatSize(backup.SizeBytes)}",
                Style = (Style)FindResource("Caption")
            });
            grid.Children.Add(info);

            var restore = new Button
            {
                Content = "Restore",
                Style = (Style)FindResource("GhostButton"),
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 12,
                Tag = backup
            };
            restore.Click += RestoreBackup_Click;
            Grid.SetColumn(restore, 1);
            grid.Children.Add(restore);

            BackupListPanel.Children.Add(grid);
        }
    }

    private void BackupNow_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = _services.Backups.CreateBackup("manual");
            _services.Backups.Prune(_services.Settings.BackupRetention);
            BuildBackupList();
            MessageDialog.Show(Window.GetWindow(this), "Backup created",
                $"Saved {FormatSize(result.SizeBytes)} to:\n{result.Path}", "OK");
        }
        catch (Exception ex)
        {
            Logger.Error("Manual backup failed", ex);
            MessageDialog.Show(Window.GetWindow(this), "Backup failed",
                "The backup could not be written. See the log for details.\n\n" + ex.Message, "OK");
        }
    }

    private void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: BackupFile backup })
        {
            return;
        }

        var window = Window.GetWindow(this);
        if (!MessageDialog.Confirm(window, "Restore this backup?",
                $"Replace the current database with {backup.FileName} from " +
                $"{backup.CreatedAt.ToLocalTime():d MMM yyyy, HH:mm}?\n\n" +
                "The current database is backed up first as a pre-restore copy.",
                "Restore"))
        {
            return;
        }

        try
        {
            _services.Backups.Restore(backup.Path);
            _services.ReloadAfterRestore();
            _loading = true;
            LoadFromSettings();
            _loading = false;
            RefreshDynamic();
            MessageDialog.Show(window, "Backup restored",
                "The database was restored from the selected backup.", "OK");
        }
        catch (Exception ex)
        {
            Logger.Error("Restore failed", ex);
            MessageDialog.Show(window, "Restore failed",
                "The backup could not be restored. The current database was left in place when possible.\n\n" + ex.Message, "OK");
        }
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e) => Export("csv");

    private void ExportJson_Click(object sender, RoutedEventArgs e) => Export("json");

    private void Export(string format)
    {
        Directory.CreateDirectory(AppPaths.ExportsDirectory);
        var dialog = new SaveFileDialog
        {
            Title = $"Export prayer history ({format.ToUpperInvariant()})",
            InitialDirectory = AppPaths.ExportsDirectory,
            FileName = $"namaz-history-{DateTime.Today:yyyy-MM-dd}.{format}",
            Filter = format == "csv" ? "CSV file (*.csv)|*.csv" : "JSON file (*.json)|*.json",
            DefaultExt = format,
            AddExtension = true
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            var records = _services.Occurrences.GetAll();
            var result = format == "csv"
                ? _services.Exporter.ExportCsv(records, dialog.FileName)
                : _services.Exporter.ExportJson(records, dialog.FileName);
            MessageDialog.Show(Window.GetWindow(this), "Export complete",
                $"{result.RecordCount} records written to:\n{result.Path}", "OK");
        }
        catch (Exception ex)
        {
            Logger.Error("Export failed", ex);
            MessageDialog.Show(Window.GetWindow(this), "Export failed", ex.Message, "OK");
        }
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import prayer history",
            Filter = "Prayer history (*.csv;*.json)|*.csv;*.json|CSV file (*.csv)|*.csv|JSON file (*.json)|*.json",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            var summary = _services.Importer.Import(dialog.FileName);
            _services.Schedule.EnsureToday();
            _services.RaiseStateChanged();
            RefreshDynamic();

            var problems = summary.Problems.Count == 0
                ? string.Empty
                : "\n\nSkipped rows:\n" + string.Join("\n", summary.Problems.Take(5)) +
                  (summary.Problems.Count > 5 ? $"\n…and {summary.Problems.Count - 5} more." : string.Empty);
            MessageDialog.Show(Window.GetWindow(this), "Import complete",
                $"{summary.Inserted} new records · {summary.Updated} updated · {summary.Skipped} skipped." +
                "\nHistorical times and locations were preserved." + problems, "OK");
        }
        catch (Exception ex)
        {
            Logger.Error("Import failed", ex);
            MessageDialog.Show(Window.GetWindow(this), "Import failed", ex.Message, "OK");
        }
    }

    private void Integrity_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var ok = _services.Database.CheckIntegrity(out var message);
            IntegrityText.Text = ok
                ? "Integrity check passed. " + message
                : "Integrity check found a problem: " + message;
            IntegrityText.Foreground = (System.Windows.Media.Brush)FindResource(ok ? "Success" : "Danger");
        }
        catch (Exception ex)
        {
            IntegrityText.Text = "Integrity check failed: " + ex.Message;
            IntegrityText.Foreground = (System.Windows.Media.Brush)FindResource("Danger");
        }
    }

    private void OpenBackupFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(AppPaths.BackupDirectory);

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(AppPaths.Root);

    private void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.Warn($"Could not open folder {path}: {ex.Message}");
        }
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        if (!MessageDialog.Confirm(window, "Clear prayer history?",
                "All recorded prayer instances will be removed. Saved locations, reminders and settings stay. " +
                "A safety backup is written first.",
                "Clear history", danger: true))
        {
            return;
        }

        _services.ClearHistory(alsoLocationsAndSettings: false);
        RefreshDynamic();
        MessageDialog.Show(window, "History cleared",
            "Prayer history was cleared. A safety backup is available in the backup folder.", "OK");
    }

    private void ResetAll_Click(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        if (!MessageDialog.Confirm(window, "Reset everything?",
                "This deletes prayer history, saved locations and settings, then restores defaults. " +
                "Backups remain on disk. A safety backup is written first.",
                "Reset everything", danger: true))
        {
            return;
        }

        _services.ClearHistory(alsoLocationsAndSettings: true);
        _loading = true;
        LoadFromSettings();
        _loading = false;
        RefreshDynamic();
        MessageDialog.Show(window, "Reset complete",
            "Namaz is back to its defaults. Choose a location to begin again.", "OK");
    }

    // ---------- Helpers ----------

    private static int ReadInt(TextBox box, int fallback)
        => int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

    private static double? ReadDoubleOrNull(string text)
        => double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private static int? ReadIntOrNull(string text)
        => int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private static bool TryInt(TextBox box, int min, int max, out int value, out string error)
    {
        error = string.Empty;
        if (!int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        return value >= min && value <= max;
    }

    private static bool TryParseClock(string text, out int minutes)
    {
        minutes = 0;
        if (!DateTime.TryParseExact(text.Trim(), new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var time))
        {
            return false;
        }

        minutes = time.Hour * 60 + time.Minute;
        return true;
    }

    private static string FormatMinutes(int minutes)
    {
        var clamped = Math.Clamp(minutes, 0, 1439);
        return $"{clamped / 60:00}:{clamped % 60:00}";
    }

    private static string FormatSize(long bytes)
        => bytes switch
        {
            >= 1024 * 1024 => $"{bytes / 1024.0 / 1024.0:0.#} MB",
            >= 1024 => $"{bytes / 1024.0:0.#} KB",
            _ => $"{bytes} bytes"
        };

    private static string SourceLabel(LocationSource source) => source switch
    {
        LocationSource.WindowsGeolocation => "Windows location",
        LocationSource.IpGeolocation => "approximate IP location",
        LocationSource.CityDatabase => "selected city",
        LocationSource.DeviceTimeZone => "device timezone",
        _ => "manual coordinates"
    };
}
