using Microsoft.Win32;
using System.Windows;
using Namaz.Core.Domain;

namespace Namaz.App.Infrastructure;

public static class ThemeManager
{
    private static Application? _app;
    private static ThemeMode _mode = ThemeMode.System;

    public static event EventHandler? ThemeApplied;

    public static bool IsDark { get; private set; }

    public static void Initialize(Application app, ThemeMode mode)
    {
        _app = app;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Apply(mode);
    }

    public static void Apply(ThemeMode mode)
    {
        _mode = mode;
        IsDark = mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => IsSystemDark()
        };

        if (_app is null)
        {
            return;
        }

        var source = new Uri(IsDark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative);
        var dictionaries = _app.Resources.MergedDictionaries;
        var replacement = new ResourceDictionary { Source = source };
        if (dictionaries.Count > 0)
        {
            dictionaries[0] = replacement;
        }
        else
        {
            dictionaries.Add(replacement);
        }

        ThemeApplied?.Invoke(null, EventArgs.Empty);
    }

    public static void ApplyToWindow(Window window) => WindowEffects.Apply(window, IsDark);

    private static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int intValue && intValue == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color && _mode == ThemeMode.System)
        {
            Application.Current?.Dispatcher.BeginInvoke(() => Apply(ThemeMode.System));
        }
    }
}
