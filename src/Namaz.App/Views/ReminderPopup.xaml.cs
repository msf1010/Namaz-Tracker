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
    }

    public ReminderAction Result { get; private set; }

    public long OccurrenceId => _occurrence.Id;

    public event EventHandler<ReminderAction>? ActionChosen;

    public void PlaceOnScreen()
    {
        var area = SystemParameters.WorkArea;
        const double gap = 22;
        const double margin = 20;

        Left = _settings.PopupPosition switch
        {
            PopupPosition.TopRight => area.Right - ActualWidth - gap,
            PopupPosition.BottomRight => area.Right - ActualWidth - gap,
            PopupPosition.BottomLeft => area.Left + gap,
            _ => area.Left + (area.Width - ActualWidth) / 2
        };

        Top = _settings.PopupPosition switch
        {
            PopupPosition.TopRight => area.Top + gap,
            PopupPosition.BottomRight => area.Bottom - ActualHeight - gap,
            PopupPosition.BottomLeft => area.Bottom - ActualHeight - gap,
            _ => area.Top + (area.Height - ActualHeight) / 2
        };

        if (Left < area.Left + margin)
        {
            Left = area.Left + margin;
        }

        if (Top < area.Top + margin)
        {
            Top = area.Top + margin;
        }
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
        Close();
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
