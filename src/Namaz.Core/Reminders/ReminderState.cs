namespace Namaz.Core.Reminders;

public sealed class ReminderState
{
    public long OccurrenceId { get; set; }
    public DateTimeOffset? NextDueAt { get; set; }
    public DateTimeOffset? SnoozeUntil { get; set; }
    public DateTimeOffset? LastShownAt { get; set; }
    public int ReminderCount { get; set; }
    public bool Stopped { get; set; }
    public string? StopReason { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public static ReminderState Create(long occurrenceId, DateTimeOffset scheduled, DateTimeOffset now) => new()
    {
        OccurrenceId = occurrenceId,
        NextDueAt = scheduled,
        ReminderCount = 0,
        Stopped = false,
        UpdatedAt = now
    };
}

public sealed class ReminderDueEventArgs : EventArgs
{
    public required long OccurrenceId { get; init; }
    public required Domain.Prayer Prayer { get; init; }
    public required DateOnly LocalDate { get; init; }
    public required DateTimeOffset Scheduled { get; init; }
    public required int AttemptNumber { get; init; }
}
