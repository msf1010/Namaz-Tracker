using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.App.Views.Dialogs;
using Namaz.Core.Calculation;
using Namaz.Core.Domain;

namespace Namaz.App.Views.Pages;

public partial class DashboardView : UserControl, IPageView
{
    private readonly AppServices _services;
    private readonly ShellWindow _shell;
    private DateTimeOffset? _nextPrayerCardDue;
    private DateTimeOffset? _prayerCountdownEndsAt;
    private bool _showingCurrentPrayer;
    private DateOnly? _dateHeaderDay;
    private DateTimeOffset? _dateHeaderMaghrib;
    private (DateOnly Civil, DateOnly HijriReference)? _displayedDates;

    public DashboardView(AppServices services, ShellWindow shell)
    {
        _services = services;
        _shell = shell;
        InitializeComponent();

        ThemeManager.ThemeApplied += OnThemeApplied;
        Refresh();
    }

    private void OnThemeApplied(object? sender, EventArgs e) => Refresh();

    public void UpdateCountdown()
    {
        var now = _services.Now;
        UpdateDateHeader(now);
        if (_nextPrayerCardDue <= now)
        {
            UpdatePrayerCards(_services.Schedule.GetDay(_services.Schedule.TodayDate), now);
        }
        if (_prayerCountdownEndsAt <= now)
        {
            RefreshPrayerCard();
            UpdateAttention();
        }

        if (_prayerCountdownEndsAt is not { } endsAt)
        {
            return;
        }

        var countdown = PrayerScheduleService.FormatCountdown(endsAt - now);
        NextCountdown.Text = _showingCurrentPrayer ? $"{countdown} left to pray" : $"in {countdown}";
    }

