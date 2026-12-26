using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.App.Views.Dialogs;
using Namaz.Core.Calculation;
using Namaz.Core.Domain;
using Namaz.Core.Scheduling;

namespace Namaz.App.Views.Pages;

public partial class HistoryView : UserControl, IPageView
{
    private enum HistoryMode { Day, Week, Month, Year }

    private readonly AppServices _services;
    private readonly ShellWindow _shell;
    private HistoryMode _mode = HistoryMode.Month;
    private DateOnly _selected;
    private bool _ready;
    private bool _changingMode;

    public HistoryView(AppServices services, ShellWindow shell)
    {
        _services = services;
        _shell = shell;
        _selected = services.Schedule.TodayDate;
        InitializeComponent();

        ThemeManager.ThemeApplied += (_, _) => Refresh();
        _ready = true;
        Refresh();
    }

    public void ShowDate(DateOnly date)
    {
        _selected = date;
        SetMode(HistoryMode.Day);
        Refresh();
    }

    public void Refresh()
    {
        if (!_ready)
        {
            return;
        }

        UpdateHosts();
        UpdatePeriodHeader();
        CalendarGrid.Children.Clear();
        CalendarGrid.ColumnDefinitions.Clear();
        CalendarGrid.RowDefinitions.Clear();
        WeekStack.Children.Clear();
        DayStack.Children.Clear();
        YearGrid.Items.Clear();

        var (start, end) = Period();
        var records = _services.Occurrences.GetRange(start, end);

        switch (_mode)
        {
            case HistoryMode.Day:
                BuildDay();
                break;
            case HistoryMode.Week:
                BuildWeek(records);
                break;
            case HistoryMode.Year:
                BuildYear(records);
                break;
            default:
                BuildMonth(records);
                break;
        }

        BuildDetail();
    }

