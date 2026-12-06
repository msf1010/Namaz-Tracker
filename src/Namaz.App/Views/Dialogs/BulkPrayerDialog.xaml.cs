using System.Windows;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.Core.Domain;

namespace Namaz.App.Views.Dialogs;

public partial class BulkPrayerDialog : Window
{
    private BulkPrayerDialog(int count)
    {
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        WindowMotion.Attach(this);
        Heading.Text = count == 1 ? "Update 1 prayer" : $"Update {count} prayers";
        Outcome.ItemsSource = new[]
        {
            new OutcomeOption("Leave unrecorded", PrayerStatus.Unknown),
            new OutcomeOption("Prayed", PrayerStatus.Prayed),
            new OutcomeOption("Qaza", PrayerStatus.Qaza),
            new OutcomeOption("Missed", PrayerStatus.Missed)
        };
        Outcome.DisplayMemberPath = nameof(OutcomeOption.Label);
        Outcome.SelectedIndex = 0;
    }

    public static bool Show(Window? owner, AppServices services, IReadOnlyList<PrayerOccurrence> prayers,
        ConfirmationSource source = ConfirmationSource.Manual)
    {
        if (prayers.Count == 0)
        {
            MessageDialog.Show(owner, "Select prayers", "Select at least one prayer to update.");
            return false;
        }

        var dialog = new BulkPrayerDialog(prayers.Count) { Owner = owner };
        if (dialog.ShowDialog() != true || dialog.Outcome.SelectedItem is not OutcomeOption option)
        {
            return false;
        }

        services.UpdatePrayerBacklog(prayers, option.Status, source);
        return true;
    }

    private void Apply_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private sealed record OutcomeOption(string Label, PrayerStatus Status);
}
