using Namaz.Core.Domain;
using Namaz.Core.Reminders;
using Namaz.Core.Time;
using Xunit;

namespace Namaz.Core.Tests;

public class ReminderEngineTests
{
    private sealed class FakeStore : IReminderStore
    {
        public List<PrayerOccurrence> Occurrences { get; } = new();
        public Dictionary<long, ReminderState> States { get; } = new();
        public Dictionary<long, DateTimeOffset> PrayedAt { get; } = new();

        public Task<IReadOnlyList<PrayerOccurrence>> GetUnresolvedOccurrencesAsync(DateTimeOffset sinceUtc, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<PrayerOccurrence> result = Occurrences
                .Where(o => o.IsUnresolved && o.Scheduled <= nowUtc && o.Scheduled >= sinceUtc)
                .OrderBy(o => o.Scheduled)
                .ToList();
            return Task.FromResult(result);
        }

        public Task<PrayerOccurrence?> GetOccurrenceAsync(long occurrenceId, CancellationToken cancellationToken = default)
            => Task.FromResult(Occurrences.FirstOrDefault(o => o.Id == occurrenceId));

        public Task<ReminderState?> GetReminderStateAsync(long occurrenceId, CancellationToken cancellationToken = default)
            => Task.FromResult(States.TryGetValue(occurrenceId, out var state) ? state : null);

        public Task SaveReminderStateAsync(ReminderState state, CancellationToken cancellationToken = default)
        {
            States[state.OccurrenceId] = state;
            return Task.CompletedTask;
        }

        public Task MarkPrayedAsync(long occurrenceId, DateTimeOffset confirmedAtUtc, ConfirmationSource source, CancellationToken cancellationToken = default)
        {
            var occurrence = Occurrences.First(o => o.Id == occurrenceId);
            occurrence.Status = PrayerStatus.Prayed;
            occurrence.ConfirmedAt = confirmedAtUtc;
            occurrence.ConfirmationSource = source;
            PrayedAt[occurrenceId] = confirmedAtUtc;
            return Task.CompletedTask;
        }

        public Task MarkPendingAsync(long occurrenceId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            var occurrence = Occurrences.First(o => o.Id == occurrenceId);
            if (occurrence.IsUnresolved)
            {
                occurrence.Status = PrayerStatus.Pending;
            }
            return Task.CompletedTask;
        }

        public Task MarkNotRecordedAsync(long occurrenceId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            var occurrence = Occurrences.First(o => o.Id == occurrenceId);
            if (occurrence.IsUnresolved)
            {
                occurrence.Status = PrayerStatus.Unknown;
                occurrence.ConfirmedAt = null;
                occurrence.ConfirmationSource = ConfirmationSource.None;
            }
            return Task.CompletedTask;
        }
    }

    private sealed class Harness
    {
        public FakeStore Store { get; } = new();
        public FixedClock Clock { get; }
        public ReminderEngine Engine { get; }
        public ReminderPolicy Policy { get; set; }
        public List<ReminderDueEventArgs> Raised { get; } = new();
        public List<long> Withdrawn { get; } = new();
        public Func<PrayerOccurrence, DateTimeOffset?> WindowEndProvider { get; set; }

        public Harness(DateTimeOffset now, ReminderPolicy? policy = null)
        {
            Clock = new FixedClock(now);
            Policy = policy ?? new ReminderPolicy
            {
                Enabled = true,
                IntervalMinutes = 2,
                SnoozeMinutes = 10,
                ContinueAfterDismiss = true,
                PrayerEnabled = new[] { true, true, true, true, true }
            };

            WindowEndProvider = occurrence => Store.Occurrences
                .Where(o => o.Prayer.IsObligatory() && o.Scheduled > occurrence.Scheduled)
                .OrderBy(o => o.Scheduled)
                .Select(o => (DateTimeOffset?)o.Scheduled)
                .FirstOrDefault();

            Engine = new ReminderEngine(Store, Clock, () => Policy, () => TimeZoneInfo.Utc,
                o => WindowEndProvider(o));
            Engine.ReminderDue += (_, e) => Raised.Add(e);
            Engine.ReminderWithdrawn += (_, id) => Withdrawn.Add(id);
        }

        public PrayerOccurrence Add(Prayer prayer, DateTimeOffset scheduled, long id, PrayerStatus status = PrayerStatus.Unknown)
        {
            var occurrence = new PrayerOccurrence
            {
                Id = id,
                LocalDate = DateOnly.FromDateTime(scheduled.UtcDateTime),
                Prayer = prayer,
                Scheduled = scheduled,
                ScheduledLocalText = scheduled.ToString("yyyy-MM-dd HH:mm"),
                Status = status,
                Location = new GeoLocation
                {
                    City = "Test",
                    Latitude = 24.86,
                    Longitude = 67.01,
                    TimeZoneId = "UTC"
                }
            };
            Store.Occurrences.Add(occurrence);
            return occurrence;
        }
    }

