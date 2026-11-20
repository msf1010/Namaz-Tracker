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

    private PrayerEditDialog(PrayerOccurrence occurrence, bool jumuah, bool startAsPrayed)
    {
        _occurrence = occurrence;
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        WindowMotion.Attach(this);

        JumuahAvailable = AppServices.IsFridayDhuhr(occurrence);
        (jumuah ? JumuahAsOption : DhuhrAsOption).IsChecked = true;

        TitleText.Text = jumuah
            ? "Jumuah · الجمعة"
            : $"{occurrence.Prayer.ToDisplayName()} · {occurrence.Prayer.ToArabicName()}";
        SubtitleText.Text =
            $"{occurrence.LocalDate:dddd, d MMMM yyyy} · scheduled {occurrence.Scheduled:HH:mm} · {occurrence.Location.DisplayName}";

        (occurrence.Status switch
        {
            PrayerStatus.Prayed => PrayedOption,
            PrayerStatus.Qaza => QazaOption,
            PrayerStatus.Missed => MissedOption,
            _ => startAsPrayed ? PrayedOption : UnknownOption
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

    /// <summary>True for a Friday Dhuhr, where the user can say it was prayed as Jumuah.</summary>
    public bool JumuahAvailable { get; }

    public bool PrayedAsJumuah => JumuahAsOption.IsChecked == true;

    /// <summary>Stores the Dhuhr/Jumuah choice; only a prayed Friday Dhuhr counts as Jumuah.</summary>
    public void ApplyJumuahChoice(AppServices services, PrayerOccurrence occurrence)
    {
        if (JumuahAvailable)
        {
            // Only a prayed record carries a choice; otherwise the slot stays the Jumuah default.
            services.SetJumuah(occurrence, SelectedStatus == PrayerStatus.Prayed ? PrayedAsJumuah : null);
        }
    }

    public static PrayerEditDialog Create(Window? owner, PrayerOccurrence occurrence,
        bool jumuah = false, bool startAsPrayed = false)
    {
        var dialog = new PrayerEditDialog(occurrence, jumuah, startAsPrayed)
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
        JumuahPanel.Visibility = JumuahAvailable && PrayedOption.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;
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
