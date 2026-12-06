using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.App.Views.Dialogs;
using Namaz.Core.Domain;

namespace Namaz.App.Views;

public partial class RecoveryWindow : Window
{
    private readonly AppServices _services;
    private readonly List<PrayerOccurrence> _items;

    public RecoveryWindow(AppServices services, IReadOnlyList<PrayerOccurrence> items)
    {
        _services = services;
        _items = items.OrderBy(o => o.LocalDate).ThenBy(o => o.Prayer).ToList();

        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        WindowMotion.Attach(this);

        var lastSeen = services.State.LastHeartbeat;
        LastSeenText.Text = lastSeen is null
            ? "Namaz found prayers that were never confirmed."
            : "Namaz was last active " + TimeZoneInfo.ConvertTime(lastSeen.Value, services.Schedule.Zone)
                .ToString("ddd, d MMM 'at' h:mm tt");

        RefreshRows();
    }

    private void RefreshRows()
    {
        RecoveryList.Children.Clear();
        foreach (var occurrence in _items)
        {
            RecoveryList.Children.Add(BuildRow(occurrence));
        }

        var unresolved = _items.Count(o => o.Status.IsUnresolved());
        BulkButton.IsEnabled = unresolved > 0;
        RemainingText.Text = unresolved == 0
            ? "No recovered prayers left to review."
            : $"{unresolved} prayer{(unresolved == 1 ? string.Empty : "s")} still unrecorded · nothing is counted as missed";
        EmptyText.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private UIElement BuildRow(PrayerOccurrence occurrence)
    {
        var border = new Border
        {
            Background = (Brush)FindResource("Surface"),
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 6),
            Opacity = occurrence.Status.IsUnresolved() ? 1 : 0.72
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dateStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        dateStack.Children.Add(new TextBlock
        {
            Text = occurrence.LocalDate.ToString("ddd, d MMM"),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold
        });
        dateStack.Children.Add(new TextBlock
        {
            Text = PrayerScheduleService.FormatTime(occurrence.Scheduled, _services.Settings.ClockFormat),
            Style = (Style)FindResource("Caption")
        });
        grid.Children.Add(dateStack);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock
        {
            Text = _services.PrayerLabel(occurrence),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold
        });
        title.Children.Add(new TextBlock
        {
            Text = _services.PrayerArabicLabel(occurrence),
            FontSize = 11.5,
            Foreground = (Brush)FindResource("TextSecondary"),
            Margin = new Thickness(7, 0, 0, 0)
        });
        info.Children.Add(title);
        info.Children.Add(new TextBlock
        {
            Text = occurrence.Location.DisplayName,
            Style = (Style)FindResource("Caption"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (occurrence.Status.IsUnresolved())
        {
            var prayed = new Button
            {
                Content = "Prayed",
                Style = (Style)FindResource("PrimaryButton"),
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 12,
                Tag = occurrence
            };
            prayed.Click += (_, _) => Resolve(occurrence, PrayerStatus.Prayed);
            right.Children.Add(prayed);

            var qaza = new Button
            {
                Content = "Qaza",
                Style = (Style)FindResource("GhostButton"),
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 12,
                Margin = new Thickness(5, 0, 0, 0),
                Tag = occurrence,
                ToolTip = "Missed, will be made up later"
            };
            qaza.Click += (_, _) => Resolve(occurrence, PrayerStatus.Qaza);
            right.Children.Add(qaza);

            var missed = new Button
            {
                Content = "Missed",
                Style = (Style)FindResource("GhostButton"),
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 12,
                Margin = new Thickness(5, 0, 0, 0),
                Tag = occurrence
            };
            missed.Click += (_, _) => Resolve(occurrence, PrayerStatus.Missed);
            right.Children.Add(missed);
        }
        else
        {
            right.Children.Add(StatusPill(occurrence.Status));
        }

        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        border.Child = grid;
        return border;
    }

    private void Resolve(PrayerOccurrence occurrence, PrayerStatus status)
    {
        _services.MarkStatus(occurrence, status, retroactive: true, source: ConfirmationSource.Recovery);
        occurrence.Status = status;
        RefreshRows();
    }

    private Border StatusPill(PrayerStatus status)
    {
        var key = status switch
        {
            PrayerStatus.Prayed => "Success",
            PrayerStatus.Missed => "Danger",
            PrayerStatus.Qaza => "Qaza",
            _ => "Unknown"
        };
        var softKey = status switch
        {
            PrayerStatus.Prayed => "SuccessSoft",
            PrayerStatus.Missed => "DangerSoft",
            PrayerStatus.Qaza => "QazaSoft",
            _ => "UnknownSoft"
        };

        return new Border
        {
            Background = (Brush)FindResource(softKey),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(9, 3, 9, 3),
            Child = new TextBlock
            {
                Text = status.ToDisplayName(),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource(key)
            }
        };
    }

    private void Bulk_Click(object sender, RoutedEventArgs e)
    {
        var remaining = _items.Where(item => item.IsUnresolved).ToList();
        if (BulkPrayerDialog.Show(this, _services, remaining, ConfirmationSource.Recovery))
        {
            _items.RemoveAll(item => item.IsUnresolved);
            RefreshRows();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed || IsInsideButton(e.OriginalSource as DependencyObject))
        {
            return;
        }

        DragMove();
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button)
            {
                return true;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }
}
