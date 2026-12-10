using Namaz.App.Infrastructure;
using Namaz.Core.Settings;
using Velopack;

namespace Namaz.App.Services;

public sealed class AppUpdater
{
    private const string FeedUrl = "https://github.com/msf1010/Namaz-Releases/releases/latest/download/";
    private readonly Lazy<UpdateManager> _manager = new(() => new UpdateManager(FeedUrl));
    private UpdateInfo? _available;

    public bool IsInstalled => _manager.Value.IsInstalled;
    public bool IsBusy { get; private set; }
    public string? AvailableVersion => _available?.TargetFullRelease.Version.ToString();
    public string Status { get; private set; } = "Updates have not been checked yet.";
    public event EventHandler? Changed;

    public async Task CheckAsync(Func<AppUpdateMode?> readMode)
    {
        if (!IsInstalled || IsBusy || readMode() is null) return;

        IsBusy = true;
        SetStatus("Checking for updates…");
        try
        {
            _available = await _manager.Value.CheckForUpdatesAsync();
            if (_available is null)
            {
                SetStatus("Namaz is up to date.");
            }
            else if (readMode() == AppUpdateMode.Automatic)
            {
                await DownloadAsync(_available);
                if (readMode() == AppUpdateMode.Automatic)
                {
                    SetStatus($"Version {AvailableVersion} is ready. It will install when you exit Namaz.");
                }
            }
            else
            {
                SetStatus($"Version {AvailableVersion} is available.");
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"Namaz update check or download failed: {ex.Message}");
            SetStatus("Could not check or download updates. Try again in a moment.");
        }
        finally
        {
            IsBusy = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task<bool> PrepareManualInstallAsync()
    {
        if (IsBusy || _available is not { } update) return false;

        IsBusy = true;
        try
        {
            await DownloadAsync(update);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Warn($"Namaz manual update download failed: {ex.Message}");
            SetStatus("Could not download the update. Try again in a moment.");
            return false;
        }
        finally
        {
            IsBusy = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task DownloadAsync(UpdateInfo update)
    {
        if (!Equals(_manager.Value.UpdatePendingRestart?.Version, update.TargetFullRelease.Version))
        {
            SetStatus($"Downloading version {update.TargetFullRelease.Version}…");
            await _manager.Value.DownloadUpdatesAsync(update);
        }

        SetStatus($"Version {update.TargetFullRelease.Version} is ready to install.");
    }

    public bool TryScheduleInstall(bool restart)
    {
        try
        {
            if (!IsInstalled || _manager.Value.UpdatePendingRestart is not { } pending) return false;

            _manager.Value.WaitExitThenApplyUpdates(pending, silent: true, restart: restart);
            Logger.Info($"Scheduled Namaz {pending.Version} to install on exit.");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Warn($"Could not start the Namaz updater: {ex.Message}");
            SetStatus("Could not start the installer. Try again in a moment.");
            return false;
        }
    }

    private void SetStatus(string status)
    {
        Status = status;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
