using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.App.Views.Pages;
using Namaz.Core.Domain;
using Namaz.Core.Settings;

namespace Namaz.App.Views;

public partial class ShellWindow : Window
{
    private readonly AppServices _services;
    private readonly DispatcherTimer _clockTimer;
    private readonly Dictionary<string, UserControl> _pages = new();
    private bool _ready;
    private bool _hasShownTrayHint;
    private bool _hiding;
    private int _tickCount;
    private CurrentPrayerInfo? _current;
    private DateTimeOffset? _nextPrayerTime;

    public ShellWindow(AppServices services)
    {
        _services = services;
        InitializeComponent();

        SidebarColumn.Width = new GridLength(Math.Clamp(
            _services.Settings.SidebarWidth, AppSettings.MinSidebarWidth, AppSettings.MaxSidebarWidth));

        ThemeManager.ApplyToWindow(this);
        ThemeManager.ThemeApplied += (_, _) => ThemeManager.ApplyToWindow(this);
        _services.Updater.Changed += (_, _) => RefreshUpdateShortcut();
        _services.SettingsSaved += (_, _) => RefreshUpdateShortcut();
        RefreshUpdateShortcut();
        ScreenTargets.ConstrainMaximizeToWorkArea(this);

        _services.StateChanged += (_, _) =>
        {
            UpdateSidebar();
            if (PageHost.Content is IPageView page)
            {
                page.Refresh();
            }
        };

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _clockTimer.Tick += (_, _) =>
        {
            // Re-check which prayer the card should show (a new prayer time may have started).
            if (++_tickCount % 5 == 0)
            {
                UpdateSidebar();
                if (PageHost.Content is IslamicCalendarView calendar)
                {
                    calendar.RefreshClock();
                }
            }
            else
            {
                UpdateCountdown();
            }

            if (PageHost.Content is DashboardView dashboard)
            {
                dashboard.UpdateCountdown();
            }
        };
        _clockTimer.Start();

        StateChanged += (_, _) => UpdateMaximizeGlyph();
        _ready = true;

        UpdateSidebar();
        UpdateCountdown();
        Navigate("dashboard");
    }

    public event EventHandler? HiddenToTray;

    public void ShowWindow()
    {
        var wasHidden = !IsVisible;
        var wasMinimized = WindowState == WindowState.Minimized;
        if (wasHidden)
        {
            if (WindowMotion.Enabled)
            {
                Opacity = 0;
            }

            Show();
        }

        if (wasHidden || wasMinimized)
        {
            // A hidden or minimized window keeps its old maximize size, so restore it first:
            // moving a maximized window would leave it sized for the previous monitor.
            if (WindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Normal;
            }

            var screen = ScreenTargets.Resolve(_services.Settings.AppWindowScreen);
            ScreenTargets.MoveToScreen(this, screen);
            WindowState = WindowState.Maximized;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();

        if (wasHidden)
        {
            WindowMotion.Enter(this, ShellScale);
        }
    }

    public void NavigateTo(string key)
    {
        switch (key)
        {
            case "settings":
                NavSettings.IsChecked = true;
                break;
            case "history":
                NavHistory.IsChecked = true;
                break;
            case "statistics":
                NavStatistics.IsChecked = true;
                break;
            case "qaza":
                NavQaza.IsChecked = true;
                break;
            case "islamic-calendar":
                NavIslamicCalendar.IsChecked = true;
                break;
            default:
                NavDashboard.IsChecked = true;
                break;
        }
    }

    private void RefreshUpdateShortcut()
    {
        var chooseMode = _services.Settings.UpdateMode is null;
        var available = _services.Settings.UpdateMode == AppUpdateMode.Manual && _services.Updater.AvailableVersion is not null;
        UpdateShortcut.Visibility = _services.Updater.IsInstalled && (chooseMode || available)
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateShortcut.Content = chooseMode ? "Set up updates" : "Update available";
    }

    private void UpdateShortcut_Click(object sender, RoutedEventArgs e) => OpenSettings("about");

    public void OpenSettings(string section = "general")
    {
        NavigateTo("settings");
        if (PageHost.Content is SettingsView settings)
        {
            settings.ScrollToSection(section);
        }
    }

    public void OpenTodayHistory() => OpenHistoryDate(_services.Schedule.TodayDate);

    public void OpenHistoryDate(DateOnly date)
    {
        NavigateTo("history");
        if (PageHost.Content is HistoryView history)
        {
            history.ShowDate(date);
        }
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton { Tag: string key })
        {
            return;
        }

        Navigate(key);
    }