    private static readonly DateTimeOffset Now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task DuePrayer_RaisesOnlyOnePopupWhileActive()
    {
        var h = new Harness(Now);
        h.Add(Prayer.Fajr, Now.AddMinutes(-30), 1);

        await h.Engine.TickAsync();
        await h.Engine.TickAsync();

        var due = Assert.Single(h.Raised);
        Assert.Equal(Prayer.Fajr, due.Prayer);
        Assert.Equal(1, due.AttemptNumber);
    }

    [Fact]
    public async Task FuturePrayer_DoesNotRaise()
    {
        var h = new Harness(Now);
        h.Add(Prayer.Dhuhr, Now.AddMinutes(1), 1);

        await h.Engine.TickAsync();

        Assert.Empty(h.Raised);
    }

    [Fact]
    public async Task NotYet_KeepsPrayerUnresolvedAndRepeatsAfterInterval()
    {
        var h = new Harness(Now);
        var occ = h.Add(Prayer.Fajr, Now.AddMinutes(-10), 1);
        await h.Engine.TickAsync();
        await h.Engine.NotYetAsync(occ.Id);

        Assert.Equal(PrayerStatus.Pending, occ.Status);
        Assert.Equal(1, h.Withdrawn.Count);

        h.Clock.UtcNow = Now.AddMinutes(1);
        await h.Engine.TickAsync();
        Assert.Single(h.Raised);

        h.Clock.UtcNow = Now.AddMinutes(2);
        await h.Engine.TickAsync();
        Assert.Equal(2, h.Raised.Count);
        Assert.Equal(2, h.Raised[1].AttemptNumber);
    }

    [Fact]
    public async Task Yes_StopsRemindersAndRecordsPrayer()
    {
        var h = new Harness(Now);
        var occ = h.Add(Prayer.Asr, Now.AddMinutes(-5), 3);
        await h.Engine.TickAsync();
        await h.Engine.ConfirmPrayedAsync(occ.Id);

        Assert.Equal(PrayerStatus.Prayed, occ.Status);
        Assert.Equal(ConfirmationSource.Reminder, occ.ConfirmationSource);
        Assert.Equal(Now, h.Store.PrayedAt[occ.Id]);

        h.Clock.UtcNow = Now.AddHours(2);
        await h.Engine.TickAsync();
        Assert.Single(h.Raised);
    }

    [Fact]
    public async Task ConfirmingOnePrayer_DoesNotAffectAnother()
    {
        var h = new Harness(Now);
        var fajr = h.Add(Prayer.Fajr, Now.AddHours(-2), 1);
        var dhuhr = h.Add(Prayer.Dhuhr, Now.AddMinutes(-10), 2);

        await h.Engine.TickAsync();
        await h.Engine.ConfirmPrayedAsync(fajr.Id);
        h.Clock.UtcNow = Now.AddMinutes(1);
        await h.Engine.TickAsync();

        Assert.Equal(PrayerStatus.Prayed, fajr.Status);
        Assert.Equal(PrayerStatus.Unknown, dhuhr.Status);
        Assert.Contains(h.Raised, e => e.OccurrenceId == dhuhr.Id);
    }

    [Fact]
    public async Task Snooze_DelaysReminderWithoutChangingStatus()
    {
        var h = new Harness(Now);
        var occ = h.Add(Prayer.Isha, Now.AddMinutes(-1), 5);
        await h.Engine.TickAsync();
        await h.Engine.SnoozeAsync(occ.Id, TimeSpan.FromMinutes(10));

        h.Clock.UtcNow = Now.AddMinutes(5);
        await h.Engine.TickAsync();
        Assert.Single(h.Raised);

        h.Clock.UtcNow = Now.AddMinutes(10);
        await h.Engine.TickAsync();
        Assert.Equal(2, h.Raised.Count);
        Assert.Equal(PrayerStatus.Unknown, occ.Status);
    }