    private void UpdateHosts()
    {
        MonthHost.Visibility = _mode == HistoryMode.Month ? Visibility.Visible : Visibility.Collapsed;
        WeekHost.Visibility = _mode == HistoryMode.Week ? Visibility.Visible : Visibility.Collapsed;
        DayHost.Visibility = _mode == HistoryMode.Day ? Visibility.Visible : Visibility.Collapsed;
        YearHost.Visibility = _mode == HistoryMode.Year ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdatePeriodHeader()
    {
        var today = _services.Schedule.TodayDate;
        var (start, end) = Period();
        PeriodLabel.Text = _mode switch
        {
            HistoryMode.Day => _selected.ToString("dddd, d MMMM yyyy"),
            HistoryMode.Week => WeekLabel(start, end),
            HistoryMode.Year => _selected.Year.ToString(),
            _ => _selected.ToString("MMMM yyyy")
        };

        var hasLocation = _services.Location is not null;
        RangeHint.Text = hasLocation
            ? _mode == HistoryMode.Day
                ? RelativeLabel(_selected, today)
                : $"{start:d MMM} – {end:d MMM yyyy}"
            : "Set a location to record prayer times";

        PrevButton.ToolTip = _mode switch
        {
            HistoryMode.Day => "Previous day",
            HistoryMode.Week => "Previous week",
            HistoryMode.Year => "Previous year",
            _ => "Previous month"
        };
        NextButton.ToolTip = _mode switch
        {
            HistoryMode.Day => "Next day",
            HistoryMode.Week => "Next week",
            HistoryMode.Year => "Next year",
            _ => "Next month"
        };
    }

    private (DateOnly Start, DateOnly End) Period()
    {
        switch (_mode)
        {
            case HistoryMode.Day:
                return (_selected, _selected);
            case HistoryMode.Week:
                var monday = StartOfWeek(_selected);
                return (monday, monday.AddDays(6));
            case HistoryMode.Year:
                return (new DateOnly(_selected.Year, 1, 1), new DateOnly(_selected.Year, 12, 31));
            default:
                var first = new DateOnly(_selected.Year, _selected.Month, 1);
                return (first, first.AddMonths(1).AddDays(-1));
        }
    }

    // ---------- Month ----------

    private void BuildMonth(IReadOnlyList<PrayerOccurrence> records)
    {
        var today = _services.Schedule.TodayDate;
        var first = new DateOnly(_selected.Year, _selected.Month, 1);
        var gridStart = StartOfWeek(first);
        var byDate = records.GroupBy(r => r.LocalDate).ToDictionary(g => g.Key, g => g.ToList());

        for (var i = 0; i < 7; i++)
        {
            CalendarGrid.ColumnDefinitions.Add(new ColumnDefinition());
        }

        var lastIndex = Math.Min(41, today.DayNumber - gridStart.DayNumber);
        for (var row = 0; row <= lastIndex / 7 && lastIndex >= 0; row++)
        {
            CalendarGrid.RowDefinitions.Add(new RowDefinition());
        }

        for (var index = 0; index < 42; index++)
        {
            var date = gridStart.AddDays(index);
            if (date > today)
            {
                continue;
            }

            byDate.TryGetValue(date, out var dayRecords);
            var cell = BuildMonthCell(date, date.Month == first.Month, date == today, date == _selected, dayRecords);
            Grid.SetColumn(cell, index % 7);
            Grid.SetRow(cell, index / 7);
            CalendarGrid.Children.Add(cell);
        }
    }

    private Button BuildMonthCell(
        DateOnly date,
        bool inMonth,
        bool isToday,
        bool isSelected,
        IReadOnlyList<PrayerOccurrence>? records)
    {
        var cell = new Button
        {
            Style = (Style)FindResource("CalendarCell"),
            Tag = date,
            Margin = new Thickness(3)
        };

        if (isSelected)
        {
            cell.Background = Res("AccentSoft");
            cell.BorderBrush = Res("Accent");
            cell.BorderThickness = new Thickness(1.5);
        }
        else if (isToday)
        {
            cell.BorderBrush = Res("Accent");
        }

        var stack = new StackPanel();
        var header = new Grid();
        header.Children.Add(new TextBlock
        {
            Text = date.Day.ToString(),
            FontSize = 12.5,
            FontWeight = isSelected || isToday ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = !inMonth
                ? Res("TextTertiary")
                : isSelected
                    ? Res("Accent")
                    : isToday
                        ? Res("Accent")
                        : Res("TextPrimary")
        });

        if (isToday)
        {
            header.Children.Add(new Ellipse
            {
                Width = 5,
                Height = 5,
                Fill = Res("Accent"),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 3, 1, 0)
            });
        }

        stack.Children.Add(header);

        var dots = new UniformGrid { Columns = 5, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        for (var i = 0; i < PrayerExtensions.Obligatory.Length; i++)
        {
            var status = records?.FirstOrDefault(r => r.Prayer == PrayerExtensions.Obligatory[i])?.Status ?? PrayerStatus.Unknown;
            dots.Children.Add(new Ellipse
            {
                Width = 5,
                Height = 5,
                Margin = new Thickness(0, 0, 3, 0),
                Fill = StrongFor(status),
                Opacity = records is null ? 0.35 : 1
            });
        }

        stack.Children.Add(dots);
        cell.Content = stack;

        var obligatory = records?.Where(r => r.Prayer.IsObligatory()).ToList();
        var prayed = obligatory?.Count(r => r.Status == PrayerStatus.Prayed) ?? 0;
        var missed = obligatory?.Count(r => r.Status == PrayerStatus.Missed) ?? 0;
        var qaza = obligatory?.Count(r => r.Status == PrayerStatus.Qaza) ?? 0;
        var awaiting = obligatory?.Count(r => r.IsUnresolved && r.Scheduled <= _services.Now) ?? 0;
        var upcoming = obligatory?.Count(r => r.IsUnresolved && r.Scheduled > _services.Now) ?? 0;
        var qazaText = qaza > 0 ? $" · {qaza} qaza" : string.Empty;
        cell.ToolTip = records is null
            ? date.ToString("dddd, d MMMM yyyy") + " · no records"
            : $"{date:dddd, d MMMM yyyy} · {prayed} prayed · {missed} missed{qazaText} · {awaiting} awaiting · {upcoming} upcoming";

        if (records?.FirstOrDefault(r => r.Prayer == Prayer.Tahajjud) is { Status: PrayerStatus.Prayed })
        {
            cell.ToolTip += " · Tahajjud prayed";
        }

        cell.Click += MonthCell_Click;
        return cell;
    }

    private void MonthCell_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DateOnly date })
        {
            _selected = date;
            Refresh();
        }
    }

    // ---------- Week ----------

    private void BuildWeek(IReadOnlyList<PrayerOccurrence> records)
    {
        var today = _services.Schedule.TodayDate;
        var byDate = records.GroupBy(r => r.LocalDate).ToDictionary(g => g.Key, g => g.ToList());
        var monday = StartOfWeek(_selected);

        for (var i = 0; i < 7; i++)
        {
            var date = monday.AddDays(i);
            byDate.TryGetValue(date, out var dayRecords);
            WeekStack.Children.Add(BuildWeekRow(date, date == today, date == _selected, dayRecords));
        }
    }

    private Button BuildWeekRow(DateOnly date, bool isToday, bool isSelected, IReadOnlyList<PrayerOccurrence>? records)
    {
        var button = new Button
        {
            Style = (Style)FindResource("WeekRow"),
            Tag = date,
            Margin = new Thickness(0, 1, 0, 1),
            ToolTip = "Open " + date.ToString("dddd, d MMMM yyyy")
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });

        var dateStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        dateStack.Children.Add(new TextBlock
        {
            Text = date.DayOfWeek.ToString()[..3].ToUpperInvariant(),
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = isToday || isSelected ? Res("Accent") : Res("TextTertiary")
        });
        dateStack.Children.Add(new TextBlock
        {
            Text = date.ToString("d MMM"),
            FontSize = 13.5,
            FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = Res("TextPrimary")
        });
        grid.Children.Add(dateStack);

        var chips = new UniformGrid { Columns = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 10, 0) };
        foreach (var prayer in PrayerExtensions.Tracked)
        {
            chips.Children.Add(BuildWeekChip(prayer, records?.FirstOrDefault(r => r.Prayer == prayer), date));
        }

        Grid.SetColumn(chips, 1);
        grid.Children.Add(chips);

        var summary = BuildWeekSummary(records);
        Grid.SetColumn(summary, 2);
        grid.Children.Add(summary);

        button.Content = grid;
        button.Click += WeekRow_Click;
        return button;
    }

    private Border BuildWeekChip(Prayer prayer, PrayerOccurrence? occurrence, DateOnly date)
    {
        var label = _services.PrayerLabel(prayer, date);
        var status = occurrence?.Status ?? PrayerStatus.Unknown;
        var chip = new Border
        {
            Background = SoftFor(status),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(2, 5, 2, 5),
            Margin = new Thickness(2, 0, 2, 0),
            ToolTip = occurrence is null
                ? label + " · not recorded"
                : $"{label} · {(occurrence.Scheduled > _services.Now ? "Upcoming" : occurrence.Status.ToDisplayName())} · " +
                  PrayerScheduleService.FormatTime(occurrence.Scheduled, _services.Settings.ClockFormat)
        };

        chip.Child = new TextBlock
        {
            Text = label[..1],
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = StrongFor(status),
            HorizontalAlignment = HorizontalAlignment.Center
        };

        return chip;
    }

    private StackPanel BuildWeekSummary(IReadOnlyList<PrayerOccurrence>? records)
    {
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        var obligatory = records?.Where(r => r.Prayer.IsObligatory()).ToList();
        var prayed = obligatory?.Count(r => r.Status == PrayerStatus.Prayed) ?? 0;
        var resolved = obligatory?.Count(r => r.Status.IsResolved()) ?? 0;

        stack.Children.Add(new TextBlock
        {
            Text = records is null ? "No records" : $"{prayed}/5 prayed",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = prayed == 5 ? Res("Success") : Res("TextPrimary")
        });
        stack.Children.Add(new TextBlock
        {
            Text = records is null ? string.Empty : $"{resolved} recorded",
            FontSize = 10.5,
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = Res("TextTertiary")
        });
        return stack;
    }

    private void WeekRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DateOnly date })
        {
            _selected = date;
            SetMode(HistoryMode.Day);
            Refresh();
        }
    }

    // ---------- Day ----------

    private void BuildDay()
    {
        var today = _services.Schedule.TodayDate;
        var isFuture = _selected > today;
        var records = DayRecords(_selected);

        if (isFuture)
        {
            DayStack.Children.Add(new TextBlock
            {
                Text = "This day has not happened yet. The times below are calculated from your current location and preferences.",
                Style = (Style)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            });
        }

        var snapshot = records.FirstOrDefault(r => r.Id > 0);
        var location = snapshot?.Location ?? records.FirstOrDefault()?.Location ?? _services.Location;
        var header = new Border
        {
            Style = (Style)FindResource("Card"),
            Padding = new Thickness(18),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var headerStack = new StackPanel();
        headerStack.Children.Add(new TextBlock
        {
            Text = RelativeLabel(_selected, today),
            Style = (Style)FindResource("H3")
        });
        headerStack.Children.Add(new TextBlock
        {
            Text = location is null
                ? "No location recorded for this day"
                : records.Count > 0 && records[0].Location.DisplayName == location.DisplayName
                    ? $"{location.DisplayName} · {location.CoordinatesText}"
                    : location.DisplayName,
            Style = (Style)FindResource("Muted"),
            Margin = new Thickness(0, 4, 0, 0)
        });
        if (snapshot is not null)
        {
            var method = CalculationMethodCatalog.Get(snapshot.CalculationMethodId);
            headerStack.Children.Add(new TextBlock
            {
                Text = $"Snapshotted with {method.Name} · this day keeps its original times and location.",
                Style = (Style)FindResource("Caption"),
                Margin = new Thickness(0, 4, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
        }

        header.Child = headerStack;
        DayStack.Children.Add(header);

        foreach (var prayer in PrayerExtensions.Tracked)
        {
            var occurrence = records.FirstOrDefault(r => r.Prayer == prayer);
            DayStack.Children.Add(BuildDayRow(prayer, occurrence, isFuture));
        }
    }

    private Border BuildDayRow(Prayer prayer, PrayerOccurrence? occurrence, bool isFuture)
    {
        isFuture |= occurrence?.Scheduled > _services.Now;
        var status = occurrence?.Status ?? PrayerStatus.Unknown;
        var border = new Border
        {
            Background = Res("Surface"),
            BorderBrush = Res("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, 0, 0, 8)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var time = occurrence is null
            ? "—"
            : PrayerScheduleService.FormatTime(occurrence.Scheduled, _services.Settings.ClockFormat);
        var timeText = new TextBlock
        {
            Text = time,
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Res("TextPrimary")
        };
        grid.Children.Add(timeText);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock
        {
            Text = _services.PrayerLabel(prayer, _selected),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("TextPrimary")
        });
        title.Children.Add(new TextBlock
        {
            Text = _services.PrayerArabicLabel(prayer, _selected),
            FontSize = 13,
            Foreground = Res("TextSecondary"),
            Margin = new Thickness(8, 0, 0, 0)
        });
        info.Children.Add(title);

        var detail = isFuture ? string.Empty : occurrence is null
            ? "Not recorded"
            : occurrence.Status switch
            {
                PrayerStatus.Prayed when occurrence.ConfirmedAt is { } confirmed =>
                    "Confirmed at " + PrayerScheduleService.FormatTime(
                        confirmed.ToOffset(occurrence.Scheduled.Offset), _services.Settings.ClockFormat),
                PrayerStatus.Missed => "Marked as missed",
                PrayerStatus.Qaza => QazaDetail(occurrence),
                PrayerStatus.Pending => "Awaiting confirmation",
                _ => "Not recorded — silence is never treated as missed"
            };

        if (occurrence is not null && !string.IsNullOrWhiteSpace(occurrence.Notes))
        {
            detail += " · " + occurrence.Notes;
        }

        info.Children.Add(new TextBlock
        {
            Text = detail,
            Style = (Style)FindResource("Caption"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        });

        if (occurrence is not null && occurrence.IsRecovered)
        {
            info.Children.Add(new TextBlock
            {
                Text = "Recovered after the app was not running",
                Style = (Style)FindResource("Caption"),
                Foreground = Res("Info"),
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        if (prayer == Prayer.Tahajjud)
        {
            info.Children.Add(new TextBlock
            {
                Text = "Optional night prayer · last third of the night · never reminded",
                Style = (Style)FindResource("Caption"),
                Foreground = Res("TextTertiary"),
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(StatusPill(status, isFuture));

        if (occurrence is not null && !isFuture)
        {
            var edit = new Button
            {
                Content = "Edit",
                Style = (Style)FindResource("GhostButton"),
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 12,
                Margin = new Thickness(8, 0, 0, 0),
                Tag = occurrence
            };
            edit.Click += EditDayRow_Click;
            right.Children.Add(edit);
        }

        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        border.Child = grid;
        return border;
    }

    private void EditDayRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PrayerOccurrence occurrence })
        {
            EditOccurrence(occurrence);
        }
    }

    // ---------- Year ----------

    private void BuildYear(IReadOnlyList<PrayerOccurrence> records)
    {
        var byMonth = records.GroupBy(r => r.LocalDate.Month).ToDictionary(g => g.Key, g => g.ToList());
        for (var month = 1; month <= 12; month++)
        {
            byMonth.TryGetValue(month, out var monthRecords);
            YearGrid.Items.Add(BuildMonthCard(new DateOnly(_selected.Year, month, 1), monthRecords));
        }
    }

    private Button BuildMonthCard(DateOnly first, IReadOnlyList<PrayerOccurrence>? records)
    {
        var obligatory = records?.Where(r => r.Prayer.IsObligatory()).ToList();
        var total = obligatory?.Count ?? 0;
        var prayed = obligatory?.Count(r => r.Status == PrayerStatus.Prayed) ?? 0;
        var missed = obligatory?.Count(r => r.Status == PrayerStatus.Missed) ?? 0;
        var qaza = obligatory?.Count(r => r.Status == PrayerStatus.Qaza) ?? 0;
        var recorded = prayed + missed + qaza;
        var qazaText = qaza > 0 ? $" · {qaza} qaza" : string.Empty;
        var rate = recorded == 0 ? 0 : Math.Round(prayed * 100.0 / recorded, 0);

        var card = new Border
        {
            Background = Res("Surface"),
            BorderBrush = Res("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16),
            Margin = new Thickness(6)
        };

        var stack = new StackPanel();
        var header = new Grid();
        header.Children.Add(new TextBlock
        {
            Text = first.ToString("MMMM"),
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("TextPrimary")
        });
        header.Children.Add(new TextBlock
        {
            Text = total == 0 ? "—" : $"{rate:0}%",
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = total == 0 ? Res("TextTertiary") : rate >= 80 ? Res("Success") : rate >= 50 ? Res("Warning") : Res("Danger")
        });
        stack.Children.Add(header);

        stack.Children.Add(new TextBlock
        {
            Text = total == 0
                ? "No records yet"
                : $"{prayed} prayed · {missed} missed{qazaText}",
            Style = (Style)FindResource("Caption"),
            Margin = new Thickness(0, 3, 0, 8)
        });

        var bar = new ProgressBar { Style = (Style)FindResource("Progress"), Maximum = 100, Value = rate, Margin = new Thickness(0, 0, 0, 8) };
        stack.Children.Add(bar);

        stack.Children.Add(new TextBlock
        {
            Text = total == 0 ? "Open this month" : $"{total} scheduled instances",
            Style = (Style)FindResource("Caption"),
            Foreground = Res("TextTertiary")
        });

        card.Child = stack;

        var button = new Button
        {
            Style = (Style)FindResource("GhostButton"),
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = card,
            Tag = first,
            ToolTip = "Open " + first.ToString("MMMM yyyy")
        };
        button.Click += MonthCard_Click;
        return button;
    }

    private void MonthCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DateOnly first })
        {
            _selected = first;
            SetMode(HistoryMode.Month);
            Refresh();
        }
    }

    // ---------- Detail panel ----------

    private void BuildDetail()
    {
        DetailStack.Children.Clear();

        var today = _services.Schedule.TodayDate;
        var isFuture = _selected > today;
        var records = DayRecords(_selected);

        DetailStack.Children.Add(new TextBlock
        {
            Text = _selected.ToString("dddd, d MMMM yyyy"),
            Style = (Style)FindResource("H2")
        });
        DetailStack.Children.Add(new TextBlock
        {
            Text = RelativeLabel(_selected, today),
            Style = (Style)FindResource("Muted"),
            Margin = new Thickness(0, 3, 0, 12)
        });

        if (records.Count == 0)
        {
            DetailStack.Children.Add(new TextBlock
            {
                Text = "No prayer instances are recorded for this day. Nothing has been assumed or marked as missed.",
                Style = (Style)FindResource("Body"),
                TextWrapping = TextWrapping.Wrap,
                Foreground = Res("TextSecondary")
            });
            return;
        }

        var obligatory = records.Where(r => r.Prayer.IsObligatory()).ToList();
        var prayed = obligatory.Count(r => r.Status == PrayerStatus.Prayed);
        var qaza = obligatory.Count(r => r.Status == PrayerStatus.Qaza);
        var awaiting = obligatory.Count(r => r.IsUnresolved && r.Scheduled <= _services.Now);
        var upcoming = obligatory.Count(r => r.IsUnresolved && r.Scheduled > _services.Now);

        DetailStack.Children.Add(BuildSummaryStrip(prayed, qaza, upcoming, awaiting));
        DetailStack.Children.Add(new Border
        {
            Height = 1,
            Background = Res("Line"),
            Margin = new Thickness(0, 12, 0, 12)
        });

        foreach (var prayer in PrayerExtensions.Tracked)
        {
            DetailStack.Children.Add(BuildDetailRow(prayer, records.FirstOrDefault(r => r.Prayer == prayer), isFuture));
        }

        var snapshot = records.FirstOrDefault(r => r.Id > 0) ?? records[0];
        var location = snapshot.Location;
        var method = CalculationMethodCatalog.Get(snapshot.CalculationMethodId);
        var stored = records.Count(r => r.Id > 0);
        DetailStack.Children.Add(new TextBlock
        {
            Text = stored == 0
                ? $"This day has no saved record yet. The times above are calculated from " +
                  $"{location.DisplayName} ({location.CoordinatesText}) using {method.Name}."
                : stored < records.Count
                    ? "Saved prayers keep their original times and location. Prayers still not recorded " +
                      "are previewed with your current settings; editing one saves it."
                    : $"Times for this day were saved with {location.DisplayName} ({location.CoordinatesText}) " +
                      $"using {method.Name}. Changing city, method or offsets later will not rewrite them.",
            Style = (Style)FindResource("Caption"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        });
    }

    private Border BuildSummaryStrip(int prayed, int qaza, int upcoming, int awaiting)
    {
        var border = new Border
        {
            Background = Res("SurfaceSunken"),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 12)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        AddSummaryCell(grid, 0, prayed.ToString(), "prayed", prayed == 5 ? "Success" : "TextPrimary");
        AddSummaryCell(grid, 1, qaza.ToString(), "qaza", qaza > 0 ? "Qaza" : "TextPrimary");
        AddSummaryCell(grid, 2, upcoming.ToString(), "upcoming", "TextPrimary");
        AddSummaryCell(grid, 3, awaiting.ToString(), "awaiting", awaiting > 0 ? "Warning" : "TextPrimary");

        border.Child = grid;
        return border;
    }

    private static void AddSummaryCell(Grid grid, int column, string value, string label, string brushKey)
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(new TextBlock
        {
            Text = value,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = Res(brushKey)
        });
        stack.Children.Add(new TextBlock
        {
            Text = label,
            Style = (Style)Application.Current.FindResource("Caption"),
            HorizontalAlignment = HorizontalAlignment.Center
        });

        Grid.SetColumn(stack, column);
        grid.Children.Add(stack);
    }

    private Border BuildDetailRow(Prayer prayer, PrayerOccurrence? occurrence, bool isFuture)
    {
        isFuture |= occurrence?.Scheduled > _services.Now;
        var status = occurrence?.Status ?? PrayerStatus.Unknown;
        var border = new Border
        {
            Background = Res("SurfaceSunken"),
            BorderBrush = Res("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 8)
        };

        var stack = new StackPanel();
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel();
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock
        {
            Text = _services.PrayerLabel(prayer, _selected),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("TextPrimary")
        });
        titleRow.Children.Add(new TextBlock
        {
            Text = _services.PrayerArabicLabel(prayer, _selected),
            FontSize = 12,
            Foreground = Res("TextSecondary"),
            Margin = new Thickness(7, 0, 0, 0)
        });
        left.Children.Add(titleRow);

        left.Children.Add(new TextBlock
        {
            Text = occurrence is null
                ? "Not recorded"
                : $"{PrayerScheduleService.FormatTime(occurrence.Scheduled, _services.Settings.ClockFormat)} · " +
                  (occurrence.Location.City.Length == 0 ? occurrence.Location.DisplayName : occurrence.Location.City),
            Style = (Style)FindResource("Caption"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        header.Children.Add(left);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        right.Children.Add(StatusPill(status, isFuture));
        Grid.SetColumn(right, 1);
        header.Children.Add(right);

        stack.Children.Add(header);

        var detail = isFuture ? string.Empty : occurrence is null
            ? "Waiting for an update. Not recorded is not the same as missed."
            : occurrence.Status switch
            {
                PrayerStatus.Prayed => occurrence.ConfirmedAt is { } confirmed
                    ? "Confirmed at " + PrayerScheduleService.FormatTime(
                        confirmed.ToOffset(occurrence.Scheduled.Offset), _services.Settings.ClockFormat) +
                      SourceLabel(occurrence.ConfirmationSource) +
                      (occurrence.IsRetroactive ? " · added retroactively" : string.Empty)
                    : "Prayed",
                PrayerStatus.Missed => "Marked as missed by you" + (occurrence.IsRetroactive ? " · retroactively" : string.Empty),
                PrayerStatus.Qaza => QazaDetail(occurrence) +
                                     (occurrence.IsRetroactive ? " · retroactively" : string.Empty),
                PrayerStatus.Pending => "Awaiting your confirmation",
                _ => "Not recorded. Silence is never treated as a missed prayer."
            };

        stack.Children.Add(new TextBlock
        {
            Text = detail,
            Style = (Style)FindResource("Caption"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 0)
        });

        if (prayer == Prayer.Tahajjud)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "Optional night prayer · recorded only, never reminded.",
                Style = (Style)FindResource("Caption"),
                Foreground = Res("TextTertiary"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            });
        }

        if (!string.IsNullOrWhiteSpace(occurrence?.Notes))
        {
            stack.Children.Add(new TextBlock
            {
                Text = "Note: " + occurrence!.Notes,
                Style = (Style)FindResource("Caption"),
                Foreground = Res("TextSecondary"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            });
        }

        if (occurrence is not null && !isFuture)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            if (occurrence.Status.IsUnresolved())
            {
                var prayedButton = new Button
                {
                    Content = "I prayed",
                    Style = (Style)FindResource("PrimaryButton"),
                    Padding = new Thickness(10, 5, 10, 5),
                    FontSize = 12,
                    Tag = occurrence
                };
                prayedButton.Click += MarkPrayed_Click;
                actions.Children.Add(prayedButton);

                var qazaButton = new Button
                {
                    Content = "Qaza",
                    Style = (Style)FindResource("GhostButton"),
                    Padding = new Thickness(10, 5, 10, 5),
                    FontSize = 12,
                    Margin = new Thickness(6, 0, 0, 0),
                    Tag = occurrence,
                    ToolTip = "Missed, will be made up later"
                };
                qazaButton.Click += MarkQaza_Click;
                actions.Children.Add(qazaButton);

                var missedButton = new Button
                {
                    Content = "Missed",
                    Style = (Style)FindResource("GhostButton"),
                    Padding = new Thickness(10, 5, 10, 5),
                    FontSize = 12,
                    Margin = new Thickness(6, 0, 0, 0),
                    Tag = occurrence
                };
                missedButton.Click += MarkMissed_Click;
                actions.Children.Add(missedButton);
            }

            var edit = new Button
            {
                Content = "Edit",
                Style = (Style)FindResource("GhostButton"),
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 12,
                Margin = new Thickness(6, 0, 0, 0),
                Tag = occurrence
            };
            edit.Click += EditDayRow_Click;
            actions.Children.Add(edit);

            stack.Children.Add(actions);
        }

        border.Child = stack;
        return border;
    }

    private static string SourceLabel(ConfirmationSource source) => source switch
    {
        ConfirmationSource.Reminder => " · via reminder",
        ConfirmationSource.Recovery => " · via recovery",
        ConfirmationSource.Import => " · imported",
        ConfirmationSource.Manual => " · manual",
        _ => string.Empty
    };

    private void MarkPrayed_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PrayerOccurrence occurrence })
        {
            _services.MarkStatus(occurrence, PrayerStatus.Prayed,
                retroactive: occurrence.LocalDate < _services.Schedule.TodayDate);
        }
    }

    private void MarkQaza_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PrayerOccurrence occurrence })
        {
            _services.MarkStatus(occurrence, PrayerStatus.Qaza,
                retroactive: occurrence.LocalDate < _services.Schedule.TodayDate);
        }
    }

    private void MarkMissed_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PrayerOccurrence occurrence })
        {
            _services.MarkStatus(occurrence, PrayerStatus.Missed,
                retroactive: occurrence.LocalDate < _services.Schedule.TodayDate);
        }
    }

    private void EditOccurrence(PrayerOccurrence occurrence)
    {
        var dialog = PrayerEditDialog.Create(Window.GetWindow(this), occurrence, _services.IsJumuah(occurrence));
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (occurrence.Id <= 0
            && dialog.SelectedStatus == PrayerStatus.Unknown
            && string.IsNullOrWhiteSpace(dialog.Notes))
        {
            return;
        }

        dialog.ApplyJumuahChoice(_services, occurrence);

        _services.MarkStatus(occurrence, dialog.SelectedStatus, dialog.Notes,
            retroactive: occurrence.LocalDate < _services.Schedule.TodayDate,
            confirmedAt: dialog.ConfirmedAt);
    }

    // ---------- Helpers ----------

    /// <summary>Uses persisted rows for past days (so what you see is what was recorded), fills
    /// prayers that were never materialized with calculated entries so they stay editable, and
    /// calculates the whole day when nothing has been recorded yet.</summary>
    private IReadOnlyList<PrayerOccurrence> DayRecords(DateOnly date)
    {
        var today = _services.Schedule.TodayDate;
        var existing = date <= today
            ? _services.Occurrences.GetByDate(date)
            : (IReadOnlyList<PrayerOccurrence>)Array.Empty<PrayerOccurrence>();

        var location = existing.Count > 0 ? existing[0].Location : _services.Location;
        if (location is null)
        {
            return existing;
        }

        var previews = PrayerCalendar.BuildDay(date, location, _services.Settings, _services.Now);
        if (existing.Count == 0)
        {
            return previews;
        }

        // A day can hold only some rows, for example when the app was not running. Missing
        // prayers are previewed from the day's recorded location; editing one saves it.
        var records = new List<PrayerOccurrence>(previews.Count);
        foreach (var preview in previews)
        {
            records.Add(existing.FirstOrDefault(r => r.Prayer == preview.Prayer) ?? preview);
        }

        return records;
    }

    private string QazaDetail(PrayerOccurrence occurrence) => occurrence.MadeUpAt is { } madeUp
        ? $"Qaza · made up on {TimeZoneInfo.ConvertTime(madeUp, _services.Schedule.Zone):d MMM yyyy}"
        : "Qaza · to be made up";

    private Border StatusPill(PrayerStatus status, bool upcoming)
    {
        return new Border
        {
            Background = SoftFor(status),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(8, 3, 8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = upcoming ? "Upcoming" : status.ToDisplayName(),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = StrongFor(status)
            }
        };
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _changingMode)
        {
            return;
        }

        var mode = sender == ModeDay
            ? HistoryMode.Day
            : sender == ModeWeek
                ? HistoryMode.Week
                : sender == ModeYear
                    ? HistoryMode.Year
                    : HistoryMode.Month;

        if (mode == _mode)
        {
            return;
        }

        _mode = mode;
        Refresh();
    }

    private void SetMode(HistoryMode mode)
    {
        if (_mode == mode)
        {
            return;
        }

        _mode = mode;
        _changingMode = true;
        ModeDay.IsChecked = mode == HistoryMode.Day;
        ModeWeek.IsChecked = mode == HistoryMode.Week;
        ModeMonth.IsChecked = mode == HistoryMode.Month;
        ModeYear.IsChecked = mode == HistoryMode.Year;
        _changingMode = false;
    }

    private void Prev_Click(object sender, RoutedEventArgs e)
    {
        _selected = Step(_selected, -1);
        Refresh();
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        _selected = Step(_selected, 1);
        Refresh();
    }

    private DateOnly Step(DateOnly date, int direction)
    {
        return _mode switch
        {
            HistoryMode.Day => date.AddDays(direction),
            HistoryMode.Week => date.AddDays(7 * direction),
            HistoryMode.Year => date.AddYears(direction),
            _ => date.AddMonths(direction)
        };
    }

    private void Today_Click(object sender, RoutedEventArgs e)
    {
        _selected = _services.Schedule.TodayDate;
        Refresh();
    }

    private void FindRecords_Click(object sender, RoutedEventArgs e)
    {
        var dialog = FindRecordsDialog.Create(Window.GetWindow(this), _services);
        if (dialog.ShowDialog() == true && dialog.SelectedDate is { } date)
        {
            ShowDate(date);
        }
    }

    private static DateOnly StartOfWeek(DateOnly date)
        => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    private static string WeekLabel(DateOnly start, DateOnly end)
    {
        if (start.Month == end.Month)
        {
            return $"{start:d} – {end:d MMMM yyyy}";
        }

        return start.Year == end.Year
            ? $"{start:d MMM} – {end:d MMM yyyy}"
            : $"{start:d MMM yyyy} – {end:d MMM yyyy}";
    }

    private static string RelativeLabel(DateOnly date, DateOnly today)
    {
        var days = date.DayNumber - today.DayNumber;
        return days switch
        {
            0 => "Today",
            1 => "Tomorrow",
            -1 => "Yesterday",
            > 1 and < 7 => $"in {days} days",
            < -1 and > -7 => $"{-days} days ago",
            _ => string.Empty
        };
    }

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    private static Brush StrongFor(PrayerStatus status) => Res(status switch
    {
        PrayerStatus.Prayed => "Success",
        PrayerStatus.Missed => "Danger",
        PrayerStatus.Qaza => "Qaza",
        PrayerStatus.Pending => "Warning",
        _ => "Unknown"
    });

    private static Brush SoftFor(PrayerStatus status) => Res(status switch
    {
        PrayerStatus.Prayed => "SuccessSoft",
        PrayerStatus.Missed => "DangerSoft",
        PrayerStatus.Qaza => "QazaSoft",
        PrayerStatus.Pending => "WarningSoft",
        _ => "UnknownSoft"
    });
}
