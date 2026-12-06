using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.Core.Domain;
using Namaz.Core.Settings;
using Namaz.Core.Time;

namespace Namaz.App.Views;

public enum ReminderAction
{
    None = 0,
    Prayed = 1,
    NotYet = 2,
    Snooze = 3,
    MarkManually = 4,
    Dismiss = 5,
    PrayedJumuah = 6
}

public partial class ReminderPopup : Window
{
    private readonly PrayerOccurrence _occurrence;
    private readonly AppSettings _settings;
    private DispatcherTimer? _autoCloseTimer;
    private int _secondsLeft;
    private bool _completing;
    private DispatcherTimer? _lateTimer;
    private TimeSpan _clockOffset;
    private HoldToActivate? _notYetHold;
    private HoldToActivate? _snoozeHold;

    public ReminderPopup(PrayerOccurrence occurrence, AppSettings settings, int attemptNumber, DateTimeOffset now,
        AppServices? services = null)
    {
        _occurrence = occurrence;
        _settings = settings;
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);

        Topmost = settings.AlwaysOnTop;
        CloseButton.Visibility = Visibility.Collapsed;

        var friday = AppServices.IsFridayDhuhr(occurrence);
        PrayerName.Text = friday ? "Jumuah" : occurrence.Prayer.ToDisplayName();
        PrayerArabic.Text = friday ? "الجمعة" : occurrence.Prayer.ToArabicName();
        var timeLabel = PrayerScheduleService.FormatTime(occurrence.Scheduled, settings.ClockFormat);
        TimeText.Text = timeLabel;
        QuestionText.Text = $"Did you pray {occurrence.Prayer.ToDisplayName()}?";

        if (AppServices.IsFridayDhuhr(occurrence))
        {
            QuestionText.Text = "Did you pray Jumuah?";
            PrayedButton.Content = "Yes, I prayed Jumuah";
            PrayedDhuhrButton.Visibility = Visibility.Visible;
        }

        if (settings.ShowHadith)
        {
            // Fridays' Dhuhr slot is Jumuah, so it gets the Jumuah ahadith.
            // A test reminder (no services) must not use up the history.
            var jumuah = AppServices.IsFridayDhuhr(occurrence);
            var hadith = services is not null
                ? services.PickHadith(occurrence.Prayer, jumuah)
                : HadithLibrary.Pick(occurrence.Prayer, jumuah, settings.DisabledHadith, new Dictionary<string, long>());
            if (hadith is not null)
            {
                HadithText.Text = "“" + hadith.Text + "”";
                HadithSource.Text = "— " + hadith.Source + (hadith.Grade is null ? string.Empty : " · " + hadith.Grade);
                HadithCard.Visibility = Visibility.Visible;
            }
        }

        _clockOffset = now - DateTimeOffset.UtcNow;
        UpdateLateText();
        _lateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _lateTimer.Tick += (_, _) => UpdateLateText();
        _lateTimer.Start();
        Closed += (_, _) => _lateTimer.Stop();

        var zone = TimeZoneResolver.Resolve(occurrence.Location.TimeZoneId);
        var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var isToday = occurrence.LocalDate == localToday;

        AttemptText.Text = !isToday
            ? "Still unrecorded"
            : attemptNumber <= 1
                ? "It is time for prayer"
                : $"Reminder {attemptNumber} · still waiting for your answer";

        SnoozeButton.Content = $"Remind me later ({settings.SnoozeMinutes} min)";

        // "Not yet" and "Remind me later" are press-and-hold so they cannot be hit by accident.
        var notYetHold = TimeSpan.FromSeconds(settings.NotYetHoldSeconds);
        var snoozeHold = TimeSpan.FromSeconds(settings.SnoozeHoldSeconds);
        _notYetHold = new HoldToActivate(NotYetButton, NotYetFill, notYetHold, () => Choose(ReminderAction.NotYet));
        _snoozeHold = new HoldToActivate(SnoozeButton, SnoozeFill, snoozeHold, () => Choose(ReminderAction.Snooze));
        ConfigureHoldHints(settings);

        if (settings.AllowDismiss && settings.PopupDurationSeconds > 0)
        {
            _secondsLeft = settings.PopupDurationSeconds;
            AutoCloseText.Visibility = Visibility.Visible;
            UpdateAutoCloseText();
            _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _autoCloseTimer.Tick += AutoCloseTimer_Tick;
            _autoCloseTimer.Start();
        }

