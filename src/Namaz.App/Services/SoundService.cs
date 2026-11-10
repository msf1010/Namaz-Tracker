using System.IO;
using System.Windows;
using System.Windows.Media;
using Namaz.Core.Settings;

namespace Namaz.App.Services;

public static class SoundService
{
    private static MediaPlayer? _player;
    private static string? _defaultChimePath;

    public static void PlayReminder(AppSettings settings)
    {
        if (!settings.SoundEnabled || settings.SoundVolume <= 0)
        {
            return;
        }

        var path = settings.CustomSoundPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            path = EnsureDefaultChime();
        }

        if (path is null)
        {
            return;
        }

        try
        {
            _player ??= new MediaPlayer();
            _player.Volume = Math.Clamp(settings.SoundVolume / 100.0, 0, 1);
            _player.Open(new Uri(path, UriKind.Absolute));
            _player.Position = TimeSpan.Zero;
            _player.Play();
        }
        catch (Exception ex)
        {
            Infrastructure.Logger.Warn($"Could not play reminder sound: {ex.Message}");
        }
    }

    private static string? EnsureDefaultChime()
    {
        if (_defaultChimePath is not null && File.Exists(_defaultChimePath))
        {
            return _defaultChimePath;
        }

        try
        {
            var resource = Application.GetResourceStream(new Uri("Assets/chime.wav", UriKind.Relative));
            if (resource is null)
            {
                return null;
            }

            var target = Path.Combine(Path.GetTempPath(), "namaz-chime.wav");
            using var stream = resource.Stream;
            using var file = File.Create(target);
            stream.CopyTo(file);
            _defaultChimePath = target;
            return target;
        }
        catch (Exception ex)
        {
            Infrastructure.Logger.Warn($"Could not prepare reminder sound: {ex.Message}");
            return null;
        }
    }
}
