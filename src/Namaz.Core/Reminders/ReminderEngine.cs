using Namaz.Core.Domain;
using Namaz.Core.Time;

namespace Namaz.Core.Reminders;

/// <summary>
/// The reminder state machine. It has no UI or database dependencies; the host supplies a store
/// and clock, calls <see cref="TickAsync"/> on its own timer, and presents popups in response to
/// <see cref="ReminderDue"/>. All decisions are persisted, so a restart or a failed UI cannot
/// lose track of which prayer still needs a reminder.
/// </summary>
public sealed class ReminderEngine : IDisposable
{
    private static readonly TimeSpan MaxPopupLifetime = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan LookBackWindow = TimeSpan.FromDays(10);

    // The longest possible on-time window is Isha → next Fajr, well under this.
    private static readonly TimeSpan LongestWindow = TimeSpan.FromHours(36);

    private readonly IReminderStore _store;
    private readonly IClock _clock;
    private readonly Func<ReminderPolicy> _policyProvider;
    private readonly Func<TimeZoneInfo> _timeZoneProvider;
    private readonly Func<PrayerOccurrence, DateTimeOffset?> _windowEndProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private long? _activeOccurrenceId;
    private DateTimeOffset _activeSince;
    private bool _paused;
    private bool _disposed;

    public ReminderEngine(
        IReminderStore store,
        IClock clock,
        Func<ReminderPolicy> policyProvider,
        Func<TimeZoneInfo> timeZoneProvider,
        Func<PrayerOccurrence, DateTimeOffset?> windowEndProvider)
    {
        _store = store;
        _clock = clock;
        _policyProvider = policyProvider;
        _timeZoneProvider = timeZoneProvider;
        _windowEndProvider = windowEndProvider;
    }

    public event EventHandler<ReminderDueEventArgs>? ReminderDue;

    public event EventHandler<long>? ReminderWithdrawn;

    public long? ActiveOccurrenceId => _activeOccurrenceId;

    public bool IsPaused => _paused;

