using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using FontStyle = System.Drawing.FontStyle;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Namaz.App.Infrastructure;
using Namaz.Core.Calculation;
using Namaz.Core.Domain;
using Namaz.Core.Settings;

namespace Namaz.App.Services;

public sealed class TrayService : IDisposable
{
    private readonly AppServices _services;
    private readonly Action _openDashboard;
    private readonly Action _openSettings;
    private readonly Action _exit;
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Icon _normalIcon;
    private Icon? _pausedIcon;
    private IntPtr _pausedHandle;
    private readonly DispatcherTimer _refreshTimer;
    private bool _pausedShown;
    private bool _disposed;

    public TrayService(AppServices services, Action openDashboard, Action openSettings, Action exit)
    {
        _services = services;
        _openDashboard = openDashboard;
        _openSettings = openSettings;
        _exit = exit;

        _normalIcon = LoadIcon();
        _menu = new Forms.ContextMenuStrip { ShowImageMargin = false };
        _menu.Opening += (_, _) => BuildMenu();

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _normalIcon,
            Visible = true,
            Text = "Namaz — prayer tracker",
            ContextMenuStrip = _menu
        };
        _notifyIcon.DoubleClick += (_, _) => _openDashboard();

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(20)
        };
        _refreshTimer.Tick += (_, _) =>
        {
            UpdateStatus();
            CheckRamadanReminders();
        };
        _refreshTimer.Start();

        BuildMenu();
        UpdateStatus();
    }

    private void CheckRamadanReminders()
    {
        var settings = _services.Settings;
        var minutes = settings.RamadanReminderMinutes;
        if (minutes == 0 || !settings.RemindersEnabled || settings.RemindersPaused || _services.Location is null)
        {
            return;
        }

        var now = _services.Now;
        if (settings.ToReminderPolicy().IsQuietAt(TimeZoneInfo.ConvertTime(now, _services.Schedule.Zone))) return;

        try
        {
            var today = _services.Schedule.TodayDate;
            foreach (var date in new[] { today, today.AddDays(1) })
            {
                if (!HijriDate.IsRamadan(date, settings.HijriAdjustmentDays)
                    || _services.Schedule.Calculate(date) is not { } times)
                {
                    continue;
                }

                ShowRamadanReminder("Fajr", times.FastingFajr, date, now, minutes);
                ShowRamadanReminder("Iftar", times.FastingMaghrib, date, now, minutes);
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"Could not show Ramadan reminder: {ex.Message}");
        }
    }

    private void ShowRamadanReminder(string name, DateTimeOffset time, DateOnly date, DateTimeOffset now, int minutes)
    {
        var due = time.AddMinutes(-minutes);
        if (now < due || now >= due.AddMinutes(1)) return;

        var key = $"ramadan_last_reminder_{name}";
        var day = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (_services.State.GetString(key) == day) return;

        _notifyIcon.BalloonTipTitle = $"Ramadan · {name}";
        _notifyIcon.BalloonTipText = $"{name} is at {PrayerScheduleService.FormatTime(time, _services.Settings.ClockFormat)}.";
        _notifyIcon.ShowBalloonTip(4000);
        _services.State.SetString(key, day);
    }

    public void ShowPausedNotification(bool paused)
    {
        _pausedShown = paused;
        UpdateStatus(forceIcon: true);
        try
        {
            _notifyIcon.BalloonTipTitle = paused ? "Reminders paused" : "Reminders resumed";
            _notifyIcon.BalloonTipText = paused
                ? "Namaz is still running in the tray. Prayer reminders will stay silent until you resume."
                : "Prayer reminders are active again.";
            _notifyIcon.ShowBalloonTip(3000);
        }
        catch
        {
            // Balloon tips are best effort.
        }
    }

    public void ShowStartupNotification()
    {
        try
        {
            _notifyIcon.BalloonTipTitle = "Namaz is running";
            _notifyIcon.BalloonTipText = "Your prayer reminders will continue in the background. Double-click the tray icon to open the dashboard.";
            _notifyIcon.ShowBalloonTip(4000);
        }
        catch
        {
        }
    }

    public void UpdateStatus(bool forceIcon = false)
    {
        var paused = _services.Settings.RemindersPaused || !_services.Settings.RemindersEnabled;
        if (paused != _pausedShown || forceIcon)
        {
            _pausedShown = paused;
            if (paused)
            {
                _pausedIcon ??= CreatePausedIcon(_normalIcon, out _pausedHandle);
                _notifyIcon.Icon = _pausedIcon;
            }
            else
            {
                _notifyIcon.Icon = _normalIcon;
            }
        }

        var next = _services.Schedule.NextPrayer;
        var location = _services.Location?.City ?? "Set your location";
        _notifyIcon.Text = paused
            ? $"Namaz — reminders paused · {location}"
            : next is null
                ? $"Namaz — {location}"
                : $"Namaz — next {_services.PrayerLabel(next.Prayer, next.Date)} {Services.PrayerScheduleService.FormatTime(next.Time, _services.Settings.ClockFormat)} · {location}";
    }

    private void BuildMenu()
    {
        _menu.Items.Clear();

        var open = new Forms.ToolStripMenuItem("Open Namaz dashboard") { Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        open.Click += (_, _) => _openDashboard();
        _menu.Items.Add(open);

        var today = new Forms.ToolStripMenuItem("Today's prayer times");
        var records = _services.Occurrences.GetByDate(_services.Schedule.TodayDate);
        foreach (var prayer in PrayerExtensions.Tracked)
        {
            var record = records.FirstOrDefault(r => r.Prayer == prayer);
            var time = record is not null
                ? PrayerScheduleService.FormatTime(record.Scheduled, _services.Settings.ClockFormat)
                : "—";
            var status = record?.Status.ToDisplayName() ?? "Not recorded";
            var name = prayer == Prayer.Tahajjud ? "Tahajjud (optional)" : _services.PrayerLabel(prayer, _services.Schedule.TodayDate);
            var item = new Forms.ToolStripMenuItem($"{name}   {time}   ·   {status}");
            item.Click += (_, _) => _openDashboard();
            today.DropDownItems.Add(item);
        }

        _menu.Items.Add(today);

        var next = _services.Schedule.NextPrayer;
        var nextItem = new Forms.ToolStripMenuItem(next is null
            ? "Next prayer: set your location"
            : $"Next: {_services.PrayerLabel(next.Prayer, next.Date)} at {PrayerScheduleService.FormatTime(next.Time, _services.Settings.ClockFormat)}")
        {
            Enabled = false
        };
        _menu.Items.Add(nextItem);

        _menu.Items.Add(new Forms.ToolStripSeparator());

        var paused = _services.Settings.RemindersPaused;
        var pause = new Forms.ToolStripMenuItem(paused ? "Resume reminders" : "Pause reminders")
        {
            Checked = paused,
            CheckOnClick = false
        };
        pause.Click += (_, _) =>
        {
            var updated = _services.Settings.Clone();
            updated.RemindersPaused = !updated.RemindersPaused;
            _services.SaveSettings(updated, applySchedule: false);
            ShowPausedNotification(updated.RemindersPaused);
        };
        _menu.Items.Add(pause);

        var settings = new Forms.ToolStripMenuItem("Settings…");
        settings.Click += (_, _) => _openSettings();
        _menu.Items.Add(settings);

        _menu.Items.Add(new Forms.ToolStripSeparator());

        var exit = new Forms.ToolStripMenuItem("Exit Namaz");
        exit.Click += (_, _) => _exit();
        _menu.Items.Add(exit);
    }

    private static Icon LoadIcon()
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri("Assets/namaz.ico", UriKind.Relative));
            if (resource is not null)
            {
                using var stream = resource.Stream;
                return new Icon(stream, Forms.SystemInformation.SmallIconSize);
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"Could not load tray icon: {ex.Message}");
        }

        return (Icon)SystemIcons.Application.Clone();
    }

    /// <summary>Draws a small amber pause badge over the app icon so a paused reminder engine is
    /// visible at a glance, not only inside the menu.</summary>
    private static Icon CreatePausedIcon(Icon source, out IntPtr handle)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.DrawIcon(source, new Rectangle(0, 0, 32, 32));

            using var badge = new SolidBrush(Color.FromArgb(255, 245, 158, 11));
            graphics.FillEllipse(badge, 17, 17, 15, 15);
            using var bars = new SolidBrush(Color.FromArgb(255, 40, 28, 4));
            graphics.FillRectangle(bars, 22, 21, 3, 7);
            graphics.FillRectangle(bars, 27, 21, 3, 7);
        }

        handle = bitmap.GetHicon();
        return Icon.FromHandle(handle);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _refreshTimer.Stop();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _normalIcon.Dispose();
        if (_pausedHandle != IntPtr.Zero)
        {
            DestroyIcon(_pausedHandle);
            _pausedHandle = IntPtr.Zero;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);
}