    [Fact]
    public async Task DismissingPopup_DoesNotRecordPrayer()
    {
        var h = new Harness(Now, new ReminderPolicy
        {
            Enabled = true,
            IntervalMinutes = 2,
            ContinueAfterDismiss = false,
            PrayerEnabled = new[] { true, true, true, true, true }
        });
        var occ = h.Add(Prayer.Maghrib, Now.AddMinutes(-1), 4);
        await h.Engine.TickAsync();
        await h.Engine.DismissAsync(occ.Id);

        h.Clock.UtcNow = Now.AddHours(1);
        await h.Engine.TickAsync();

        Assert.Equal(PrayerStatus.Unknown, occ.Status);
        Assert.Single(h.Raised);
        Assert.True(h.Store.States[occ.Id].Stopped);
    }

    [Fact]
    public async Task Dismiss_WithContinueAfterDismiss_RemindsAgainLater()
    {
        var h = new Harness(Now);
        var occ = h.Add(Prayer.Maghrib, Now.AddMinutes(-1), 4);
        await h.Engine.TickAsync();
        await h.Engine.DismissAsync(occ.Id);

        h.Clock.UtcNow = Now.AddMinutes(2);
        await h.Engine.TickAsync();

        Assert.Equal(2, h.Raised.Count);
        Assert.Equal(PrayerStatus.Unknown, occ.Status);
    }

    [Fact]
    public async Task QuietHours_SuppressReminders()
    {
        var h = new Harness(Now, new ReminderPolicy
        {
            Enabled = true,
            IntervalMinutes = 2,
            QuietHoursEnabled = true,
            QuietStartMinuteOfDay = 11 * 60,
            QuietEndMinuteOfDay = 13 * 60,
            PrayerEnabled = new[] { true, true, true, true, true }
        });
        h.Add(Prayer.Dhuhr, Now.AddMinutes(-5), 1);

        await h.Engine.TickAsync();
        Assert.Empty(h.Raised);

        h.Clock.UtcNow = Now.AddHours(2);
        await h.Engine.TickAsync();
        Assert.Single(h.Raised);
    }

