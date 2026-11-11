using System.Windows.Threading;
using Namaz.Core.Domain;
using Namaz.Core.Reminders;
using Namaz.Core.Time;
using Namaz.Data;

namespace Namaz.App.Services;

/// <summary>
/// Drives the UI-independent reminder engine from a dispatcher timer, persists a heartbeat and
/// re-materializes today's prayers after midnight, sleep or clock changes.
/// </summary>
public sealed class ReminderHost : IDisposable
{
    private readonly ReminderEngine _engine;
    private readonly PrayerScheduleService _schedule;
    private readonly AppStateRepository _state;
    private readonly Func<Namaz.Core.Settings.AppSettings> _settings;
    private readonly IClock _clock;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly SemaphoreSlim _tickGate = new(1, 1);

    private DateOnly _lastPreparedDate;
    private DateTimeOffset _lastHeartbeatWrite = DateTimeOffset.MinValue;
    private bool _disposed;

    public ReminderHost(
        OccurrenceRepository occurrences,
        PrayerScheduleService schedule,
        AppStateRepository state,
        Func<Namaz.Core.Settings.AppSettings> settings,
        IClock clock,
        Dispatcher dispatcher)
    {
        _schedule = schedule;
        _state = state;
        _settings = settings;
        _clock = clock;
        _dispatcher = dispatcher;

        _engine = new ReminderEngine(
            occurrences,
            clock,
            () =>
            {
                var policy = _settings().ToReminderPolicy();
                return policy;
            },
            () => _schedule.Zone,
            occurrence => _schedule.WindowEndsAt(occurrence));

        _engine.ReminderDue += (_, args) => Dispatch(() => ReminderDue?.Invoke(this, args));
        _engine.ReminderWithdrawn += (_, id) => Dispatch(() => ReminderWithdrawn?.Invoke(this, id));

        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromSeconds(15)
        };
        _timer.Tick += async (_, _) => await SafeTickAsync();
    }

    public event EventHandler<ReminderDueEventArgs>? ReminderDue;

    public event EventHandler<long>? ReminderWithdrawn;

    public ReminderEngine Engine => _engine;

    public bool IsPaused => _settings().RemindersPaused;

    public DateTimeOffset? LastEvaluation { get; private set; }

    public async Task StartAsync()
    {
        PrepareDay();
        _timer.Start();
        await SafeTickAsync();
    }

    public async Task SafeTickAsync()
    {
        if (_disposed || !await _tickGate.WaitAsync(0))
        {
            return;
        }

        try
        {
            var preparedNewDay = PrepareDay();

            var paused = !_settings().RemindersEnabled || _settings().RemindersPaused;
            await _engine.SetPausedAsync(paused);
            // The tick still runs while paused: it closes popups and returns prayers whose
            // window has ended to Not recorded, without raising new reminders.
            await _engine.TickAsync();

            if (_clock.UtcNow - _lastHeartbeatWrite > TimeSpan.FromSeconds(45))
            {
                _state.LastHeartbeat = _clock.UtcNow;
                _lastHeartbeatWrite = _clock.UtcNow;
            }

            LastEvaluation = _clock.UtcNow;
            if (preparedNewDay)
            {
                EvaluationCompleted?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            Infrastructure.Logger.Error("Reminder tick failed", ex);
        }
        finally
        {
            _tickGate.Release();
        }
    }

    public event EventHandler? EvaluationCompleted;

    /// <summary>Re-checks immediately after resume, time change or user action.</summary>
    public async Task WakeAsync()
    {
        PrepareDay(force: true);
        await SafeTickAsync();
    }

    public async Task ConfirmPrayedAsync(long occurrenceId)
    {
        await _engine.ConfirmPrayedAsync(occurrenceId);
        EvaluationCompleted?.Invoke(this, EventArgs.Empty);
    }

    public async Task NotYetAsync(long occurrenceId)
    {
        await _engine.NotYetAsync(occurrenceId);
        EvaluationCompleted?.Invoke(this, EventArgs.Empty);
    }

    public async Task SnoozeAsync(long occurrenceId, TimeSpan duration)
    {
        await _engine.SnoozeAsync(occurrenceId, duration);
        EvaluationCompleted?.Invoke(this, EventArgs.Empty);
    }

    public async Task DismissAsync(long occurrenceId)
    {
        await _engine.DismissAsync(occurrenceId);
        EvaluationCompleted?.Invoke(this, EventArgs.Empty);
    }

    public async Task NotifyResolvedAsync(long occurrenceId)
    {
        await _engine.NotifyOccurrenceResolvedAsync(occurrenceId);
        EvaluationCompleted?.Invoke(this, EventArgs.Empty);
    }

    public async Task SetPausedAsync(bool paused)
    {
        await _engine.SetPausedAsync(paused);
        EvaluationCompleted?.Invoke(this, EventArgs.Empty);
    }

    private bool PrepareDay(bool force = false)
    {
        if (_schedule.Location is null)
        {
            return false;
        }

        var today = _schedule.TodayDate;
        if (!force && today == _lastPreparedDate)
        {
            return false;
        }

        _lastPreparedDate = today;
        _schedule.EnsureDate(today);
        return true;
    }

    private void Dispatch(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _dispatcher.BeginInvoke(action);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _engine.Dispose();
        _tickGate.Dispose();
    }
}
