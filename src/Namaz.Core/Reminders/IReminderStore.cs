using Namaz.Core.Domain;

namespace Namaz.Core.Reminders;

public interface IReminderStore
{
    /// <summary>Unresolved occurrences whose scheduled time is between <paramref name="sinceUtc"/>
    /// and <paramref name="nowUtc"/>.</summary>
    Task<IReadOnlyList<PrayerOccurrence>> GetUnresolvedOccurrencesAsync(
        DateTimeOffset sinceUtc,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    Task<PrayerOccurrence?> GetOccurrenceAsync(long occurrenceId, CancellationToken cancellationToken = default);

    Task<ReminderState?> GetReminderStateAsync(long occurrenceId, CancellationToken cancellationToken = default);

    Task SaveReminderStateAsync(ReminderState state, CancellationToken cancellationToken = default);

    Task MarkPrayedAsync(
        long occurrenceId,
        DateTimeOffset confirmedAtUtc,
        ConfirmationSource source,
        CancellationToken cancellationToken = default);

    Task MarkPendingAsync(long occurrenceId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    /// <summary>Returns an unanswered prayer to <c>Unknown</c> ("not recorded") without
    /// recording an outcome. Used once the prayer's window closes.</summary>
    Task MarkNotRecordedAsync(long occurrenceId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);
}
