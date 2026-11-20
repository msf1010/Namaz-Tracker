using Namaz.App.Infrastructure;
using Velopack;
using Velopack.Sources;

namespace Namaz.App.Services;

/// <summary>
/// Quietly checks GitHub Releases for a newer version of an installed copy of Namaz, downloads it
/// in the background and applies it the next time Namaz is closed. Does nothing for a copy that
/// was not installed with the setup (for example a build run from a source folder).
/// </summary>
public static class AppUpdater
{
    // Public repo that holds only installers. The source code lives in the private Namaz-Tracker repo.
    private const string RepositoryUrl = "https://github.com/msf1010/Namaz-Releases";

    public static async Task CheckInBackgroundAsync()
    {
        try
        {
            var manager = new UpdateManager(new GithubSource(RepositoryUrl, null, false));
            if (!manager.IsInstalled)
            {
                return;
            }

            var update = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (update is null)
            {
                return;
            }

            Logger.Info($"Update {update.TargetFullRelease.Version} found; downloading.");
            await manager.DownloadUpdatesAsync(update).ConfigureAwait(false);

            // Installs when Namaz next exits, so a prayer reminder is never interrupted.
            manager.WaitExitThenApplyUpdates(update.TargetFullRelease, silent: true, restart: false);
            Logger.Info("Update downloaded; it will be installed when Namaz closes.");
        }
        catch (Exception ex)
        {
            // Offline or rate limited: try again next launch.
            Logger.Warn($"Update check failed: {ex.Message}");
        }
    }
}