    /// <summary>
    /// Evaluates persisted state and raises at most one reminder. Safe to call frequently;
    /// all timing comes from persisted NextDue values, not from elapsed timer ticks.
    /// </summary>
    public async Task TickAsync(CancellationToken cancellationToken = default)
    {
        ReminderDueEventArgs? due = null;
        long? withdraw = null;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var policy = _policyProvider();
            var now = _clock.UtcNow;

            var zone = _timeZoneProvider();
            var occurrences = await _store
                .GetUnresolvedOccurrencesAsync(now - LookBackWindow, now, cancellationToken)
                .ConfigureAwait(false);

            // A prayer is only reminded while its own window is open. When the next prayer
            // starts, the earlier one is no longer offered and is left as Not recorded —
            // never auto-missed — so it can still be recorded manually later.
            var windowEnds = new Dictionary<long, DateTimeOffset?>();

            bool WindowClosed(PrayerOccurrence occurrence)
            {
                if (occurrence.Scheduled < now - LongestWindow)
                {
                    return true;
                }

                if (!windowEnds.TryGetValue(occurrence.Id, out var end))
                {
                    end = _windowEndProvider(occurrence);
                    windowEnds[occurrence.Id] = end;
                }

                return end is { } windowEnd && now >= windowEnd;
            }

            foreach (var occurrence in occurrences)
            {
                if (occurrence.Status == PrayerStatus.Pending && WindowClosed(occurrence))
                {
                    await _store.MarkNotRecordedAsync(occurrence.Id, now, cancellationToken).ConfigureAwait(false);
                    occurrence.Status = PrayerStatus.Unknown;
                }
            }

            if (_paused || !policy.Enabled)
            {
                withdraw = TakeActive();
            }
            else
            {
                var activeIsValid = false;
                if (_activeOccurrenceId is { } activeId)
                {
                    var active = occurrences.FirstOrDefault(o => o.Id == activeId);
                    if (active is not null && active.Scheduled <= now && policy.IsEnabledFor(active.Prayer) &&
                        now - _activeSince <= MaxPopupLifetime && !WindowClosed(active))
                    {
                        activeIsValid = true;
                    }
                    else
                    {
                        withdraw = TakeActive();
                    }
                }

                if (!activeIsValid)
                {
                    var localNow = TimeZoneInfo.ConvertTime(now, zone);
                    var quiet = policy.IsQuietAt(localNow);
                    var candidates = new List<Candidate>();

                    if (!quiet)
                    {
                        foreach (var occurrence in occurrences)
                        {
                            if (!policy.IsEnabledFor(occurrence.Prayer) || occurrence.Scheduled > now)
                            {
                                continue;
                            }

                            if (WindowClosed(occurrence))
                            {
                                continue;
                            }

                            var state = await _store.GetReminderStateAsync(occurrence.Id, cancellationToken).ConfigureAwait(false)
                                        ?? ReminderState.Create(occurrence.Id, occurrence.Scheduled, now);

                            if (state.Stopped)
                            {
                                continue;
                            }

                            if (state.SnoozeUntil is { } snooze && snooze > now)
                            {
                                continue;
                            }

                            var dueAt = state.NextDueAt ?? occurrence.Scheduled;
                            if (dueAt > now)
                            {
                                continue;
                            }

                            candidates.Add(new Candidate(occurrence, state, dueAt));
                        }
                    }

                    if (candidates.Count > 0)
                    {
                        var pick = candidates
                            .OrderBy(c => c.Occurrence.Scheduled)
                            .ThenBy(c => (int)c.Occurrence.Prayer)
                            .First();

                        pick.State.NextDueAt = now.AddMinutes(policy.IntervalMinutes);
                        pick.State.LastShownAt = now;
                        pick.State.ReminderCount++;
                        pick.State.SnoozeUntil = null;
                        pick.State.Stopped = false;
                        pick.State.UpdatedAt = now;
                        await _store.SaveReminderStateAsync(pick.State, cancellationToken).ConfigureAwait(false);

                        _activeOccurrenceId = pick.Occurrence.Id;
                        _activeSince = now;

                        due = new ReminderDueEventArgs
                        {
                            OccurrenceId = pick.Occurrence.Id,
                            Prayer = pick.Occurrence.Prayer,
                            LocalDate = pick.Occurrence.LocalDate,
                            Scheduled = pick.Occurrence.Scheduled,
                            AttemptNumber = pick.State.ReminderCount
                        };
                    }
                }
            }
        }
        finally
        {
            _gate.Release();
        }

        if (withdraw is { } id)
        {
            ReminderWithdrawn?.Invoke(this, id);
        }

