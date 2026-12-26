using System.Windows;
using System.Windows.Controls;
using Namaz.App.Services;
using Namaz.Core.Domain;

namespace Namaz.App.Views.Pages;

public partial class QazaView : UserControl, IPageView
{
    private readonly AppServices _services;
    private readonly ShellWindow _shell;

    public QazaView(AppServices services, ShellWindow shell)
    {
        _services = services;
        _shell = shell;
        InitializeComponent();
    }

    public void Refresh()
    {
        var now = _services.Now;
        var prayers = _services.Occurrences.GetQaza().Where(p => p.Scheduled <= now).ToList();
        var completed = prayers.Count(p => p.MadeUpAt.HasValue);
        Outstanding.Content = $"To make up ({prayers.Count - completed})";
        Completed.Content = $"Made up ({completed})";
        var showCompleted = Completed.IsChecked == true;
        var items = prayers.Where(p => p.MadeUpAt.HasValue == showCompleted)
            .OrderByDescending(p => p.MadeUpAt)
            .Select(p => new QazaItem(p, _services.PrayerLabel(p), Describe(p),
                showCompleted ? "Undo" : "Mark made up")).ToList();
        Prayers.ItemsSource = items;
        EmptyText.Text = items.Count > 0 ? string.Empty : showCompleted
            ? "No prayers marked as made up yet."
            : "No prayers to make up. Prayers marked Qaza appear here.";
    }

    private string Describe(PrayerOccurrence prayer)
    {
        var original = $"{prayer.LocalDate:ddd, d MMM yyyy} · {PrayerScheduleService.FormatTime(prayer.Scheduled, _services.Settings.ClockFormat)}";
        return prayer.MadeUpAt is { } madeUp
            ? $"{original} · Made up {TimeZoneInfo.ConvertTime(madeUp, _services.Schedule.Zone):d MMM yyyy}"
            : original;
    }

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) Refresh();
    }

    private void History_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: QazaItem item }) _shell.OpenHistoryDate(item.Prayer.LocalDate);
    }

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: QazaItem item })
        {
            var madeUpAt = item.Prayer.MadeUpAt.HasValue ? (DateTimeOffset?)null : _services.Now;
            _services.Occurrences.SetMadeUpAt(item.Prayer.Id, madeUpAt);
            _services.RaiseStateChanged();
        }
    }

    private sealed record QazaItem(PrayerOccurrence Prayer, string Name, string Detail, string Action);
}