    private void Navigate(string key)
    {
        if (!_pages.TryGetValue(key, out var page))
        {
            page = key switch
            {
                "history" => new HistoryView(_services, this),
                "statistics" => new StatisticsView(_services, this),
                "qaza" => new QazaView(_services, this),
                "islamic-calendar" => new IslamicCalendarView(_services, this),
                "settings" => new SettingsView(_services, this),
                _ => (UserControl)new DashboardView(_services, this)
            };
            _pages[key] = page;
        }

        PageHost.Margin = page is DashboardView or StatisticsView or IslamicCalendarView or QazaView
            ? new Thickness(0) : new Thickness(28, 20, 28, 0);
        PageHost.Content = page;
        WindowMotion.FadeIn(PageHost, 0, 160);
        TitleContext.Text = key switch
        {
            "history" => "Prayer history",
            "statistics" => "Statistics",
            "qaza" => "Qaza tracker",
            "islamic-calendar" => "Islamic Calendar",
            "settings" => "Settings",
            _ => "Dashboard"
        };

        if (page is IPageView view)
        {
            view.Refresh();
        }
    }

    private void UpdateSidebar()
    {
        var next = _services.Schedule.NextPrayer;
        var prayerBecameDue = _nextPrayerTime <= _services.Now;
        _nextPrayerTime = next?.Time;
        if (prayerBecameDue && PageHost.Content is HistoryView or StatisticsView or QazaView)
        {
            ((IPageView)PageHost.Content).Refresh();
        }

        _current = _services.Schedule.CurrentUnrecordedPrayer();
        NextPrayerProgress.SetResourceReference(Control.ForegroundProperty, _current is null ? "Accent" : "Danger");

        if (_current is not null)
        {
            // The prayer that is in its window and not yet answered stays on the card, with
            // the time left to pray it, until it is marked.
            var occurrence = _current.Occurrence;
            NextPrayerCaption.Text = "CURRENT PRAYER";
            NextPrayerName.Text = _services.PrayerLabel(occurrence);
            NextPrayerTime.Text = PrayerScheduleService.FormatTime(occurrence.Scheduled, _services.Settings.ClockFormat);
            NextPrayerArabic.Text = _services.PrayerArabicLabel(occurrence);
        }
        else if (next is null)
        {
            NextPrayerCaption.Text = "NEXT PRAYER";
            NextPrayerName.Text = "Location needed";
            NextPrayerTime.Text = "—";
            NextPrayerArabic.Text = string.Empty;
            NextPrayerCountdown.Text = "Choose your city in Settings";
            NextPrayerProgress.Value = 0;
        }
        else
        {
            NextPrayerCaption.Text = "NEXT PRAYER";
            NextPrayerName.Text = _services.PrayerLabel(next.Prayer, next.Date) + (next.IsTomorrow ? " · tomorrow" : string.Empty);
            NextPrayerTime.Text = PrayerScheduleService.FormatTime(next.Time, _services.Settings.ClockFormat);
            NextPrayerArabic.Text = _services.PrayerArabicLabel(next.Prayer, next.Date);
        }

        var paused = _services.Settings.RemindersPaused || !_services.Settings.RemindersEnabled;
        SidebarStatusText.Text = paused ? "Reminders paused" : "Reminders active";
        SidebarStatusDot.Fill = (System.Windows.Media.Brush)FindResource(paused ? "Warning" : "Success");
        PauseGlyph.Text = paused ? "\uE768" : "\uE769";
        ReminderPillText.Text = paused ? "Reminders paused" : "Reminders active";
        ReminderPill.Background = (System.Windows.Media.Brush)FindResource(paused ? "WarningSoft" : "AccentSoft");
        ReminderDot.Fill = (System.Windows.Media.Brush)FindResource(paused ? "Warning" : "Accent");
        ReminderPillText.Foreground = (System.Windows.Media.Brush)FindResource(paused ? "Warning" : "Accent");

        UpdateCountdown();
    }

