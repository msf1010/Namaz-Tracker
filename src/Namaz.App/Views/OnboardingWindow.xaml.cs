using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Namaz.App.Infrastructure;
using Namaz.App.Services;
using Namaz.App.Views.Dialogs;
using Namaz.Core.Calculation;
using Namaz.Core.Domain;
using Namaz.Core.Scheduling;
using Namaz.Core.Settings;

namespace Namaz.App.Views;

public partial class OnboardingWindow : Window
{
    private readonly AppServices _services;
    private int _step;
    private bool _loading = true;
    private bool _ready;

    public OnboardingWindow(AppServices services)
    {
        _services = services;
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);

        MethodBox.ItemsSource = CalculationMethodCatalog.All;
        MethodBox.DisplayMemberPath = nameof(CalculationMethodDefinition.Name);
        MethodBox.SelectedValuePath = nameof(CalculationMethodDefinition.Id);
        MethodBox.SelectedValue = services.Settings.CalculationMethodId;
        if (MethodBox.SelectedIndex < 0)
        {
            MethodBox.SelectedIndex = 0;
        }

        MadhabShafii.IsChecked = services.Settings.AsrMadhab == AsrMadhab.Shafii;
        MadhabHanafi.IsChecked = services.Settings.AsrMadhab == AsrMadhab.Hanafi;
        RemindersToggle.IsChecked = services.Settings.RemindersEnabled;
        StartWithWindowsToggle.IsChecked = services.Settings.StartWithWindows;

        _loading = false;
        _ready = true;

        SetStep(0);
        UpdateLocationUi();
        UpdateMethodText();
        UpdatePreview();
    }

    private void SetStep(int step)
    {
        _step = Math.Clamp(step, 0, 2);

        StepWelcome.Visibility = _step == 0 ? Visibility.Visible : Visibility.Collapsed;
        StepLocation.Visibility = _step == 1 ? Visibility.Visible : Visibility.Collapsed;
        StepCalculation.Visibility = _step == 2 ? Visibility.Visible : Visibility.Collapsed;

        StepLabel.Text = $"STEP {_step + 1} OF 3";
        var accent = (Brush)FindResource("Accent");
        var line = (Brush)FindResource("Line");
        Dot1.Background = _step >= 0 ? accent : line;
        Dot2.Background = _step >= 1 ? accent : line;
        Dot3.Background = _step >= 2 ? accent : line;

        BackButton.Visibility = _step > 0 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = _step switch
        {
            0 => "Get started",
            1 => "Continue",
            _ => "Finish setup"
        };

        if (_step == 2)
        {
            UpdatePreview();
        }
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_step == 1 && _services.Location is null)
        {
            LocationErrorText.Text = "Please choose a location so prayer times can be calculated.";
            LocationErrorText.Visibility = Visibility.Visible;
            return;
        }

        if (_step == 2)
        {
            Finish();
            return;
        }

        SetStep(_step + 1);
    }

    private void Back_Click(object sender, RoutedEventArgs e) => SetStep(_step - 1);

    private void Finish()
    {
        var settings = _services.Settings.Clone();
        settings.OnboardingCompleted = true;
        settings.CalculationMethodId = MethodBox.SelectedValue as string ?? CalculationMethodCatalog.DefaultId;
        settings.AsrMadhab = MadhabHanafi.IsChecked == true ? AsrMadhab.Hanafi : AsrMadhab.Shafii;
        settings.RemindersEnabled = RemindersToggle.IsChecked == true;
        settings.StartWithWindows = StartWithWindowsToggle.IsChecked == true;

        _services.SaveSettings(settings);
        DialogResult = true;
    }

    // ---------- Location ----------

    private void UpdateLocationUi()
    {
        var location = _services.Location;
        LocationNameText.Text = location?.DisplayName ?? "No location selected";
        LocationDetailText.Text = location is null
            ? "Choose a city, use Windows location, or enter coordinates."
            : $"{location.CoordinatesText} · {location.TimeZoneId}";
        LocationErrorText.Visibility = location is null
            ? LocationErrorText.Visibility
            : Visibility.Collapsed;

        UpdatePreview();
    }

    private void ChooseCity_Click(object sender, RoutedEventArgs e)
    {
        var dialog = LocationPickerDialog.Create(this);
        if (dialog.ShowDialog() == true && dialog.Result is { } location)
        {
            _services.ActivateLocation(location);
            UpdateLocationUi();
        }
    }

    private async void WindowsLocation_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try
        {
            var result = await _services.LocationDetection.DetectWindowsLocationAsync();
            if (!result.Success || result.Location is null)
            {
                MessageDialog.Show(this, "Windows location unavailable",
                    (result.Error ?? "Windows could not determine your location.") +
                    "\n\nYou can search for your city instead.", "OK");
                return;
            }

            _services.ActivateLocation(result.Location);
            UpdateLocationUi();
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void IpLocation_Click(object sender, RoutedEventArgs e)
    {
        if (!MessageDialog.Confirm(this, "Use approximate IP location?",
                "This sends one request to a public IP lookup service (ipwho.is, with ipapi.co as fallback) " +
                "to estimate your city. The result is approximate. No other part of Namaz makes network requests unless you ask it to.",
                "Continue"))
        {
            return;
        }

        SetBusy(true);
        try
        {
            var result = await _services.LocationDetection.DetectIpLocationAsync();
            if (!result.Success || result.Location is null)
            {
                MessageDialog.Show(this, "IP location unavailable",
                    result.Error ?? "The lookup did not return a location.", "OK");
                return;
            }

            _services.ActivateLocation(result.Location);
            UpdateLocationUi();
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        WindowsLocationButton.IsEnabled = !busy;
        IpLocationButton.IsEnabled = !busy;
        WindowsLocationButton.Content = busy ? "Locating…" : "Use Windows location";
    }

    // ---------- Calculation ----------

    private void Method_SelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || !_ready)
        {
            return;
        }

        UpdateMethodText();
        UpdatePreview();
    }

    private void UpdateMethodText()
    {
        var definition = CalculationMethodCatalog.Get(MethodBox.SelectedValue as string);
        MethodText.Text = definition.Description;
    }

    private void UpdatePreview()
    {
        if (PreviewText is null)
        {
            return;
        }

        if (_services.Location is null)
        {
            PreviewText.Text = "Choose a location to see today's prayer times.";
            return;
        }

        var settings = _services.Settings.Clone();
        settings.CalculationMethodId = MethodBox.SelectedValue as string ?? CalculationMethodCatalog.DefaultId;
        settings.AsrMadhab = MadhabHanafi.IsChecked == true ? AsrMadhab.Hanafi : AsrMadhab.Shafii;

        var times = PrayerCalendar.CalculateDay(_services.Schedule.TodayDate, _services.Location, settings);
        var format = settings.ClockFormat;
        PreviewText.Text =
            $"Fajr {PrayerScheduleService.FormatTime(times.Fajr, format)} · " +
            $"Sunrise {PrayerScheduleService.FormatTime(times.Sunrise, format)} · " +
            $"Dhuhr {PrayerScheduleService.FormatTime(times.Dhuhr, format)} · " +
            $"Asr {PrayerScheduleService.FormatTime(times.Asr, format)} · " +
            $"Maghrib {PrayerScheduleService.FormatTime(times.Maghrib, format)} · " +
            $"Isha {PrayerScheduleService.FormatTime(times.Isha, format)}";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