        Loaded += (_, _) =>
        {
            PlaceOnScreen();
            DimOverlay.ShowBehind(this, ScreenTargets.Resolve(_settings.ReminderScreen), settings.AlwaysOnTop);
        };
        WindowMotion.Attach(this, CardScale, 0.94);
    }

    public ReminderAction Result { get; private set; }

    public long OccurrenceId => _occurrence.Id;

    public event EventHandler<ReminderAction>? ActionChosen;

    private void UpdateLateText()
    {
        var current = DateTimeOffset.UtcNow + _clockOffset;
        var text = LateDescription(current - _occurrence.Scheduled);
        LateText.Text = text;
        LateText.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string LateDescription(TimeSpan late)
    {
        if (late < TimeSpan.FromMinutes(1))
        {
            return string.Empty;
        }

        if (late < TimeSpan.FromHours(1))
        {
            var minutes = (int)late.TotalMinutes;
            return $"You are already {minutes} {(minutes == 1 ? "minute" : "minutes")} late";
        }

        if (late < TimeSpan.FromDays(1))
        {
            return late.Minutes == 0
                ? $"You are already {late.Hours} {(late.Hours == 1 ? "hour" : "hours")} late"
                : $"You are already {late.Hours} h {late.Minutes} min late";
        }

        var days = (int)late.TotalDays;
        return late.Hours == 0
            ? $"You are already {days} {(days == 1 ? "day" : "days")} late"
            : $"You are already {days} d {late.Hours} h late";
    }

    public void PlaceOnScreen()
    {
        var screen = ScreenTargets.Resolve(_settings.ReminderScreen);
        ScreenTargets.PlacePopup(this, screen, _settings.PopupPosition);
    }

    private void UpdateAutoCloseText()
        => AutoCloseText.Text = $"Closing in {_secondsLeft}s without recording an answer";

    private void AutoCloseTimer_Tick(object? sender, EventArgs e)
    {
        if (--_secondsLeft > 0)
        {
            UpdateAutoCloseText();
            return;
        }

        Choose(ReminderAction.Dismiss);
    }

    private async void Choose(ReminderAction action)
    {
        if (_completing)
        {
            return;
        }

        _completing = true;
        Result = action;
        _autoCloseTimer?.Stop();
        if (IsPrayerConfirmed)
        {
            _lateTimer?.Stop();
            ReminderContent.Visibility = Visibility.Hidden;
            PrayedConfirmation.Visibility = Visibility.Visible;
            PopupCard.SetResourceReference(Border.BorderBrushProperty, "Success");
            WindowMotion.FadeIn(PrayedConfirmation, 0, 240);
        }

        ActionChosen?.Invoke(this, action);
        if (IsPrayerConfirmed)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(1500));
        }

        if (IsVisible)
        {
            WindowMotion.Exit(this, CardScale, Close);
        }
    }

    internal bool IsPrayerConfirmed => Result is ReminderAction.Prayed or ReminderAction.PrayedJumuah;

    private void ConfigureHoldHints(AppSettings settings)
    {
        var parts = new List<string>();
        if (settings.NotYetHoldSeconds > 0)
        {
            parts.Add($"Hold \"Not yet\" for {settings.NotYetHoldSeconds} s");
            NotYetButton.ToolTip = $"Press and hold for {settings.NotYetHoldSeconds} seconds";
            AutomationProperties.SetHelpText(NotYetButton,
                $"Press and hold for {settings.NotYetHoldSeconds} seconds to confirm.");
        }

        if (settings.SnoozeHoldSeconds > 0)
        {
            parts.Add($"hold \"Remind me later\" for {settings.SnoozeHoldSeconds} s");
            SnoozeButton.ToolTip = $"Press and hold for {settings.SnoozeHoldSeconds} seconds";
            AutomationProperties.SetHelpText(SnoozeButton,
                $"Press and hold for {settings.SnoozeHoldSeconds} seconds to confirm.");
        }

        if (parts.Count == 0)
        {
            HoldHintText.Visibility = Visibility.Collapsed;
            return;
        }

        var text = string.Join(" · ", parts);
        HoldHintText.Text = char.ToUpperInvariant(text[0]) + text[1..];
        HoldHintText.Visibility = Visibility.Visible;
    }

    // On a Friday the main button records Jumuah; the secondary one records plain Dhuhr.
    private void Prayed_Click(object sender, RoutedEventArgs e)
        => Choose(AppServices.IsFridayDhuhr(_occurrence) ? ReminderAction.PrayedJumuah : ReminderAction.Prayed);

    private void PrayedDhuhr_Click(object sender, RoutedEventArgs e) => Choose(ReminderAction.Prayed);

    private void Close_Click(object sender, RoutedEventArgs e) => Choose(ReminderAction.Dismiss);

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