    [Fact]
    public async Task OvernightQuietHours_AreHandled()
    {
        var policy = new ReminderPolicy
        {
            QuietHoursEnabled = true,
            QuietStartMinuteOfDay = 22 * 60,
            QuietEndMinuteOfDay = 5 * 60
        };

        Assert.True(policy.IsQuietAt(new DateTimeOffset(2026, 11, 10, 23, 0, 0, TimeSpan.Zero)));
        Assert.True(policy.IsQuietAt(new DateTimeOffset(2026, 11, 10, 2, 0, 0, TimeSpan.Zero)));
        Assert.False(policy.IsQuietAt(new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public async Task Pause_SuppressesRemindersAndClosesActivePopup()
    {
        var h = new Harness(Now);
        h.Add(Prayer.Fajr, Now.AddMinutes(-1), 1);
        await h.Engine.TickAsync();
        await h.Engine.SetPausedAsync(true);

        h.Clock.UtcNow = Now.AddMinutes(5);
        await h.Engine.TickAsync();

        Assert.Single(h.Raised);
        Assert.Single(h.Withdrawn);
        Assert.True(h.Engine.IsPaused);
    }

    [Fact]
    public async Task RespectsIndividualPrayerToggles()
    {
        var h = new Harness(Now, new ReminderPolicy
        {
            Enabled = true,
            IntervalMinutes = 2,
            PrayerEnabled = new[] { false, true, true, true, true }
        });
        h.Add(Prayer.Fajr, Now.AddMinutes(-5), 1);

        await h.Engine.TickAsync();

        Assert.Empty(h.Raised);
    }

    [Fact]
    public async Task OverduePrayerFromYesterday_IsNotRemindedAfterItsWindow()
    {
        var h = new Harness(Now);
        h.Add(Prayer.Isha, Now.AddDays(-1), 1);
        h.Add(Prayer.Fajr, Now.AddHours(-3), 2, PrayerStatus.Prayed);

        await h.Engine.TickAsync();
        h.Clock.UtcNow = Now.AddMinutes(10);
        await h.Engine.TickAsync();

        Assert.Empty(h.Raised);
    }

    [Fact]
    public async Task Prayer_IsRemindedWhileItsWindowIsOpen()
    {
        var h = new Harness(Now);
        h.Add(Prayer.Asr, Now.AddMinutes(-30), 3);
        h.Add(Prayer.Maghrib, Now.AddHours(2), 4);

        await h.Engine.TickAsync();

        var due = Assert.Single(h.Raised);
        Assert.Equal(Prayer.Asr, due.Prayer);
    }

    [Fact]
    public async Task Prayer_IsNotRemindedOnceTheNextPrayerHasStarted()
    {
        var h = new Harness(Now);
        var asr = h.Add(Prayer.Asr, Now.AddHours(-3), 3);
        h.Add(Prayer.Maghrib, Now.AddMinutes(-5), 4, PrayerStatus.Prayed);

        await h.Engine.TickAsync();

        Assert.Empty(h.Raised);
        Assert.Equal(PrayerStatus.Unknown, asr.Status);
    }

    [Fact]
    public async Task PendingPrayer_ReturnsToNotRecordedWhenItsWindowCloses()
    {
        var h = new Harness(Now);
        var asr = h.Add(Prayer.Asr, Now.AddHours(-2), 3, PrayerStatus.Pending);
        h.Add(Prayer.Maghrib, Now.AddMinutes(-5), 4, PrayerStatus.Prayed);

        await h.Engine.TickAsync();

        Assert.Equal(PrayerStatus.Unknown, asr.Status);
        Assert.Empty(h.Raised);
    }

    [Fact]
    public async Task ActivePopup_IsWithdrawnWhenItsWindowCloses()
    {
        var h = new Harness(Now);
        h.Add(Prayer.Asr, Now.AddMinutes(-25), 3);
        h.Add(Prayer.Maghrib, Now.AddMinutes(5), 4);

        await h.Engine.TickAsync();
        Assert.Single(h.Raised);

        h.Clock.UtcNow = Now.AddMinutes(6);
        await h.Engine.TickAsync();

        Assert.Single(h.Withdrawn);
        Assert.Contains(h.Raised, e => e.Prayer == Prayer.Maghrib);
        Assert.DoesNotContain(h.Raised, e => e.Prayer == Prayer.Asr && e.AttemptNumber > 1);
    }

    [Fact]
    public void RecoveryPlanner_OnlyIncludesOfflineWindow()
    {
        var lastHeartbeat = Now.AddDays(-2);
        var occurrences = new[]
        {
            MakeOccurrence(1, Prayer.Fajr, Now.AddDays(-3), PrayerStatus.Unknown),
            MakeOccurrence(2, Prayer.Dhuhr, Now.AddDays(-1), PrayerStatus.Unknown),
            MakeOccurrence(3, Prayer.Asr, Now.AddDays(-1).AddHours(2), PrayerStatus.Pending),
            MakeOccurrence(4, Prayer.Maghrib, Now.AddDays(-1).AddHours(4), PrayerStatus.Prayed),
            MakeOccurrence(5, Prayer.Isha, Now.AddHours(1), PrayerStatus.Unknown)
        };

        var result = RecoveryPlanner.FindRecoverable(occurrences, lastHeartbeat, Now);

        Assert.Equal(new long[] { 2, 3 }, result.Select(o => o.Id).ToArray());
    }

    [Fact]
    public void RecoveryPlanner_EmptyOnFirstRun()
    {
        var occurrences = new[]
        {
            MakeOccurrence(1, Prayer.Fajr, Now.AddHours(-1), PrayerStatus.Unknown)
        };

        Assert.Empty(RecoveryPlanner.FindRecoverable(occurrences, null, Now));
    }

    [Fact]
    public void RecoveryStartDate_ShortRestart_DoesNotLookBackDays()
    {
        var start = RecoveryPlanner.RecoveryStartDate(Now.AddMinutes(-3), Now, TimeZoneInfo.Utc);

        Assert.Equal(DateOnly.FromDateTime(Now.UtcDateTime), start);
    }

    [Fact]
    public void RecoveryStartDate_OfflineForDays_StartsAtLastHeartbeat()
    {
        var heartbeat = Now.AddDays(-2).AddHours(-3);

        var start = RecoveryPlanner.RecoveryStartDate(heartbeat, Now, TimeZoneInfo.Utc);

        Assert.Equal(DateOnly.FromDateTime(heartbeat.AddMinutes(-30).UtcDateTime), start);
    }

    [Fact]
    public void RecoveryStartDate_OfflineLongerThanLookback_IsCapped()
    {
        var start = RecoveryPlanner.RecoveryStartDate(Now.AddDays(-30), Now, TimeZoneInfo.Utc);

        Assert.Equal(DateOnly.FromDateTime(Now.AddDays(-7).UtcDateTime), start);
    }

    private static PrayerOccurrence MakeOccurrence(long id, Prayer prayer, DateTimeOffset scheduled, PrayerStatus status)
        => new()
        {
            Id = id,
            Prayer = prayer,
            LocalDate = DateOnly.FromDateTime(scheduled.UtcDateTime),
            Scheduled = scheduled,
            Status = status,
            Location = new GeoLocation
            {
                City = "Test",
                Latitude = 24.86,
                Longitude = 67.01,
                TimeZoneId = "UTC"
            }
        };
}
