using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Namaz.App.Services;
using Namaz.Core.Calculation;
using Namaz.Core.Domain;

namespace Namaz.App.Views.Pages;

public partial class IslamicCalendarView : UserControl, IPageView
{
    private readonly AppServices _services;
    private readonly ShellWindow _shell;
    private readonly UmAlQuraCalendar _calendar = new();
    private readonly List<DailyPrayerTimes> _ramadanTimes = new();
    private DateOnly? _today;
    private int _adjustment;
    private bool _loadingSettings;
    private DateTime _month;
    private DateTime _selected;

    public IslamicCalendarView(AppServices services, ShellWindow shell)
    {
        _services = services;
        _shell = shell;
        InitializeComponent();
        AdjustmentBox.ItemsSource = Enumerable.Range(-2, 5)
            .Select(days => new CalendarOption(days, $"{days:+0;-0;0} days")).ToArray();
        RamadanReminderBox.ItemsSource = Enumerable.Range(0, 61)
            .Select(minutes => new CalendarOption(minutes, minutes == 0 ? "Off" : $"{minutes} minutes")).ToArray();
        AdjustmentBox.SelectedValuePath = RamadanReminderBox.SelectedValuePath = nameof(CalendarOption.Value);
        AdjustmentBox.DisplayMemberPath = RamadanReminderBox.DisplayMemberPath = nameof(CalendarOption.Label);
    }

    public void Refresh() => RefreshCalendar(refreshRecords: true);

    public void RefreshClock() => RefreshCalendar(refreshRecords: false);

    private void RefreshCalendar(bool refreshRecords)
    {
        var adjustment = _services.Settings.HijriAdjustmentDays;
        var localDate = _services.Schedule.TodayDate;
        var reference = HijriDate.ReferenceDate(localDate, _services.Now, _services.Schedule.Calculate(localDate)?.FastingMaghrib);
        var today = HijriDate.Adjust(reference, adjustment);
        if (!refreshRecords && _today == today && _adjustment == adjustment)
        {
            UpdateRamadanCountdown();
            return;
        }

        var followToday = _today is null || _adjustment != adjustment || DateOnly.FromDateTime(_selected) == _today;
        _adjustment = adjustment;
        _today = today;
        _loadingSettings = true;
        AdjustmentBox.SelectedValue = adjustment;
        RamadanReminderBox.SelectedValue = _services.Settings.RamadanReminderMinutes;
        _loadingSettings = false;
        var formattedToday = HijriDate.Format(today);
        TodayText.Text = formattedToday is null ? "Today's Hijri date is outside the calendar range."
            : $"Today · {formattedToday}";
        if (followToday)
        {
            JumpToToday();
        }
        else
        {
            RenderMonth();
        }
    }

    private void JumpToToday()
    {
        var date = _today!.Value.ToDateTime(TimeOnly.MinValue);
        _selected = date < _calendar.MinSupportedDateTime ? _calendar.MinSupportedDateTime
            : date > _calendar.MaxSupportedDateTime ? _calendar.MaxSupportedDateTime.Date : date;
        _month = _selected.AddDays(1 - _calendar.GetDayOfMonth(_selected));
        RenderMonth();
    }

    private void RenderMonth()
    {
        var year = _calendar.GetYear(_month);
        var month = _calendar.GetMonth(_month);
        var count = _calendar.GetDaysInMonth(year, month);
        var start = CivilDate(_month);
        var leading = MondayIndex(start);
        var records = _services.Occurrences.GetRange(start, start.AddDays(count - 1))
            .Where(record => record.Prayer.IsObligatory())
            .ToLookup(record => record.LocalDate);
        MonthText.Text = $"{HijriDate.MonthName(month)} {year} AH";
        PreviousButton.IsEnabled = _month > _calendar.MinSupportedDateTime;
        NextButton.IsEnabled = _month.AddDays(count) <= _calendar.MaxSupportedDateTime;

        Days.Children.Clear();
        for (var index = 0; index < leading + count; index++)
        {
            if (index < leading)
            {
                Days.Children.Add(new Border());
                continue;
            }

            var date = _month.AddDays(index - leading);
            var civil = CivilDate(date);
            var dayRecords = records[civil];
            var prayed = dayRecords.Count(record => record.Status == PrayerStatus.Prayed);
            var summary = dayRecords.Any()
                ? $"{prayed} of 5 prayed · {dayRecords.Count(record => record.Status == PrayerStatus.Missed)} missed · {dayRecords.Count(record => record.Status == PrayerStatus.Qaza)} qaza"
                : "No prayer records";
            var isToday = DateOnly.FromDateTime(date) == _today;
            var content = new StackPanel();
            content.Children.Add(new TextBlock
            {
                Text = $"{index - leading + 1}", FontSize = 18, TextAlignment = TextAlignment.Center
            });
            content.Children.Add(new TextBlock
            {
                Text = civil.ToString("d MMM"), TextAlignment = TextAlignment.Center,
                Style = (Style)FindResource("Caption")
            });
            if (dayRecords.Any())
            {
                var prayerCount = new TextBlock
                {
                    Text = $"{prayed}/5 prayed",
                    FontSize = 10, TextAlignment = TextAlignment.Center,
                    Style = (Style)FindResource("Muted")
                };
                if (prayed == 5) prayerCount.SetResourceReference(TextBlock.ForegroundProperty, "Success");
                content.Children.Add(prayerCount);
            }

            var button = new Button
            {
                Content = content, Tag = date, Margin = new Thickness(2), Padding = new Thickness(2, 6, 2, 6),
                Style = (Style)FindResource("GhostButton"),
                ToolTip = $"{civil:dddd, d MMMM yyyy}{Environment.NewLine}{summary}"
            };
            AutomationProperties.SetName(button, $"{HijriDate.Format(DateOnly.FromDateTime(date))}, {button.ToolTip}");
            if (isToday)
            {
                button.SetResourceReference(Control.BorderBrushProperty, "Accent");
            }

            button.Click += Day_Click;
            Days.Children.Add(button);
        }

        ShowSelection();
        RenderRamadan(start, count, month == 9);
    }

