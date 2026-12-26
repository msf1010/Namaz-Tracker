using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.Core.Domain;

namespace Namaz.App.Views.Dialogs;

public partial class FindRecordsDialog : Window
{
    private readonly AppServices _services;

    private FindRecordsDialog(AppServices services)
    {
        _services = services;
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        WindowMotion.Attach(this);

        var today = services.Schedule.TodayDate;
        FromBox.Text = today.AddMonths(-3).ToString("yyyy-MM-dd");
        ToBox.Text = today.ToString("yyyy-MM-dd");

        PrayerBox.Items.Add("Any prayer");
        foreach (var prayer in PrayerExtensions.Tracked)
        {
            PrayerBox.Items.Add(prayer.ToDisplayName());
        }

        StatusBox.Items.Add("Any status");
        StatusBox.Items.Add("Prayed");
        StatusBox.Items.Add("Qaza");
        StatusBox.Items.Add("Missed");
        StatusBox.Items.Add("Not recorded");
        StatusBox.Items.Add("Awaiting confirmation");
        PrayerBox.SelectedIndex = 0;
        StatusBox.SelectedIndex = 0;

        Loaded += (_, _) => Search();
    }

    public DateOnly? SelectedDate { get; private set; }

    public static FindRecordsDialog Create(Window? owner, AppServices services)
    {
        var dialog = new FindRecordsDialog(services)
        {
            Owner = owner is { IsVisible: true } ? owner : null,
            WindowStartupLocation = owner is { IsVisible: true }
                ? WindowStartupLocation.CenterOwner
                : WindowStartupLocation.CenterScreen
        };
        return dialog;
    }

    private void Search_Click(object sender, RoutedEventArgs e) => Search();

    private void Search()
    {
        ErrorText.Visibility = Visibility.Collapsed;

        if (!TryParseDate(FromBox.Text, out var from))
        {
            ShowError("Enter the start date as yyyy-MM-dd, for example 2026-08-01.");
            return;
        }

        if (!TryParseDate(ToBox.Text, out var to))
        {
            ShowError("Enter the end date as yyyy-MM-dd, for example 2026-11-10.");
            return;
        }

        if (from > to)
        {
            (from, to) = (to, from);
        }

        if (to.DayNumber - from.DayNumber > 3650)
        {
            ShowError("Choose a range of ten years or less.");
            return;
        }

        var now = _services.Now;
        IEnumerable<PrayerOccurrence> query = _services.Occurrences.GetRange(from, to)
            .Where(record => record.Scheduled <= now);

        if (PrayerBox.SelectedIndex > 0)
        {
            var prayer = PrayerExtensions.Tracked[PrayerBox.SelectedIndex - 1];
            query = query.Where(o => o.Prayer == prayer);
        }

        var status = StatusBox.SelectedIndex switch
        {
            1 => PrayerStatus.Prayed,
            2 => PrayerStatus.Qaza,
            3 => PrayerStatus.Missed,
            4 => PrayerStatus.Unknown,
            5 => PrayerStatus.Pending,
            _ => (PrayerStatus?)null
        };
        if (status is { } wanted)
        {
            query = query.Where(o => o.Status == wanted);
        }

        const int limit = 400;
        var matches = query
            .OrderByDescending(o => o.LocalDate)
            .ThenBy(o => o.Prayer.DisplayOrder())
            .ToList();
        var results = matches
            .Take(limit)
            .Select(o => new ResultVm(o, _services.Settings.ClockFormat))
            .ToList();

        ResultsList.ItemsSource = results;
        EmptyText.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ResultCount.Text = results.Count == 0
            ? $"No matches between {from:yyyy-MM-dd} and {to:yyyy-MM-dd}"
            : matches.Count > limit
                ? $"Showing the newest {limit} of {matches.Count} matches"
                : $"{matches.Count} match{(matches.Count == 1 ? string.Empty : "es")} · {from:yyyy-MM-dd} to {to:yyyy-MM-dd}";
        OpenButton.IsEnabled = results.Count > 0;
        if (results.Count > 0)
        {
            ResultsList.SelectedIndex = 0;
        }
    }

    private static bool TryParseDate(string text, out DateOnly date)
        => DateOnly.TryParseExact(text.Trim(), new[] { "yyyy-MM-dd", "yyyy-M-d", "d MMM yyyy", "d MMMM yyyy" },
            CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Results_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        OpenButton.IsEnabled = ResultsList.SelectedItem is ResultVm;
    }

    private void Results_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ResultsList.SelectedItem is ResultVm)
        {
            OpenSelected();
        }
    }

    private void Open_Click(object sender, RoutedEventArgs e) => OpenSelected();

    private void OpenSelected()
    {
        if (ResultsList.SelectedItem is ResultVm result)
        {
            SelectedDate = result.Occurrence.LocalDate;
            DialogResult = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Root_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
        }
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    public sealed class ResultVm
    {
        public ResultVm(PrayerOccurrence occurrence, ClockFormat clockFormat)
        {
            Occurrence = occurrence;
            DateText = occurrence.LocalDate.ToString("ddd, d MMM yyyy");
            PrayerText = AppServices.IsFridayDhuhr(occurrence) ? "Dhuhr / Jumuah" : occurrence.Prayer.ToDisplayName();
            TimeText = PrayerScheduleService.FormatTime(occurrence.Scheduled, clockFormat);
            LocationText = occurrence.Location.DisplayName;
            StatusText = occurrence.Status.ToDisplayName();
            StatusBackground = BrushFor(occurrence.Status, soft: true);
            StatusForeground = BrushFor(occurrence.Status, soft: false);
        }

        public PrayerOccurrence Occurrence { get; }
        public string DateText { get; }
        public string PrayerText { get; }
        public string TimeText { get; }
        public string LocationText { get; }
        public string StatusText { get; }
        public Brush StatusBackground { get; }
        public Brush StatusForeground { get; }

        private static Brush BrushFor(PrayerStatus status, bool soft)
        {
            var key = status switch
            {
                PrayerStatus.Prayed => soft ? "SuccessSoft" : "Success",
                PrayerStatus.Missed => soft ? "DangerSoft" : "Danger",
                PrayerStatus.Qaza => soft ? "QazaSoft" : "Qaza",
                PrayerStatus.Pending => soft ? "WarningSoft" : "Warning",
                _ => soft ? "UnknownSoft" : "Unknown"
            };
            return (Brush)Application.Current.FindResource(key);
        }
    }
}
