using Namaz.Core.Domain;

namespace Namaz.Core.Analytics;

public sealed record StatisticsFilter(DateOnly From, DateOnly To, Prayer? Prayer = null)
{
    public static StatisticsFilter LastDays(int days, DateOnly today, Prayer? prayer = null)
        => new(today.AddDays(-(days - 1)), today, prayer);
}

public sealed class PrayerCounts
{
    public int Total { get; init; }
    public int Prayed { get; init; }
    public int Missed { get; init; }
    public int Qaza { get; init; }
    public int Pending { get; init; }
    public int Unknown { get; init; }

    public int Recorded => Prayed + Missed + Qaza;

    public double ConsistencyPercent => Recorded == 0 ? 0 : Math.Round(Prayed * 100.0 / Recorded, 1);
}

public sealed class DayStatistics
{
    public required DateOnly Date { get; init; }
    public int Total { get; init; }
    public int Prayed { get; init; }
    public int Missed { get; init; }
    public int Qaza { get; init; }
    public int Pending { get; init; }
    public int Unknown { get; init; }
    public double Percent => Total == 0 ? 0 : Math.Round(Prayed * 100.0 / Total, 1);
    public bool IsComplete => Total >= 5 && Prayed == Total;
}

public sealed class PrayerStatistics
{
    public required StatisticsFilter Filter { get; init; }
    public PrayerCounts Overall { get; init; } = new();
    public IReadOnlyDictionary<Prayer, PrayerCounts> ByPrayer { get; init; } = new Dictionary<Prayer, PrayerCounts>();
    public IReadOnlyList<DayStatistics> Days { get; init; } = Array.Empty<DayStatistics>();
    public int CurrentStreak { get; init; }
    public int LongestStreak { get; init; }
    public double CompletionRate => Overall.ConsistencyPercent;
    public double OverallRate => Overall.Total == 0 ? 0 : Math.Round(Overall.Prayed * 100.0 / Overall.Total, 1);

    public static PrayerStatistics Calculate(
        IEnumerable<PrayerOccurrence> occurrences,
        StatisticsFilter filter,
        DateOnly today)
    {
        // Optional entries such as Tahajjud are recorded but never counted in consistency
        // figures or streaks, which stay defined by the five obligatory prayers.
        var filtered = occurrences
            .Where(o => o.LocalDate >= filter.From && o.LocalDate <= filter.To)
            .Where(o => filter.Prayer is { } prayer ? o.Prayer == prayer : o.Prayer.IsObligatory())
            .ToList();

        var grouped = filtered
            .GroupBy(o => o.LocalDate)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var items = g.ToList();
                return new DayStatistics
                {
                    Date = g.Key,
                    Total = items.Count,
                    Prayed = items.Count(o => o.Status == PrayerStatus.Prayed),
                    Missed = items.Count(o => o.Status == PrayerStatus.Missed),
                    Qaza = items.Count(o => o.Status == PrayerStatus.Qaza),
                    Pending = items.Count(o => o.Status == PrayerStatus.Pending),
                    Unknown = items.Count(o => o.Status == PrayerStatus.Unknown)
                };
            })
            .ToList();

        var overall = ToCounts(filtered);
        var byPrayer = PrayerExtensions.Obligatory.ToDictionary(
            prayer => prayer,
            prayer => filter.Prayer is not null && filter.Prayer != prayer
                ? new PrayerCounts()
                : ToCounts(filtered.Where(o => o.Prayer == prayer)));

        var (current, longest) = filter.Prayer is null
            ? CalculateDayStreaks(grouped, today)
            : (0, 0);

        return new PrayerStatistics
        {
            Filter = filter,
            Overall = overall,
            ByPrayer = byPrayer,
            Days = grouped,
            CurrentStreak = current,
            LongestStreak = longest
        };
    }

    private static PrayerCounts ToCounts(IEnumerable<PrayerOccurrence> source)
    {
        var items = source as IReadOnlyCollection<PrayerOccurrence> ?? source.ToList();
        return new PrayerCounts
        {
            Total = items.Count,
            Prayed = items.Count(o => o.Status == PrayerStatus.Prayed),
            Missed = items.Count(o => o.Status == PrayerStatus.Missed),
            Qaza = items.Count(o => o.Status == PrayerStatus.Qaza),
            Pending = items.Count(o => o.Status == PrayerStatus.Pending),
            Unknown = items.Count(o => o.Status == PrayerStatus.Unknown)
        };
    }

    /// <summary>A streak day is a day with all five obligatory prayers recorded as Prayed.
    /// An in-progress today does not break the current streak, but a Qaza or missed prayer does.</summary>
    private static (int Current, int Longest) CalculateDayStreaks(
        IReadOnlyList<DayStatistics> days,
        DateOnly today)
    {
        var completeDates = days.Where(d => d.IsComplete).Select(d => d.Date).ToHashSet();

        var longest = 0;
        var run = 0;
        DateOnly? previous = null;
        foreach (var date in completeDates.OrderBy(d => d))
        {
            run = previous is { } prev && date == prev.AddDays(1) ? run + 1 : 1;
            longest = Math.Max(longest, run);
            previous = date;
        }

        // A Qaza or missed prayer means that day can no longer be complete, so the streak ends
        // now rather than when the day is over. A merely unanswered prayer does not.
        var todayStats = days.FirstOrDefault(d => d.Date == today);
        if (todayStats is not null && (todayStats.Qaza > 0 || todayStats.Missed > 0))
        {
            return (0, longest);
        }

        var cursor = completeDates.Contains(today) ? today : today.AddDays(-1);
        var current = 0;
        while (completeDates.Contains(cursor))
        {
            current++;
            cursor = cursor.AddDays(-1);
        }

        return (current, longest);
    }
}