    private void ShowSelection()
    {
        var week = (MondayIndex(CivilDate(_month)) + (_selected - _month).Days) / 7 + 1;
        var civil = CivilDate(_selected);
        SelectedText.Text = $"{civil:dddd} · {HijriDate.Format(DateOnly.FromDateTime(_selected))} · Week {week} of the month · {civil:d MMMM yyyy}";
        foreach (var child in Days.Children)
        {
            if (child is Button { Tag: DateTime date } button)
            {
                if (date == _selected)
                {
                    button.SetResourceReference(Control.BackgroundProperty, "AccentSoft");
                }
                else
                {
                    button.ClearValue(Control.BackgroundProperty);
                }
            }
        }
    }

    private DateOnly CivilDate(DateTime date) => DateOnly.FromDateTime(date.AddDays(-_adjustment));

    private static int MondayIndex(DateOnly date) => ((int)date.DayOfWeek + 6) % 7;

    private void RenderRamadan(DateOnly start, int count, bool isRamadan)
    {
        RamadanCard.Visibility = isRamadan ? Visibility.Visible : Visibility.Collapsed;
        RamadanRows.Children.Clear();
        _ramadanTimes.Clear();
        if (!isRamadan)
        {
            return;
        }

        for (var day = 0; day < count; day++)
        {
            var date = start.AddDays(day);
            var times = _services.Schedule.Calculate(date);
            if (times is not null) _ramadanTimes.Add(times);

            AddRamadanCell($"{day + 1} Ramadan · {date:ddd, d MMM}");
            AddRamadanCell(times is null ? "—" : PrayerScheduleService.FormatTime(times.FastingFajr, _services.Settings.ClockFormat));
            AddRamadanCell(times is null ? "—" : PrayerScheduleService.FormatTime(times.FastingMaghrib, _services.Settings.ClockFormat));
        }

        UpdateRamadanCountdown();
    }

    private void AddRamadanCell(string text) => RamadanRows.Children.Add(new TextBlock
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 4, 4)
    });

    private void UpdateRamadanCountdown()
    {
        if (RamadanCard.Visibility != Visibility.Visible) return;

        var now = _services.Now;
        if (_services.Location is null)
        {
            RamadanCountdown.Text = "Set your prayer location to see fasting times.";
            return;
        }

        var fajr = _ramadanTimes.FirstOrDefault(times => times.FastingFajr > now);
        var iftar = _ramadanTimes.FirstOrDefault(times => times.FastingMaghrib > now);
        var countdowns = new List<string>();
        if (fajr is not null) countdowns.Add(FormatRamadanCountdown("Fajr", fajr.FastingFajr, now));
        if (iftar is not null) countdowns.Add(FormatRamadanCountdown("Iftar", iftar.FastingMaghrib, now));
        RamadanCountdown.Text = countdowns.Count == 0 ? "This Ramadan timetable has ended."
            : string.Join(Environment.NewLine, countdowns);
    }

    private string FormatRamadanCountdown(string name, DateTimeOffset time, DateTimeOffset now)
        => $"{name} · {time:ddd, d MMM} · {PrayerScheduleService.FormatTime(time, _services.Settings.ClockFormat)} · in {PrayerScheduleService.FormatCountdown(time - now)}";

    private void CalendarSettings_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || AdjustmentBox?.SelectedValue is not int days
            || RamadanReminderBox?.SelectedValue is not int minutes)
        {
            return;
        }

        var settings = _services.Settings.Clone();
        if (settings.HijriAdjustmentDays == days && settings.RamadanReminderMinutes == minutes) return;
        settings.HijriAdjustmentDays = days;
        settings.RamadanReminderMinutes = minutes;
        _services.SaveSettings(settings, applySchedule: false);
    }

    private void Ramadan_Click(object sender, RoutedEventArgs e)
    {
        var date = _today!.Value.ToDateTime(TimeOnly.MinValue);
        if (date < _calendar.MinSupportedDateTime || date > _calendar.MaxSupportedDateTime) return;

        var month = _calendar.GetMonth(date);
        var year = _calendar.GetYear(date) + (month > 9 ? 1 : 0);
        if (year > _calendar.GetYear(_calendar.MaxSupportedDateTime)) return;
        _month = _calendar.ToDateTime(year, 9, 1, 0, 0, 0, 0);
        _selected = month == 9 ? date : _month;
        RenderMonth();
        RamadanCard.BringIntoView();
    }

    private void Records_Click(object sender, RoutedEventArgs e) => _shell.OpenHistoryDate(CivilDate(_selected));

    private sealed record CalendarOption(int Value, string Label);

    private void Day_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DateTime date })
        {
            _selected = date;
            ShowSelection();
        }
    }

    private void MoveMonth(int offset)
    {
        _month = _calendar.AddMonths(_month, offset);
        _selected = _month;
        RenderMonth();
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => MoveMonth(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => MoveMonth(1);
    private void Today_Click(object sender, RoutedEventArgs e) => JumpToToday();
}
