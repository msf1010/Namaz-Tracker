using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.App.Views;
using Namaz.App.Views.Dialogs;
using Namaz.Core.Domain;
using Namaz.Core.Reminders;
using Namaz.Core.Settings;
using Namaz.Data;

namespace Namaz.App;

public partial class App : Application
{
    private SingleInstance? _instance;
    private AppServices? _services;
    private ShellWindow? _shell;
    private TrayService? _tray;
    private ReminderPopup? _popup;
    private long? _popupOccurrenceId;
    private bool _pausedState;
    private bool _wakeQueued;
    private bool _whatsNewPending;
    private bool _existingUser;
    private bool _sessionEnding;
    private DispatcherTimer? _updateTimer;

    public bool IsExiting { get; private set; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        RegisterExceptionHandling();

        // Windows logoff/shutdown is a normal end of the session, not something to "recover" from.
        SessionEnding += (_, args) =>
        {
            _sessionEnding = true;
            Logger.Info($"Windows is ending the session ({args.ReasonSessionEnding}).");
        };

        // Launched by the auto-restart task: act only if the last session died, and stay hidden.
        var keepAlive = e.Args.Any(arg =>
            string.Equals(arg, WatchdogManager.KeepAliveArgument, StringComparison.OrdinalIgnoreCase));

        _instance = new SingleInstance();
        if (!_instance.TryAcquire())
        {
            if (!keepAlive)
            {
                SingleInstance.SignalExistingInstance();
            }

            Shutdown(0);
            return;
        }

        if (keepAlive && !PreviousSessionDied())
        {
            _instance.Dispose();
            Shutdown(0);
            return;
        }

        _instance.ActivationRequested += (_, _) => Dispatcher.BeginInvoke(ShowShell);

        try
        {
            _services = new AppServices();
            _services.Initialize();
        }
        catch (Exception ex)
        {
            Logger.Error("Namaz could not start", ex);
            MessageDialog.Show(null, "Namaz could not start",
                ex.Message + "\n\nA log was written to " + AppPaths.LogDirectory, "Close");
            _instance.Dispose();
            Shutdown(1);
            return;
        }

        // If the last run never wrote "exited" it was killed or crashed; the heartbeat (written
        // every ~45 s while running) says when it was last alive.
        try
        {
            if (_services.State.GetString("clean_exit") == "0")
            {
                var lastAlive = _services.State.LastHeartbeat?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                Logger.Warn("The previous session ended without a clean exit (killed or crashed). " +
                            $"It was last alive at {lastAlive ?? "unknown"}.");
            }

            _services.State.SetString("clean_exit", "0");
        }
        catch (Exception ex)
        {
            Logger.Warn($"Could not record session state: {ex.Message}");
        }

        if (keepAlive)
        {
            if (!_services.Settings.AutoRestartWatchdog || !_services.Settings.OnboardingCompleted)
            {
                // Switched off (or never set up): remove the task and leave quietly.
                WatchdogManager.ApplyBlocking(false);
                _services.Dispose();
                _instance.Dispose();
                Shutdown(0);
                return;
            }

            Logger.Info("Restarted by the auto-restart task after an unexpected stop.");
        }

        ThemeManager.Initialize(this, _services.Settings.Theme);
        Logger.Info("Theme initialized.");
        SubscribeServices();
        SubscribeSystemEvents();
        _pausedState = IsPaused;

        var onboardingCompleted = _services.Settings.OnboardingCompleted;
        _existingUser = onboardingCompleted;
        _whatsNewPending = true;
        if (!onboardingCompleted)
        {
            Logger.Info("Showing onboarding.");
            var onboarding = new OnboardingWindow(_services);
            onboarding.ShowDialog();
            Logger.Info("Onboarding closed. Completed=" + _services.Settings.OnboardingCompleted);
            if (!_services.Settings.OnboardingCompleted)
            {
                ExitApp("onboarding was not completed", deliberate: true);
                return;
            }
        }

        Logger.Info("Creating shell window.");
        _shell = new ShellWindow(_services);
        _shell.HiddenToTray += (_, _) => _tray?.ShowStartupNotification();
        _shell.Closed += (_, _) =>
        {
            if (!IsExiting)
            {
                // Not the tray's Exit: the window was closed for us (for example by Windows or
                // another program), so the auto-restart task may bring Namaz back.
                ExitApp("the main window was closed");
            }
        };

        _tray = new TrayService(_services, ShowShell, OpenSettingsFromTray,
            () => ExitApp("Exit was chosen in the tray menu", deliberate: true));

        _updateTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(30) };
        _updateTimer.Tick += async (_, _) => await CheckForUpdatesAsync();
        _updateTimer.Start();
        _ = CheckForUpdatesAsync();

