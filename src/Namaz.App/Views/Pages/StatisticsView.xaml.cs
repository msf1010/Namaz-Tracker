using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.Core.Analytics;
using Namaz.Core.Domain;

namespace Namaz.App.Views.Pages;

public partial class StatisticsView : UserControl, IPageView
{
    private readonly AppServices _services;
    private readonly ShellWindow _shell;
    private string _range = "30";
    private bool _ready;

    public StatisticsView(AppServices services, ShellWindow shell)
    {
        _services = services;
        _shell = shell;
        InitializeComponent();

        ThemeManager.ThemeApplied += (_, _) => Refresh();
        _ready = true;
        Refresh();
    }

    public void Refresh()
    {
        if (!_ready)
        {
            return;
        }

        var today = _services.Schedule.TodayDate;
        var (from, to) = ResolveRange(today);

        var now = _services.Now;
        var records = _services.Occurrences.GetRange(from, to).Where(record => record.Scheduled <= now);
        var filter = new StatisticsFilter(from, to);
        var stats = PrayerStatistics.Calculate(records, filter, today);

        RangeLabel.Text = _services.Location is null
            ? "Set a location to start recording prayer times. Nothing has been assumed."
            : from == to
                ? from.ToString("dddd, d MMMM yyyy")
                : $"{from:d MMM yyyy} – {to:d MMM yyyy} · {stats.Days.Count} day{(stats.Days.Count == 1 ? string.Empty : "s")} with records";

        UpdateMetrics(stats);
        BuildBreakdown(stats);
        BuildRecorded(stats);
        BuildHeatmap(today, now);
    }