        if (due is not null)
        {
            ReminderDue?.Invoke(this, due);
        }
    }

    public async Task ConfirmPrayedAsync(
        long occurrenceId,
        DateTimeOffset? confirmedAtUtc = null,
        ConfirmationSource source = ConfirmationSource.Reminder,
        CancellationToken cancellationToken = default)
    {
        long? withdraw = null;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _clock.UtcNow;
            await _store.MarkPrayedAsync(occurrenceId, confirmedAtUtc ?? now, source, cancellationToken)
                .ConfigureAwait(false);
            await StopStateAsync(occurrenceId, "Prayed", cancellationToken).ConfigureAwait(false);
            withdraw = TakeActive(occurrenceId);
        }
        finally
        {
            _gate.Release();
        }

        Notify(withdraw);
    }

    /// <summary>User answered "Not Yet". The prayer is explicitly pending, not missed.</summary>
    public async Task NotYetAsync(long occurrenceId, CancellationToken cancellationToken = default)
    {
        long? withdraw = null;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _clock.UtcNow;
            var policy = _policyProvider();
            await _store.MarkPendingAsync(occurrenceId, now, cancellationToken).ConfigureAwait(false);

            var state = await _store.GetReminderStateAsync(occurrenceId, cancellationToken).ConfigureAwait(false)
                        ?? new ReminderState { OccurrenceId = occurrenceId, UpdatedAt = now };
            state.NextDueAt = now.AddMinutes(policy.IntervalMinutes);
            state.SnoozeUntil = null;
            state.Stopped = false;
            state.StopReason = null;
            state.UpdatedAt = now;
            await _store.SaveReminderStateAsync(state, cancellationToken).ConfigureAwait(false);

            withdraw = TakeActive(occurrenceId);
        }
        finally
        {
            _gate.Release();
        }

        Notify(withdraw);
    }

    public async Task SnoozeAsync(long occurrenceId, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        long? withdraw = null;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _clock.UtcNow;
            var until = now.Add(duration);
            var state = await _store.GetReminderStateAsync(occurrenceId, cancellationToken).ConfigureAwait(false)
                        ?? new ReminderState { OccurrenceId = occurrenceId, UpdatedAt = now };
            state.SnoozeUntil = until;
            state.NextDueAt = until;
            state.Stopped = false;
            state.StopReason = null;
            state.UpdatedAt = now;
            await _store.SaveReminderStateAsync(state, cancellationToken).ConfigureAwait(false);

            withdraw = TakeActive(occurrenceId);
        }
        finally
        {
            _gate.Release();
        }

        Notify(withdraw);
    }

    /// <summary>
    /// Closing the popup never records a prayer. Depending on settings it either schedules the
    /// next attempt or stops reminding for this instance while leaving it unrecorded.
    /// </summary>
    public async Task DismissAsync(long occurrenceId, CancellationToken cancellationToken = default)
    {
        long? withdraw = null;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _clock.UtcNow;
            var policy = _policyProvider();
            var state = await _store.GetReminderStateAsync(occurrenceId, cancellationToken).ConfigureAwait(false)
                        ?? new ReminderState { OccurrenceId = occurrenceId, UpdatedAt = now };

            if (policy.ContinueAfterDismiss)
            {
                state.NextDueAt = now.AddMinutes(policy.IntervalMinutes);
                state.Stopped = false;
            }
            else
            {
                state.Stopped = true;
                state.StopReason = "Dismissed";
            }

            state.UpdatedAt = now;
            await _store.SaveReminderStateAsync(state, cancellationToken).ConfigureAwait(false);
            withdraw = TakeActive(occurrenceId);
        }
        finally
        {
            _gate.Release();
        }

        Notify(withdraw);
    }

    /// <summary>Clears the active popup without changing persisted state. Used when the
    /// presenter closes a window because its occurrence was resolved elsewhere.</summary>
    public async Task NotifyOccurrenceResolvedAsync(long occurrenceId, CancellationToken cancellationToken = default)
    {
        long? withdraw = null;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopStateAsync(occurrenceId, "Resolved elsewhere", cancellationToken).ConfigureAwait(false);
            withdraw = TakeActive(occurrenceId);
        }
        finally
        {
            _gate.Release();
        }

        Notify(withdraw);
    }

    public async Task ReportPopupClosedAsync(long occurrenceId, CancellationToken cancellationToken = default)
    {
        long? withdraw = null;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            withdraw = TakeActive(occurrenceId);
        }
        finally
        {
            _gate.Release();
        }

        Notify(withdraw);
    }

    public async Task SetPausedAsync(bool paused)
    {
        long? withdraw = null;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _paused = paused;
            if (paused)
            {
                withdraw = TakeActive();
            }
        }
        finally
        {
            _gate.Release();
        }

        Notify(withdraw);
    }

    private async Task StopStateAsync(long occurrenceId, string reason, CancellationToken cancellationToken)
    {
        var state = await _store.GetReminderStateAsync(occurrenceId, cancellationToken).ConfigureAwait(false)
                    ?? new ReminderState { OccurrenceId = occurrenceId, UpdatedAt = _clock.UtcNow };
        state.Stopped = true;
        state.NextDueAt = null;
        state.SnoozeUntil = null;
        state.StopReason = reason;
        state.UpdatedAt = _clock.UtcNow;
        await _store.SaveReminderStateAsync(state, cancellationToken).ConfigureAwait(false);
    }

    private long? TakeActive(long? onlyIf = null)
    {
        if (_activeOccurrenceId is null)
        {
            return null;
        }

        if (onlyIf is { } expected && _activeOccurrenceId != expected)
        {
            return null;
        }

        var id = _activeOccurrenceId.Value;
        _activeOccurrenceId = null;
        return id;
    }

    private void Notify(long? occurrenceId)
    {
        if (occurrenceId is { } id)
        {
            ReminderWithdrawn?.Invoke(this, id);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
    }

    private sealed record Candidate(PrayerOccurrence Occurrence, ReminderState State, DateTimeOffset DueAt);
}
