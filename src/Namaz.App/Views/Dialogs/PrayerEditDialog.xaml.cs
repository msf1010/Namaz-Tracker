using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.Core.Domain;

namespace Namaz.App.Views.Dialogs;

public partial class PrayerEditDialog : Window
{
    private readonly PrayerOccurrence _occurrence;

    private PrayerEditDialog(PrayerOccurrence occurrence)
    {
        _occurrence = occurrence;
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        WindowMotion.Attach(this);

        TitleText.Text = $"{occurrence.Prayer.ToDisplayName()} · {occurrence.Prayer.ToArabicName()}";
        SubtitleText.Text =
            $"{occurrence.LocalDate:dddd, d MMMM yyyy} · scheduled {occurrence.Scheduled:HH:mm} · {occurrence.Location.DisplayName}";

        (occurrence.Status switch
        {
            PrayerStatus.Prayed => PrayedOption,
            PrayerStatus.Qaza => QazaOption,
            PrayerStatus.Missed => MissedOption,
            _ => UnknownOption
        }).IsChecked = true;

        var time = occurrence.ConfirmedAt ?? (occurrence.Scheduled.Date < DateTime.Today
            ? occurrence.Scheduled
            : DateTimeOffset.Now);
        ConfirmedTimeBox.Text = time.ToString("HH:mm", CultureInfo.InvariantCulture);
        NotesBox.Text = occurrence.Notes ?? string.Empty;
        UpdateStatusPanels();
    }

    public PrayerStatus SelectedStatus { get; private set; } = PrayerStatus.Unknown;

    public DateTimeOffset? ConfirmedAt { get; private set; }

    public string? Notes { get; private set; }

    public static PrayerEditDialog Create(Window? owner, PrayerOccurrence occurrence)
    {
        var dialog = new PrayerEditDialog(occurrence)
        {
            Owner = owner is { IsVisible: true } ? owner : null,
            WindowStartupLocation = owner is { IsVisible: true }
                ? WindowStartupLocation.CenterOwner
                : WindowStartupLocation.CenterScreen
        };
        return dialog;
    }

    private void Status_Checked(object sender, RoutedEventArgs e)
    {
        if (ConfirmedPanel is not null)
        {
            UpdateStatusPanels();
        }
    }

    private void UpdateStatusPanels()
    {
        ConfirmedPanel.Visibility = PrayedOption.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        QazaHint.Visibility = QazaOption.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;

        if (PrayedOption.IsChecked == true)
        {
            SelectedStatus = PrayerStatus.Prayed;
            if (!DateTime.TryParseExact(ConfirmedTimeBox.Text.Trim(), new[] { "H:mm", "HH:mm" },
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                ErrorText.Text = "Enter the confirmation time as HH:mm, for example 05:40.";
                ErrorText.Visibility = Visibility.Visible;
                return;
            }

            var wall = _occurrence.LocalDate.ToDateTime(TimeOnly.FromDateTime(time));
            ConfirmedAt = new DateTimeOffset(wall, _occurrence.Scheduled.Offset);
        }
        else if (QazaOption.IsChecked == true)
        {
            SelectedStatus = PrayerStatus.Qaza;
        }
        else if (MissedOption.IsChecked == true)
        {
            SelectedStatus = PrayerStatus.Missed;
        }
        else
        {
            SelectedStatus = PrayerStatus.Unknown;
            ConfirmedAt = null;
        }

        var notes = NotesBox.Text.Trim();
        Notes = notes.Length == 0 ? null : notes;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