    private (DateOnly From, DateOnly To) ResolveRange(DateOnly today)
    {
        if (_range == "all")
        {
            var earliest = _services.Occurrences.GetAll().FirstOrDefault()?.LocalDate ?? today;
            return earliest > today ? (today, today) : (earliest, today);
        }

        if (_range == "year")
        {
            return (new DateOnly(today.Year, 1, 1), today);
        }

        var days = int.TryParse(_range, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 30;
        return (today.AddDays(-(days - 1)), today);
    }

    private void UpdateMetrics(PrayerStatistics stats)
    {
        var overall = stats.Overall;
        ConsistencyValue.Text = overall.Recorded == 0 ? "—" : $"{overall.ConsistencyPercent:0.#}%";
        ConsistencyNote.Text = overall.Recorded == 0
            ? "No recorded prayers yet"
            : $"{overall.Prayed} of {overall.Recorded} recorded";

        CompletionValue.Text = overall.Total == 0 ? "—" : $"{stats.OverallRate:0.#}%";
        CompletionNote.Text = overall.Total == 0
            ? "No due prayers in this range"
            : $"{overall.Prayed} of {overall.Total} due · unrecorded lowers this";

        CurrentStreakValue.Text = stats.CurrentStreak.ToString(CultureInfo.InvariantCulture);
        LongestStreakValue.Text = stats.LongestStreak.ToString(CultureInfo.InvariantCulture);
        LongestStreakNote.Text = stats.LongestStreak == 0
            ? "no full days yet"
            : "days with all five prayed";
    }

    private void BuildBreakdown(PrayerStatistics stats)
    {
        BreakdownStack.Children.Clear();

        foreach (var prayer in PrayerExtensions.Obligatory)
        {
            var counts = stats.ByPrayer.TryGetValue(prayer, out var value) ? value : new PrayerCounts();
            BreakdownStack.Children.Add(BuildBreakdownRow(prayer, counts));
        }
    }

    private UIElement BuildBreakdownRow(Prayer prayer, PrayerCounts counts)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });

        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(new TextBlock
        {
            Text = prayer.ToDisplayName(),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("TextPrimary")
        });
        name.Children.Add(new TextBlock
        {
            Text = prayer.ToArabicName(),
            FontSize = 11,
            Foreground = Res("TextTertiary")
        });
        grid.Children.Add(name);

        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        middle.Children.Add(new ProgressBar
        {
            Style = (Style)FindResource("Progress"),
            Maximum = 100,
            Value = counts.ConsistencyPercent,
            Foreground = counts.Recorded == 0 ? Res("LineStrong") : Res("Success")
        });
        var qazaText = counts.Qaza > 0 ? $" · {counts.Qaza} qaza" : string.Empty;
        middle.Children.Add(new TextBlock
        {
            Text = counts.Recorded == 0
                ? "Nothing recorded yet"
                : $"{counts.Prayed} prayed · {counts.Missed} missed{qazaText} · {counts.Pending + counts.Unknown} unknown",
            Style = (Style)FindResource("Caption"),
            Margin = new Thickness(0, 4, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(middle, 1);
        grid.Children.Add(middle);

        var percent = new TextBlock
        {
            Text = counts.Recorded == 0 ? "—" : $"{counts.ConsistencyPercent:0}%",
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = counts.Recorded == 0
                ? Res("TextTertiary")
                : counts.ConsistencyPercent >= 80
                    ? Res("Success")
                    : counts.ConsistencyPercent >= 50
                        ? Res("Warning")
                        : Res("Danger")
        };
        Grid.SetColumn(percent, 2);
        grid.Children.Add(percent);

        return grid;
    }

    private void BuildRecorded(PrayerStatistics stats)
    {
        RecordedStack.Children.Clear();
        var overall = stats.Overall;

        AddRecordedRow("Prayed", overall.Prayed, "Success");
        AddRecordedRow("Missed", overall.Missed, "Danger");
        AddRecordedRow("Qaza", overall.Qaza, "Qaza");
        AddRecordedRow("Not recorded", overall.Unknown, "Unknown");
        AddRecordedRow("Awaiting confirmation", overall.Pending, "Warning");

        RecordedStack.Children.Add(new TextBlock
        {
            Text = overall.Total == 0
                ? "No instances to summarise yet."
                : $"{overall.Recorded} of {overall.Total} due prayers have a recorded outcome. " +
                  $"{overall.Unknown + overall.Pending} remain unknown and are not counted as missed.",
            Style = (Style)FindResource("Caption"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        });

        var mostConsistent = stats.ByPrayer
            .Where(pair => pair.Value.Recorded > 0)
            .OrderByDescending(pair => pair.Value.ConsistencyPercent)
            .ThenBy(pair => pair.Key)
            .FirstOrDefault();

        if (mostConsistent.Value is { Recorded: > 0 })
        {
            MostConsistentText.Text = $"Most consistent: {mostConsistent.Key.ToDisplayName()} " +
                                      $"({mostConsistent.Value.ConsistencyPercent:0.#}%)";
            MostConsistentNote.Text = $"{mostConsistent.Value.Prayed} of {mostConsistent.Value.Recorded} recorded " +
                                      $"{mostConsistent.Key.ToDisplayName()} prayers were confirmed as prayed.";
        }
        else
        {
            MostConsistentText.Text = "No recorded prayers in this range yet";
            MostConsistentNote.Text = "Mark a prayer as prayed from the dashboard or history and your progress will appear here.";
        }
    }

    private void AddRecordedRow(string label, int value, string brushKey)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12.5,
            Foreground = Res("TextSecondary"),
            VerticalAlignment = VerticalAlignment.Center
        });

        var number = new TextBlock
        {
            Text = value.ToString(CultureInfo.InvariantCulture),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = value == 0 ? Res("TextTertiary") : Res(brushKey),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(number, 1);
        grid.Children.Add(number);

        RecordedStack.Children.Add(grid);
    }

    private void BuildHeatmap(DateOnly today, DateTimeOffset now)
    {
        HeatmapGrid.Children.Clear();
        HeatmapGrid.ColumnDefinitions.Clear();
        HeatmapGrid.RowDefinitions.Clear();

        var thisMonday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var start = thisMonday.AddDays(-77);
        var end = thisMonday.AddDays(6);

        HeatmapGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        HeatmapGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < 12; i++)
        {
            HeatmapGrid.ColumnDefinitions.Add(new ColumnDefinition());
            var monday = start.AddDays(i * 7);
            if (i == 0 || monday.Month != monday.AddDays(-7).Month)
            {
                var month = new TextBlock { Text = monday.ToString("MMM"), Style = (Style)FindResource("Caption") };
                Grid.SetColumn(month, i + 1);
                HeatmapGrid.Children.Add(month);
            }
        }

        for (var i = 0; i < 7; i++)
        {
            HeatmapGrid.RowDefinitions.Add(new RowDefinition());
            var weekday = new TextBlock
            {
                Text = start.AddDays(i).ToString("ddd"), Style = (Style)FindResource("Caption"),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetRow(weekday, i + 1);
            HeatmapGrid.Children.Add(weekday);
        }

        var byDate = _services.Occurrences.GetRange(start, end)
            .Where(o => o.Prayer.IsObligatory())
            .GroupBy(o => o.LocalDate)
            .ToDictionary(g => g.Key, g => g.ToList());

        var fullDays = 0;
        for (var week = 0; week < 12; week++)
        {
            for (var day = 0; day < 7; day++)
            {
                var date = start.AddDays(week * 7 + day);
                var cell = BuildHeatmapCell(date, today, now, byDate.TryGetValue(date, out var records) ? records : null);
                if (records is { Count: 5 } && records.All(r => r.Status == PrayerStatus.Prayed))
                {
                    fullDays++;
                }

                UIElement item = cell;
                if (date <= today)
                {
                    var button = new Button
                    {
                        Content = cell, ToolTip = cell.ToolTip, Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0), Padding = new Thickness(0),
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        VerticalContentAlignment = VerticalAlignment.Stretch
                    };
                    System.Windows.Automation.AutomationProperties.SetName(button, $"Open prayer history for {cell.ToolTip}");
                    button.Click += (_, _) => _shell.OpenHistoryDate(date);
                    item = button;
                }
                Grid.SetColumn(item, week + 1);
                Grid.SetRow(item, day + 1);
                HeatmapGrid.Children.Add(item);
            }
        }

        HeatmapSummary.Text = fullDays == 0
            ? "No full days yet"
            : $"{fullDays} full day{(fullDays == 1 ? string.Empty : "s")} in this window";
    }

    private Border BuildHeatmapCell(DateOnly date, DateOnly today, DateTimeOffset now, IReadOnlyList<PrayerOccurrence>? records)
    {
        var cell = new Border
        {
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(2),
            BorderThickness = new Thickness(1)
        };

        if (date > today)
        {
            cell.Background = Brushes.Transparent;
            cell.BorderBrush = Brushes.Transparent;
            return cell;
        }

        if (records is null)
        {
            cell.Background = Res("SurfaceSunken");
            cell.BorderBrush = Res("Line");
            cell.ToolTip = date.ToString("ddd, d MMM yyyy") + " · no records";
            return cell;
        }

        var prayed = records.Count(r => r.Status == PrayerStatus.Prayed);
        var missed = records.Count(r => r.Status == PrayerStatus.Missed);
        var qaza = records.Count(r => r.Status == PrayerStatus.Qaza);
        var awaiting = records.Count(r => r.IsUnresolved && r.Scheduled <= now);
        var upcoming = records.Count(r => r.IsUnresolved && r.Scheduled > now);

        if (prayed == 5)
        {
            cell.Background = Res("Success");
            cell.BorderBrush = Res("Success");
        }
        else if (prayed > 0)
        {
            cell.Background = Res("Success");
            cell.Opacity = 0.3 + prayed * 0.12;
            cell.BorderBrush = Res("SuccessSoft");
        }
        else if (missed > 0)
        {
            cell.Background = Res("DangerSoft");
            cell.BorderBrush = Res("Danger");
        }
        else if (qaza > 0)
        {
            cell.Background = Res("QazaSoft");
            cell.BorderBrush = Res("Qaza");
        }
        else
        {
            cell.Background = Res("SurfaceMuted");
            cell.BorderBrush = Res("Line");
        }

        var qazaText = qaza > 0 ? $" · {qaza} qaza" : string.Empty;
        cell.ToolTip = $"{date:ddd, d MMM yyyy} · {prayed} prayed · {missed} missed{qazaText} · {awaiting} awaiting · {upcoming} upcoming";
        return cell;
    }

    private void Range_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton { Tag: string tag } || tag == _range)
        {
            return;
        }

        _range = tag;
        Refresh();
    }

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);
}
