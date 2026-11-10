using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.Core.Domain;
using Namaz.Core.Time;

namespace Namaz.App.Views.Dialogs;

public partial class LocationPickerDialog : Window
{
    private CityRecord? _selectedCity;
    private bool _loaded;

    public LocationPickerDialog()
    {
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        WindowMotion.Attach(this);

        var zones = TimeZoneInfo.GetSystemTimeZones()
            .OrderBy(z => z.BaseUtcOffset)
            .ThenBy(z => z.Id, StringComparer.OrdinalIgnoreCase)
            .Select(z => new TimeZoneItem(z))
            .ToList();
        TimeZoneCombo.ItemsSource = zones;
        TimeZoneCombo.DisplayMemberPath = nameof(TimeZoneItem.Display);
        SearchBox.Focus();
        _loaded = true;
    }

    public GeoLocation? Result { get; private set; }

    public static LocationPickerDialog Create(Window? owner)
    {
        var dialog = new LocationPickerDialog
        {
            Owner = owner is { IsVisible: true } ? owner : null,
            WindowStartupLocation = owner is { IsVisible: true }
                ? WindowStartupLocation.CenterOwner
                : WindowStartupLocation.CenterScreen
        };
        return dialog;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_loaded)
        {
            return;
        }

        var query = SearchBox.Text.Trim();
        if (query.Length < 2)
        {
            ResultsList.ItemsSource = null;
            UseButton.IsEnabled = false;
            SearchHint.Text = "Type a city name. You can add a country after a comma, for example “Springfield, United States”.";
            return;
        }

        var results = CityDatabase.Instance.Search(query, 40);
        ResultsList.ItemsSource = results;
        SearchHint.Text = results.Count == 0
            ? "No matching city. Try fewer letters, or enter coordinates instead."
            : $"{results.Count} match{(results.Count == 1 ? string.Empty : "es")} from the offline city list.";
        if (results.Count > 0)
        {
            ResultsList.SelectedIndex = 0;
        }
    }

    private void ResultsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedCity = ResultsList.SelectedItem as CityRecord;
        UseButton.IsEnabled = _selectedCity is not null;
        SelectedSummary.Text = _selectedCity is null
            ? string.Empty
            : $"{_selectedCity.DisplayName} · {_selectedCity.TimeZoneId}";
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (!_loaded)
        {
            return;
        }

        var search = SearchModeOption.IsChecked == true;
        SearchPanel.Visibility = search ? Visibility.Visible : Visibility.Collapsed;
        ResultsList.Visibility = search ? Visibility.Visible : Visibility.Collapsed;
        CoordinatesPanel.Visibility = search ? Visibility.Collapsed : Visibility.Visible;
        UseButton.IsEnabled = search ? _selectedCity is not null : ValidateCoordinates(out _, out _);
        if (!search)
        {
            SelectedSummary.Text = "Coordinates are used exactly as entered.";
        }
    }

    private void Coordinates_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_loaded)
        {
            return;
        }

        CoordinateError.Visibility = Visibility.Collapsed;
        var valid = ValidateCoordinates(out var latitude, out var longitude);
        UseButton.IsEnabled = valid;
        if (valid && TimeZoneCombo.SelectedItem is null)
        {
            var suggestion = TimeZoneResolver.SuggestZoneId(longitude);
            TimeZoneCombo.SelectedItem = TimeZoneCombo.Items
                .OfType<TimeZoneItem>()
                .FirstOrDefault(item => string.Equals(item.Zone.Id, suggestion, StringComparison.OrdinalIgnoreCase));
        }
    }

    private bool ValidateCoordinates(out double latitude, out double longitude)
    {
        latitude = 0;
        longitude = 0;
        return double.TryParse(LatitudeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out latitude)
               && double.TryParse(LongitudeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out longitude)
               && LocationService.IsValidCoordinate(latitude, longitude);
    }

    private void Use_Click(object sender, RoutedEventArgs e)
    {
        if (SearchModeOption.IsChecked == true)
        {
            if (_selectedCity is null)
            {
                return;
            }

            Result = LocationService.FromCity(_selectedCity);
            DialogResult = true;
            return;
        }

        if (!ValidateCoordinates(out var latitude, out var longitude))
        {
            CoordinateError.Text = "Latitude must be between -90 and 90, longitude between -180 and 180.";
            CoordinateError.Visibility = Visibility.Visible;
            return;
        }

        if (TimeZoneCombo.SelectedItem is not TimeZoneItem timezone)
        {
            CoordinateError.Text = "Choose a timezone for this location.";
            CoordinateError.Visibility = Visibility.Visible;
            return;
        }

        Result = LocationService.Manual(latitude, longitude, timezone.Zone.Id, PlaceNameBox.Text);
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

    public sealed class TimeZoneItem
    {
        public TimeZoneItem(TimeZoneInfo zone) => Zone = zone;

        public TimeZoneInfo Zone { get; }

        public string Display
        {
            get
            {
                var offset = Zone.BaseUtcOffset;
                var sign = offset < TimeSpan.Zero ? "-" : "+";
                return $"{Zone.Id} (UTC{sign}{offset.Duration():hh\\:mm})";
            }
        }
    }
}