        var launchedAtSignIn = e.Args.Any(arg =>
            string.Equals(arg, "--startup", StringComparison.OrdinalIgnoreCase));
        var startHidden = keepAlive
                          || (onboardingCompleted && launchedAtSignIn && _services.Settings.StartMinimized);

        if (!startHidden)
        {
            _shell.ShowWindow();
            TryShowWhatsNew();
        }
        else
        {
            _tray.ShowStartupNotification();
        }

        // Anything that was scheduled while Windows was off is offered to the user before the
        // reminder engine starts, so the recovery dialog is never covered by a popup.
        var recoverable = _services.PrepareRecovery();
        if (recoverable.Count > 0)
        {
            var recovery = new RecoveryWindow(_services, recoverable)
            {
                Owner = _shell.IsVisible ? _shell : null
            };
            recovery.ShowDialog();
        }

        await _services.StartRemindersAsync();
        _ = _services.RunScheduledBackupAsync();
        _ = RefreshAutomaticLocationAsync();
        Logger.Info("Startup complete. Reminders are " + (IsPaused ? "paused." : "active."));

    }

    private Task CheckForUpdatesAsync() => _services is { } services && !IsExiting
        ? services.Updater.CheckAsync(() => services.Settings.UpdateMode)
        : Task.CompletedTask;

    internal async Task InstallUpdateAsync()
    {
        if (_services is not { } services || IsExiting) return;

        if (await services.Updater.PrepareManualInstallAsync() && !IsExiting
            && services.Updater.TryScheduleInstall(restart: true))
        {
            ExitApp("Install update was chosen", deliberate: true, updateScheduled: true);
        }
    }

    private bool IsPaused =>
        _services is null || _services.Settings.RemindersPaused || !_services.Settings.RemindersEnabled;

    private void SubscribeServices()
    {
        if (_services is null)
        {
            return;
        }

        _services.SettingsSaved += OnSettingsSaved;
        _services.ReminderDue += (_, args) => PresentReminder(args);
        _services.ReminderWithdrawn += (_, id) =>
        {
            if (_popup is not { IsPrayerConfirmed: true })
            {
                CloseReminderIfShowing(id);
            }
        };
        _services.LocationChanged += (_, _) => _tray?.UpdateStatus(forceIcon: true);
    }

    private void SubscribeSystemEvents()
    {
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.TimeChanged += OnTimeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            QueueWake();
        }
    }

    private void OnTimeChanged(object? sender, EventArgs e) => QueueWake();

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect)
        {
            QueueWake();
        }
    }

    /// <summary>System events arrive on a non-UI thread, so the schedule and UI refresh are
    /// marshalled back to the dispatcher.</summary>
    private void QueueWake()
    {
        if (_services is null || IsExiting)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(async () =>
        {
            if (_wakeQueued || _services is null)
            {
                return;
            }

            _wakeQueued = true;
            try
            {
                await _services.HandleWakeAsync();
            }
            finally
            {
                _wakeQueued = false;
            }
        }));
    }

    private void OnSettingsSaved(object? sender, AppSettings settings)
    {
        var paused = settings.RemindersPaused || !settings.RemindersEnabled;
        if (paused != _pausedState)
        {
            _pausedState = paused;
            _tray?.ShowPausedNotification(paused);
        }
        else
        {
            _tray?.UpdateStatus(forceIcon: true);
        }
    }

    private void ShowShell()
    {
        if (_shell is null || IsExiting)
        {
            return;
        }

        _shell.ShowWindow();
        TryShowWhatsNew();
    }

    /// <summary>Shows the update note the first time the window is actually visible, so a copy
    /// that starts hidden in the tray shows it the first time you open it.</summary>
    private void TryShowWhatsNew()
    {
        if (!_whatsNewPending || _services is null || _shell is not { IsVisible: true } || IsExiting)
        {
            return;
        }

        _whatsNewPending = false;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_services is not null && _shell is not null && !IsExiting)
            {
                WhatsNew.ShowIfNew(_services, _shell, _existingUser);
            }
        }), DispatcherPriority.Background);
    }

    private void OpenSettingsFromTray()
    {
        ShowShell();
        _shell?.OpenSettings("general");
    }

    private void PresentReminder(ReminderDueEventArgs args)
    {
        if (_services is null || IsExiting)
        {
            return;
        }

        if (_popup is not null)
        {
            if (_popupOccurrenceId == args.OccurrenceId)
            {
                return;
            }

            // The engine allows one active reminder; a foreign popup here is stale.
            CloseReminderIfShowing(_popupOccurrenceId ?? -1);
        }

        var occurrence = _services.Occurrences.GetByPrayerDate(args.LocalDate, args.Prayer);
        if (occurrence is null || occurrence.Status.IsResolved() || occurrence.Scheduled > _services.Now
            || (_services.Schedule.WindowEndsAt(occurrence) is { } end && _services.Now >= end))
        {
            _ = _services.Reminders.Engine.ReportPopupClosedAsync(args.OccurrenceId);
            return;
        }

        var popup = new ReminderPopup(occurrence, _services.Settings, args.AttemptNumber, _services.Now, _services);
        _popup = popup;
        _popupOccurrenceId = occurrence.Id;

        popup.ActionChosen += async (_, action) =>
        {
            if (_services is null || IsExiting)
            {
                return;
            }

            await HandleReminderActionAsync(occurrence, action);
        };

        popup.Closed += async (_, _) =>
        {
            var id = popup.OccurrenceId;
            var unanswered = popup.Result == ReminderAction.None;
            if (ReferenceEquals(_popup, popup))
            {
                _popup = null;
                _popupOccurrenceId = null;
            }

            if (unanswered && _services is not null && !IsExiting)
            {
                await _services.Reminders.Engine.ReportPopupClosedAsync(id);
            }
        };

        popup.Show();
        popup.PlaceOnScreen();

        try
        {
            SoundService.PlayReminder(_services.Settings);
        }
        catch (Exception ex)
        {
            Logger.Warn($"Reminder sound failed: {ex.Message}");
        }
    }

    private async Task HandleReminderActionAsync(PrayerOccurrence occurrence, ReminderAction action)
    {
        if (_services is null)
        {
            return;
        }

        switch (action)
        {
            case ReminderAction.Prayed:
            case ReminderAction.PrayedJumuah:
                _services.SetJumuah(occurrence, action == ReminderAction.PrayedJumuah);
                await _services.MarkPrayedAsync(occurrence,
                    retroactive: occurrence.LocalDate < _services.Schedule.TodayDate,
                    source: ConfirmationSource.Reminder);
                break;

            case ReminderAction.NotYet:
                await _services.Reminders.NotYetAsync(occurrence.Id);
                break;

            case ReminderAction.Snooze:
                await _services.Reminders.SnoozeAsync(
                    occurrence.Id, TimeSpan.FromMinutes(_services.Settings.SnoozeMinutes));
                break;

            case ReminderAction.Dismiss:
                await _services.Reminders.DismissAsync(occurrence.Id);
                break;

            case ReminderAction.MarkManually:
                OpenManualMark(occurrence);
                break;
        }
    }

    private void OpenManualMark(PrayerOccurrence occurrence)
    {
        // Let the popup finish closing before the modal editor opens.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_services is null || IsExiting)
            {
                return;
            }

            ShowShell();
            var dialog = PrayerEditDialog.Create(_shell, occurrence, _services.IsJumuah(occurrence));
            if (dialog.ShowDialog() == true)
            {
                dialog.ApplyJumuahChoice(_services, occurrence);
                _services.MarkStatus(
                    occurrence,
                    dialog.SelectedStatus,
                    dialog.Notes,
                    retroactive: true,
                    source: ConfirmationSource.Manual,
                    confirmedAt: dialog.ConfirmedAt);
            }

            // If the user cancelled or chose Unknown, release the engine's active slot so the
            // prayer keeps being offered instead of silently waiting out the popup lifetime.
            _ = _services.Reminders.Engine.ReportPopupClosedAsync(occurrence.Id);
        }), DispatcherPriority.Background);
    }

    private void CloseReminderIfShowing(long occurrenceId)
    {
        if (_popup is null || _popupOccurrenceId != occurrenceId)
        {
            return;
        }

        var popup = _popup;
        _popup = null;
        _popupOccurrenceId = null;
        try
        {
            popup.Close();
        }
        catch (Exception ex)
        {
            Logger.Warn($"Could not close reminder popup: {ex.Message}");
        }
    }

    /// <summary>
    /// Refreshes an automatic location at most once a day. Only Windows device location is
    /// re-queried: it was already approved by the user, whereas an IP lookup would mean an
    /// unattended network request and a city/manual location is an explicit user choice.
    /// </summary>
    private async Task RefreshAutomaticLocationAsync()
    {
        if (_services is null)
        {
            return;
        }

        try
        {
            var location = _services.Location;
            if (location is null
                || _services.Settings.LocationMode != LocationMode.Automatic
                || !_services.Settings.RefreshLocationDaily
                || location.Source != LocationSource.WindowsGeolocation)
            {
                return;
            }

            var lastCheck = _services.State.LastStartupCheck;
            _services.State.LastStartupCheck = _services.Now;
            if (lastCheck is { } previous && _services.Now - previous < TimeSpan.FromHours(20))
            {
                return;
            }

            var result = await _services.LocationDetection.DetectWindowsLocationAsync();
            if (!result.Success || result.Location is null)
            {
                return;
            }

            if (DistanceKm(location.Latitude, location.Longitude,
                    result.Location.Latitude, result.Location.Longitude) < 2)
            {
                return;
            }

            _services.ActivateLocation(result.Location, "Automatic location");
            Logger.Info($"Automatic location refreshed to {result.Location.DisplayName}.");
        }
        catch (Exception ex)
        {
            Logger.Warn($"Automatic location refresh failed: {ex.Message}");
        }
    }

    private static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double radius = 6371.0;
        static double Radians(double degrees) => degrees * Math.PI / 180.0;
        var dLat = Radians(lat2 - lat1);
        var dLon = Radians(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(Radians(lat1)) * Math.Cos(Radians(lat2))
                * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * radius * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>True when the previous Namaz session never recorded a clean exit. Reads the flag
    /// directly so a watchdog launch that has nothing to do stays cheap.</summary>
    private static bool PreviousSessionDied()
    {
        try
        {
            if (!File.Exists(AppPaths.DatabasePath))
            {
                return false;
            }

            return new AppStateRepository(new NamazDatabase(AppPaths.DatabasePath))
                .GetString("clean_exit") == "0";
        }
        catch (Exception ex)
        {
            Logger.Warn($"Watchdog could not read the session state: {ex.Message}");
            return false;
        }
    }

    private void RegisterExceptionHandling()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                Logger.Error("Unhandled application exception", exception);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Logger.Error("Unobserved task exception", args.Exception);
            args.SetObserved();
        };
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Logger.Error("Unhandled interface exception", e.Exception);
        e.Handled = true;

        // The reminder host runs independently of the shell, so keeping the process alive is
        // safer than letting a page bug take reminders down with it. The error is only logged:
        // an alarming popup helps nobody while reminders keep working.
    }

    internal void Restart()
    {
        if (IsExiting)
        {
            return;
        }

        if (Environment.ProcessPath is not { } executable)
        {
            MessageDialog.Show(_shell, "Namaz could not restart", "The application path is unavailable.", "OK");
            return;
        }

        ExitApp("Restart was chosen in the title bar", deliberate: true, restartExecutable: executable);
    }

    /// <param name="reason">Written to the log so an unexpected exit can be explained later.</param>
    /// <param name="deliberate">True only when the user chose to quit. Anything else leaves the
    /// session marked as not cleanly ended, so the auto-restart task restarts Namaz.</param>
    /// <param name="restartExecutable">Executable to launch after releasing the single-instance mutex.</param>
    /// <param name="updateScheduled">Whether the updater is already waiting for Namaz to exit.</param>
    private void ExitApp(string reason, bool deliberate = false, string? restartExecutable = null, bool updateScheduled = false)
    {
        if (IsExiting)
        {
            return;
        }

        IsExiting = true;
        _updateTimer?.Stop();
        if (!updateScheduled && _services is { } services && services.Settings.UpdateMode == AppUpdateMode.Automatic
            && services.Updater.TryScheduleInstall(restart: restartExecutable is not null))
        {
            restartExecutable = null;
        }

        Logger.Info($"Namaz is exiting: {reason}.");

        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.TimeChanged -= OnTimeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;

        if (_popup is { } popup)
        {
            _popup = null;
            _popupOccurrenceId = null;
            try
            {
                popup.Close();
            }
            catch (Exception ex)
            {
                Logger.Warn($"Popup cleanup failed: {ex.Message}");
            }
        }

        try
        {
            _tray?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Warn($"Tray cleanup failed: {ex.Message}");
        }

        _tray = null;

        try
        {
            _shell?.Close();
        }
        catch (Exception ex)
        {
            Logger.Warn($"Shell cleanup failed: {ex.Message}");
        }

        try
        {
            // A Windows logoff or shutdown also counts as a normal end.
            if (deliberate || _sessionEnding)
            {
                _services?.State.SetString("clean_exit", "1");
            }
        }
        catch
        {
            // Best effort only.
        }

        _services?.Dispose();
        _services = null;
        _instance?.Dispose();
        _instance = null;

        Logger.Info("Namaz exited.");
        if (restartExecutable is not null)
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(restartExecutable)
                {
                    WorkingDirectory = AppContext.BaseDirectory
                });
            }
            catch (Exception ex)
            {
                Logger.Error("Namaz could not restart", ex);
                MessageDialog.Show(null, "Namaz could not restart", "Open Namaz again from the Start menu.", "OK");
            }
        }

        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (!IsExiting)
        {
            _tray?.Dispose();
            _services?.Dispose();
            _instance?.Dispose();
        }

        base.OnExit(e);
    }
}