    private void RefreshPrayerCard()
    {
        var current = _services.Schedule.CurrentUnrecordedPrayer();
        var next = _services.Schedule.NextPrayer;
        var sunrise = _services.Settings.ShowSunrise ? next switch
        {
            { Prayer: Prayer.Isha } => _services.Schedule.Calculate(next.Date.AddDays(1))?.Sunrise,
            { Prayer: Prayer.Fajr } => _services.Schedule.Calculate(next.Date)?.Sunrise,
            _ => null
        } : null;
        SunrisePanel.Visibility = sunrise.HasValue ? Visibility.Visible : Visibility.Collapsed;
        if (sunrise is { } time)
        {
            SunriseText.Text = PrayerScheduleService.FormatTime(time, _services.Settings.ClockFormat);
        }

        _showingCurrentPrayer = current is not null;
        _prayerCountdownEndsAt = current?.EndsAt ?? next?.Time;

        if (current is null && next is null)
        {
            return;
        }

        var prayer = current?.Occurrence.Prayer ?? next!.Prayer;
        var date = current?.Occurrence.LocalDate ?? next!.Date;
        var scheduled = current?.Occurrence.Scheduled ?? next!.Time;
        var isTomorrow = current is null && next?.IsTomorrow == true;
        NextCaption.Text = _showingCurrentPrayer ? "CURRENT PRAYER"
            : isTomorrow ? "NEXT PRAYER · TOMORROW" : "NEXT PRAYER";
        NextName.Text = _services.PrayerLabel(prayer, date);
        NextArabic.Text = _services.PrayerArabicLabel(prayer, date);
        NextTime.Text = PrayerScheduleService.FormatTime(scheduled, _services.Settings.ClockFormat);
        NextDetail.Text = _showingCurrentPrayer ? "Not yet prayed" : $"{scheduled:dddd} at {NextTime.Text}";
        TomorrowPill.Visibility = isTomorrow ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Refresh()
    {
        var today = _services.Schedule.TodayDate;
        var location = _services.Location;
        var times = _services.Schedule.Today;
        var hasLocation = location is not null && times is not null;

        GreetingText.Text = Greeting();
        _dateHeaderDay = today;
        _dateHeaderMaghrib = times?.FastingMaghrib;
        UpdateDateHeader(_services.Now);
        LocationText.Text = location?.DisplayName ?? "No location set";

        LocationPrompt.Visibility = hasLocation ? Visibility.Collapsed : Visibility.Visible;
        MainGrid.Visibility = hasLocation ? Visibility.Visible : Visibility.Collapsed;
        TodaySectionHeader.Visibility = hasLocation ? Visibility.Visible : Visibility.Collapsed;
        PrayerCards.Visibility = hasLocation ? Visibility.Visible : Visibility.Collapsed;
        CalculationNote.Visibility = hasLocation ? Visibility.Visible : Visibility.Collapsed;

        if (!hasLocation)
        {
            _nextPrayerCardDue = null;
            _prayerCountdownEndsAt = null;
            AttentionCard.Visibility = Visibility.Collapsed;
            return;
        }

        var records = _services.Schedule.GetDay(today);
        UpdatePrayerCards(records, _services.Now);
        RefreshPrayerCard();
        UpdateCountdown();

        UpdateAttention();

        var method = CalculationMethodCatalog.Get(_services.Settings.CalculationMethodId);
        var madhab = _services.Settings.AsrMadhab == AsrMadhab.Hanafi ? "Hanafi" : "Shafi'i / standard";
        var highLatitude = times!.HighLatitudeAdjusted
            ? " · high-latitude adjustment applied"
            : times.ExtremeLatitudeEstimated
                ? " · extreme latitude: estimated schedule"
                : string.Empty;
        CalculationNote.Text =
            $"Calculated locally with {method.Name} · {madhab} · {location!.DisplayName} · {location.CoordinatesText}{highLatitude}";
    }

    private void UpdateProgress(IReadOnlyList<PrayerOccurrence> records, DateTimeOffset now)
    {
        var obligatory = records.Where(r => r.Prayer.IsObligatory()).ToList();
        var prayed = obligatory.Count(r => r.Status == PrayerStatus.Prayed);
        var missed = obligatory.Count(r => r.Status == PrayerStatus.Missed);
        var qaza = obligatory.Count(r => r.Status == PrayerStatus.Qaza);
        var awaiting = obligatory.Count(r => r.IsUnresolved && r.Scheduled <= now);
        var upcoming = obligatory.Count(r => r.IsUnresolved && r.Scheduled > now);
        var qazaText = qaza > 0 ? $" · {qaza} qaza" : string.Empty;

        ProgressCount.Text = $"{prayed} of 5";
        ProgressPercent.Text = $"{Math.Round(prayed * 100.0 / 5)}%";
        ProgressSummary.Text =
            $"{prayed} prayed · {awaiting} awaiting · {upcoming} upcoming · {missed} missed{qazaText}";

        ProgressSegments.ItemsSource = obligatory
            .OrderBy(r => r.Prayer)
            .Select(r => new SegmentVm(FillFor(r)))
            .ToList();
    }

    private void UpdateAttention()
    {
        var selected = AttentionItems.Where(item => item.IsSelected).Select(item => item.Occurrence.Id).ToHashSet();
        var attention = _services.UnresolvedForAttention();
        if (attention.Count > 0)
        {
            AttentionCard.Visibility = Visibility.Visible;
            AttentionHint.Text = $"{attention.Count} unrecorded. Select prayers to update them together.";
            AttentionList.ItemsSource = attention.Select(o => new AttentionItemVm(o, _services)
                { IsSelected = selected.Contains(o.Id) }).ToList();
        }
        else
        {
            AttentionCard.Visibility = Visibility.Collapsed;
            AttentionList.ItemsSource = null;
        }
    }

    private void UpdatePrayerCards(IReadOnlyList<PrayerOccurrence> records, DateTimeOffset now)
    {
        UpdateProgress(records, now);
        _nextPrayerCardDue = records.Where(record => record.Scheduled > now)
            .Select(record => (DateTimeOffset?)record.Scheduled).Min();
        PrayerCards.ItemsSource = records.OrderBy(record => record.Prayer.DisplayOrder())
            .Select(record => new PrayerCardVm(record, _services, now)).ToList();
    }

    private void UpdateDateHeader(DateTimeOffset now)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, _services.Schedule.Zone).DateTime);
        if (_dateHeaderDay != date)
        {
            _dateHeaderDay = date;
            _dateHeaderMaghrib = _services.Schedule.Calculate(date)?.FastingMaghrib;
        }

        var hijriReference = HijriDate.Adjust(HijriDate.ReferenceDate(date, now, _dateHeaderMaghrib),
            _services.Settings.HijriAdjustmentDays);
        if (_displayedDates == (date, hijriReference))
        {
            return;
        }

        _displayedDates = (date, hijriReference);
        var civil = date.ToString("dddd, d MMMM yyyy");
        var hijri = HijriDate.Format(hijriReference);
        DateText.Text = hijri is null ? civil : $"{civil} · {hijri}";
    }

    private string Greeting()
    {
        var hour = TimeZoneInfo.ConvertTime(_services.Now, _services.Schedule.Zone).Hour;
        return hour switch
        {
            >= 4 and < 12 => "Assalamu Alaikum · Good Morning",
            >= 12 and < 17 => "Assalamu Alaikum · Good Afternoon",
            >= 17 and < 22 => "Assalamu Alaikum · Good Evening",
            _ => "Assalamu Alaikum"
        };
    }

    private Brush FillFor(PrayerOccurrence occurrence)
    {
        return occurrence.Status switch
        {
            PrayerStatus.Prayed => Resource("Success"),
            PrayerStatus.Missed => Resource("Danger"),
            PrayerStatus.Qaza => Resource("Qaza"),
            PrayerStatus.Pending => Resource("Warning"),
            _ => Resource("LineStrong")
        };
    }

    private static Brush Resource(string key) => (Brush)Application.Current.FindResource(key);

    private async void Prayed_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PrayerCardVm vm })
        {
            // Friday Dhuhr: ask whether it was Jumuah or Dhuhr instead of recording it blindly.
            if (AppServices.IsFridayDhuhr(vm.Occurrence))
            {
                EditOccurrence(vm.Occurrence, startAsPrayed: true);
                return;
            }

            var retroactive = vm.Occurrence.LocalDate < _services.Schedule.TodayDate;
            await _services.MarkPrayedAsync(vm.Occurrence, retroactive);
            Refresh();
        }
    }

    private void Qaza_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PrayerCardVm vm })
        {
            var retroactive = vm.Occurrence.LocalDate < _services.Schedule.TodayDate;
            _services.MarkStatus(vm.Occurrence, PrayerStatus.Qaza, retroactive: retroactive);
            Refresh();
        }
    }

    private void EditCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PrayerCardVm vm })
        {
            EditOccurrence(vm.Occurrence);
        }
    }

    private void EditOccurrence(PrayerOccurrence occurrence, bool startAsPrayed = false)
    {
        var dialog = PrayerEditDialog.Create(Window.GetWindow(this), occurrence,
            _services.IsJumuah(occurrence), startAsPrayed);
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        dialog.ApplyJumuahChoice(_services, occurrence);
        _services.MarkStatus(occurrence, dialog.SelectedStatus, dialog.Notes,
            retroactive: occurrence.LocalDate < _services.Schedule.TodayDate,
            confirmedAt: dialog.ConfirmedAt);
        Refresh();
    }

    private IEnumerable<AttentionItemVm> AttentionItems =>
        AttentionList.ItemsSource as IEnumerable<AttentionItemVm> ?? Array.Empty<AttentionItemVm>();

    private void MarkAllAttention_Click(object sender, RoutedEventArgs e)
        => BulkPrayerDialog.Show(Window.GetWindow(this), _services, AttentionItems.Select(item => item.Occurrence).ToList());

    private void ClearAttention_Click(object sender, RoutedEventArgs e)
    {
        var items = AttentionItems.ToList();
        foreach (var item in items) item.IsSelected = false;
        AttentionList.ItemsSource = items;
    }

    private void BulkAttention_Click(object sender, RoutedEventArgs e)
    {
        var selected = AttentionItems.Where(item => item.IsSelected).Select(item => item.Occurrence).ToList();
        BulkPrayerDialog.Show(Window.GetWindow(this), _services, selected);
    }

    private void AttentionPrayed_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PrayerOccurrence occurrence })
        {
            _services.MarkStatus(occurrence, PrayerStatus.Prayed, retroactive: true);
            Refresh();
        }
    }

    private void AttentionQaza_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PrayerOccurrence occurrence })
        {
            _services.MarkStatus(occurrence, PrayerStatus.Qaza, retroactive: true);
            Refresh();
        }
    }

    private void AttentionMissed_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PrayerOccurrence occurrence })
        {
            _services.MarkStatus(occurrence, PrayerStatus.Missed, retroactive: true);
            Refresh();
        }
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => _shell.OpenSettings("general");

    private void OpenHistory_Click(object sender, RoutedEventArgs e) => _shell.NavigateTo("history");

    private void OpenTodayHistory_Click(object sender, RoutedEventArgs e) => _shell.OpenTodayHistory();

    private void ChooseLocation_Click(object sender, RoutedEventArgs e)
    {
        var dialog = LocationPickerDialog.Create(Window.GetWindow(this));
        if (dialog.ShowDialog() == true && dialog.Result is { } location)
        {
            _services.ActivateLocation(location);
            Refresh();
        }
    }

    private async void RefreshLocation_Click(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        var result = await _services.LocationDetection.DetectWindowsLocationAsync();
        if (!result.Success || result.Location is null)
        {
            MessageDialog.Show(window, "Windows location unavailable",
                (result.Error ?? "Location could not be determined.") +
                "\n\nYou can search for your city or use IP-based detection in Settings → Location.", "OK");
            return;
        }

        _services.ActivateLocation(result.Location);
        Refresh();
    }

    private async void UseWindowsLocation_Click(object sender, RoutedEventArgs e) => await DetectWindowsAsync();

    private async Task DetectWindowsAsync()
    {
        var window = Window.GetWindow(this);
        var result = await _services.LocationDetection.DetectWindowsLocationAsync();
        if (!result.Success || result.Location is null)
        {
            MessageDialog.Show(window, "Windows location unavailable",
                (result.Error ?? "Location could not be determined.") +
                "\n\nYou can search for your city in Settings → Location.", "OK");
            return;
        }

        _services.ActivateLocation(result.Location);
        Refresh();
    }

    public sealed class PrayerCardVm
    {
        public PrayerCardVm(PrayerOccurrence occurrence, AppServices services, DateTimeOffset now)
        {
            Occurrence = occurrence;
            Name = services.PrayerLabel(occurrence);
            Arabic = services.PrayerArabicLabel(occurrence);
            TimeText = PrayerScheduleService.FormatTime(occurrence.Scheduled, services.Settings.ClockFormat);
            DueVisibility = occurrence.Scheduled <= now ? Visibility.Visible : Visibility.Collapsed;
            StatusText = occurrence.Status.ToDisplayName();
            StatusBackground = Resource(occurrence.Status switch
            {
                PrayerStatus.Prayed => "SuccessSoft",
                PrayerStatus.Missed => "DangerSoft",
                PrayerStatus.Qaza => "QazaSoft",
                PrayerStatus.Pending => "WarningSoft",
                _ => "UnknownSoft"
            });
            StatusForeground = Resource(occurrence.Status switch
            {
                PrayerStatus.Prayed => "Success",
                PrayerStatus.Missed => "Danger",
                PrayerStatus.Qaza => "Qaza",
                PrayerStatus.Pending => "Warning",
                _ => "Unknown"
            });

            Detail = occurrence.Status switch
            {
                PrayerStatus.Prayed when occurrence.ConfirmedAt is { } confirmed =>
                    "Confirmed " + PrayerScheduleService.FormatTime(
                        confirmed.ToOffset(occurrence.Scheduled.Offset), services.Settings.ClockFormat),
                PrayerStatus.Missed => "Marked as missed",
                PrayerStatus.Qaza when occurrence.MadeUpAt is { } madeUp =>
                    $"Made up on {TimeZoneInfo.ConvertTime(madeUp, services.Schedule.Zone):d MMM yyyy}",
                PrayerStatus.Qaza => "Will be made up later",
                PrayerStatus.Pending => "Not yet prayed",
                _ => occurrence.Scheduled <= now ? "Awaiting your update" : "Not due yet"
            };

            if (!string.IsNullOrWhiteSpace(occurrence.Notes))
            {
                Detail += " · " + occurrence.Notes;
            }

            OutcomeButtonsVisibility = occurrence.Status.IsResolved() ? Visibility.Collapsed : Visibility.Visible;
            OptionalNote = occurrence.Prayer.IsObligatory()
                ? string.Empty
                : "Optional night prayer · never reminded";
            OptionalNoteVisibility = occurrence.Prayer.IsObligatory()
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        public PrayerOccurrence Occurrence { get; }
        public string Name { get; }
        public string Arabic { get; }
        public string TimeText { get; }
        public string StatusText { get; }
        public string Detail { get; }
        public string OptionalNote { get; }
        public Brush StatusBackground { get; }
        public Brush StatusForeground { get; }
        public Visibility OutcomeButtonsVisibility { get; }
        public Visibility DueVisibility { get; }
        public Visibility OptionalNoteVisibility { get; }
    }

    public sealed class SegmentVm
    {
        public SegmentVm(Brush fill) => Fill = fill;

        public Brush Fill { get; }
    }

    public sealed class AttentionItemVm
    {
        public AttentionItemVm(PrayerOccurrence occurrence, AppServices services)
        {
            Occurrence = occurrence;
            DateText = occurrence.LocalDate.ToString("ddd, d MMM");
            PrayerName = services.PrayerLabel(occurrence);
            Detail = $"Scheduled {occurrence.Scheduled:HH:mm} · {occurrence.Status.ToDisplayName()}";
        }

        public PrayerOccurrence Occurrence { get; }
        public bool IsSelected { get; set; }
        public string SelectionLabel => $"Select {PrayerName}, {DateText}";
        public string DateText { get; }
        public string PrayerName { get; }
        public string Detail { get; }
    }
}
