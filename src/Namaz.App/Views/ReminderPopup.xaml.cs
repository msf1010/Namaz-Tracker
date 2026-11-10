using System.Windows;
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
    Dismiss = 5
}

public partial class ReminderPopup : Window
{
    private readonly PrayerOccurrence _occurrence;
    private readonly AppSettings _settings;
    private DispatcherTimer? _autoCloseTimer;
    private int _secondsLeft;
    private bool _completing;

    public ReminderPopup(PrayerOccurrence occurrence, AppSettings settings, int attemptNumber, DateTimeOffset now)
    {
        _occurrence = occurrence;
        _settings = settings;
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);

        Topmost = settings.AlwaysOnTop;
        CloseButton.Visibility = settings.AllowDismiss ? Visibility.Visible : Visibility.Collapsed;

        PrayerName.Text = occurrence.Prayer.ToDisplayName();
        PrayerArabic.Text = occurrence.Prayer.ToArabicName();
        var timeLabel = PrayerScheduleService.FormatTime(occurrence.Scheduled, settings.ClockFormat);
        TimeText.Text = timeLabel;
        QuestionText.Text = $"Did you pray {occurrence.Prayer.ToDisplayName()}?";

        var lateText = LateDescription(now - occurrence.Scheduled);
        LateText.Text = lateText;
        LateText.Visibility = lateText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        var zone = TimeZoneResolver.Resolve(occurrence.Location.TimeZoneId);
        var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var isToday = occurrence.LocalDate == localToday;

        AttemptText.Text = !isToday
            ? "Still unrecorded"
            : attemptNumber <= 1
                ? "It is time for prayer"
                : $"Reminder {attemptNumber} · still waiting for your answer";

        SnoozeButton.Content = $"Remind me later ({settings.SnoozeMinutes} min)";

        if (settings.AllowDismiss && settings.PopupDurationSeconds > 0)
        {
            _secondsLeft = settings.PopupDurationSeconds;
            AutoCloseText.Visibility = Visibility.Visible;
            UpdateAutoCloseText();
            _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _autoCloseTimer.Tick += AutoCloseTimer_Tick;
            _autoCloseTimer.Start();
        }

        Loaded += (_, _) => PlaceOnScreen();
        WindowMotion.Attach(this, CardScale, 0.94);
    }

    public ReminderAction Result { get; private set; }

    public long OccurrenceId => _occurrence.Id;

    public event EventHandler<ReminderAction>? ActionChosen;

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

    private void Choose(ReminderAction action)
    {
        if (_completing)
        {
            return;
        }

        _completing = true;
        Result = action;
        _autoCloseTimer?.Stop();
        ActionChosen?.Invoke(this, action);
        WindowMotion.Exit(this, CardScale, Close);
    }

    private void Prayed_Click(object sender, RoutedEventArgs e) => Choose(ReminderAction.Prayed);

    private void NotYet_Click(object sender, RoutedEventArgs e) => Choose(ReminderAction.NotYet);

    private void Snooze_Click(object sender, RoutedEventArgs e) => Choose(ReminderAction.Snooze);

    private void Manual_Click(object sender, RoutedEventArgs e) => Choose(ReminderAction.MarkManually);

    private void Close_Click(object sender, RoutedEventArgs e) => Choose(ReminderAction.Dismiss);

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
