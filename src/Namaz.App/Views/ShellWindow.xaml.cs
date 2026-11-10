using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.App.Views.Pages;
using Namaz.Core.Domain;

namespace Namaz.App.Views;

public partial class ShellWindow : Window
{
    private readonly AppServices _services;
    private readonly DispatcherTimer _clockTimer;
    private readonly Dictionary<string, UserControl> _pages = new();
    private bool _ready;
    private bool _hasShownTrayHint;

    public ShellWindow(AppServices services)
    {
        _services = services;
        InitializeComponent();

        ThemeManager.ApplyToWindow(this);
        ThemeManager.ThemeApplied += (_, _) => ThemeManager.ApplyToWindow(this);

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
        _clockTimer.Tick += (_, _) => UpdateCountdown();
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
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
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
            default:
                NavDashboard.IsChecked = true;
                break;
        }
    }

    public void OpenSettings(string section = "general")
    {
        NavigateTo("settings");
        if (PageHost.Content is SettingsView settings)
        {
            settings.ScrollToSection(section);
        }
    }

    public void OpenTodayHistory()
    {
        NavigateTo("history");
        if (PageHost.Content is HistoryView history)
        {
            history.ShowDate(_services.Schedule.TodayDate);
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
                "statistics" => new StatisticsView(_services),
                "settings" => new SettingsView(_services, this),
                _ => (UserControl)new DashboardView(_services, this)
            };
            _pages[key] = page;
        }

        PageHost.Content = page;
        TitleContext.Text = key switch
        {
            "history" => "Prayer history",
            "statistics" => "Statistics",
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
        if (next is null)
        {
            NextPrayerName.Text = "Location needed";
            NextPrayerTime.Text = "—";
            NextPrayerArabic.Text = string.Empty;
            NextPrayerCountdown.Text = "Choose your city in Settings";
            NextPrayerProgress.Value = 0;
        }
        else
        {
            NextPrayerName.Text = next.Prayer.ToDisplayName() + (next.IsTomorrow ? " · tomorrow" : string.Empty);
            NextPrayerTime.Text = PrayerScheduleService.FormatTime(next.Time, _services.Settings.ClockFormat);
            NextPrayerArabic.Text = next.Prayer.ToArabicName();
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
        var next = _services.Schedule.NextPrayer;
        if (next is null)
        {
            return;
        }

        var remaining = next.Time - _services.Now;
        NextPrayerCountdown.Text = remaining <= TimeSpan.Zero
            ? "Now"
            : $"in {PrayerScheduleService.FormatCountdown(remaining)}";

        var today = _services.Schedule.Today;
        if (today is null)
        {
            return;
        }

        var previous = today.Obligatory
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
        var elapsed = (_services.Now - previous.Value).TotalSeconds;
        NextPrayerProgress.Value = Math.Clamp(elapsed / span, 0, 1);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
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
            Hide();
            if (!_hasShownTrayHint)
            {
                _hasShownTrayHint = true;
                HiddenToTray?.Invoke(this, EventArgs.Empty);
            }

            return;
        }

        base.OnClosing(e);
    }

    private async void Pause_Click(object sender, RoutedEventArgs e)
    {
        var updated = _services.Settings.Clone();
        updated.RemindersPaused = !updated.RemindersPaused;
        _services.SaveSettings(updated, applySchedule: false);
        await _services.Reminders.SetPausedAsync(updated.RemindersPaused);
        UpdateSidebar();
    }

    private void TodayHistory_Click(object sender, RoutedEventArgs e) => OpenTodayHistory();
}