    private void UpdateCountdown()
    {
        if (_current is not null)
        {
            var left = _current.EndsAt - _services.Now;
            if (left <= TimeSpan.Zero)
            {
                UpdateSidebar();
                return;
            }

            NextPrayerCountdown.Text = $"{PrayerScheduleService.FormatCountdown(left)} left to pray";
            var total = (_current.EndsAt - _current.Occurrence.Scheduled).TotalSeconds;

            // The bar drains as the window closes: full at the start of the prayer time.
            NextPrayerProgress.Value = total <= 0 ? 0 : Math.Clamp(left.TotalSeconds / total, 0, 1);
            return;
        }

        var next = _services.Schedule.NextPrayer;
        if (next is null)
        {
            return;
        }

        var now = _services.Now;
        var remaining = next.Time - now;
        NextPrayerCountdown.Text = remaining <= TimeSpan.Zero
            ? "Now"
            : $"in {PrayerScheduleService.FormatCountdown(remaining)}";

        // Fajr's interval starts at the preceding Isha, including after midnight.
        var previous = next.Prayer == Prayer.Fajr
            ? _services.Schedule.Calculate(next.Date.AddDays(-1))?.Isha
            : _services.Schedule.Calculate(next.Date)?.Obligatory
                .Where(p => p.Time < next.Time)
                .OrderByDescending(p => p.Time)
                .Select(p => (DateTimeOffset?)p.Time)
                .FirstOrDefault();

        if (previous is null || next.Time <= previous.Value)
        {
            NextPrayerProgress.Value = 0;
            return;
        }

        var span = (next.Time - previous.Value).TotalSeconds;
        var elapsed = (now - previous.Value).TotalSeconds;
        NextPrayerProgress.Value = Math.Clamp(elapsed / span, 0, 1);
    }

    private void Restart_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).Restart();

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        if (!_services.Settings.CloseToTray)
        {
            WindowState = WindowState.Minimized;
            return;
        }

        HideToTray();
    }

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);

        if (WindowState != WindowState.Minimized)
        {
            WindowMotion.Pulse(this, ShellScale);
        }
    }

    private void UpdateMaximizeGlyph()
    {
        var maximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.Text = maximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = maximized ? "Restore" : "Maximize";
        AutomationProperties.SetName(MaximizeButton, maximized ? "Restore" : "Maximize");
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!((App)Application.Current).IsExiting && _services.Settings.CloseToTray)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        base.OnClosing(e);
    }

    private void HideToTray()
    {
        if (_hiding)
        {
            return;
        }

        _hiding = true;
        WindowMotion.Exit(this, ShellScale, () =>
        {
            Hide();
            _hiding = false;
            if (!_hasShownTrayHint)
            {
                _hasShownTrayHint = true;
                HiddenToTray?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    private async void Pause_Click(object sender, RoutedEventArgs e)
    {
        var updated = _services.Settings.Clone();
        updated.RemindersPaused = !updated.RemindersPaused;
        _services.SaveSettings(updated, applySchedule: false);
        await _services.Reminders.SetPausedAsync(updated.RemindersPaused);
        UpdateSidebar();
    }

    private void SidebarSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        var width = Math.Round(SidebarColumn.ActualWidth);
        if (Math.Abs(width - _services.Settings.SidebarWidth) < 1)
        {
            return;
        }

        var updated = _services.Settings.Clone();
        updated.SidebarWidth = width;
        _services.SaveSettings(updated, applySchedule: false);
    }

    private void TodayHistory_Click(object sender, RoutedEventArgs e) => OpenTodayHistory();
}
