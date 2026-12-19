using Namaz.App.Infrastructure;
using Namaz.Core.Domain;
using Namaz.Core.Reminders;
using Namaz.Core.Settings;
using Namaz.Core.Time;
using Namaz.Data;

namespace Namaz.App.Services;

/// <summary>
/// Composition root for the desktop app: owns the database, current settings/location and the
/// long-lived services. UI windows read state from here and never talk to SQLite directly.
/// </summary>
public sealed class AppServices : IDisposable
{
    public AppUpdater Updater { get; } = new();
    private readonly SystemClock _clock = new();
    private bool _initialized;

    public NamazDatabase Database { get; private set; } = null!;
    public OccurrenceRepository Occurrences { get; private set; } = null!;
    public SettingsRepository SettingsRepository { get; private set; } = null!;
    public LocationRepository Locations { get; private set; } = null!;
    public AppStateRepository State { get; private set; } = null!;
    public BackupService Backups { get; private set; } = null!;
    public ExportService Exporter { get; private set; } = null!;
    public ImportService Importer { get; private set; } = null!;
    public LocationService LocationDetection { get; } = new();
    public PrayerScheduleService Schedule { get; private set; } = null!;
    public ReminderHost Reminders { get; private set; } = null!;

    public AppSettings Settings { get; private set; } = AppSettings.CreateDefault();

    public GeoLocation? Location { get; private set; }

    public DateTimeOffset Now => _clock.UtcNow;

    public event EventHandler? StateChanged;

    public event EventHandler<ReminderDueEventArgs>? ReminderDue;

    public event EventHandler<long>? ReminderWithdrawn;

    public event EventHandler<AppSettings>? SettingsSaved;

    public event EventHandler<GeoLocation>? LocationChanged;

    public void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        AppPaths.EnsureCreated();

        Database = new NamazDatabase(AppPaths.DatabasePath);
        Database.Initialize();

        Occurrences = new OccurrenceRepository(Database);
        SettingsRepository = new SettingsRepository(Database);
        Locations = new LocationRepository(Database);
        State = new AppStateRepository(Database);
        Backups = new BackupService(Database, AppPaths.BackupDirectory);
        Exporter = new ExportService();
        Importer = new ImportService(Occurrences);

        Settings = SettingsRepository.Load();
        Location = ResolveActiveLocation()?.Location;
        Schedule = new PrayerScheduleService(Occurrences, Settings, Location, _clock);
        Schedule.ApplyScheduleChange();
        Schedule.Changed += (_, _) => RaiseStateChanged();

        Reminders = new ReminderHost(Occurrences, Schedule, State, () => Settings,
            _clock, System.Windows.Application.Current.Dispatcher);
        Reminders.ReminderDue += (_, args) => ReminderDue?.Invoke(this, args);
        Reminders.ReminderWithdrawn += (_, id) => ReminderWithdrawn?.Invoke(this, id);
        Reminders.EvaluationCompleted += (_, _) => RaiseStateChanged();

        ThemeManager.Apply(Settings.Theme);
        if (Settings.StartWithWindows && !StartupManager.IsEnabled())
        {
            StartupManager.SetEnabled(true);
        }

        // Also refreshes the task's path if Namaz was moved or updated.
        WatchdogManager.Apply(Settings.AutoRestartWatchdog);

        Logger.Info($"Namaz started. Database: {Database.FilePath}. Location: {Location?.DisplayName ?? "not set"}.");
    }

    private SavedLocation? ResolveActiveLocation()
    {
        if (Settings.ActiveLocationId is { } id)
        {
            var saved = Locations.Get(id);
            if (saved is not null)
            {
                return saved;
            }
        }

        return Locations.GetPrimary();
    }

    public async Task StartRemindersAsync()
    {
        await Reminders.StartAsync();
        RaiseStateChanged();
    }

    /// <summary>Called after the system resumes or the clock changes.</summary>
    public async Task HandleWakeAsync()
    {
        try
        {
            Schedule.ApplyScheduleChange();
            await Reminders.WakeAsync();
            RaiseStateChanged();
        }
        catch (Exception ex)
        {
            Logger.Error("Wake handling failed", ex);
        }
    }

    public void SaveSettings(AppSettings settings, bool applySchedule = true)
    {
        var previous = Settings;
        Settings = settings;
        SettingsRepository.Save(settings);

        var scheduleRelevant =
            previous.CalculationMethodId != settings.CalculationMethodId
            || previous.AsrMadhab != settings.AsrMadhab
            || previous.HighLatitudeRule != settings.HighLatitudeRule
            || previous.CustomFajrAngle != settings.CustomFajrAngle
            || previous.CustomIshaAngle != settings.CustomIshaAngle
            || previous.CustomIshaIntervalMinutes != settings.CustomIshaIntervalMinutes
            || previous.FajrAdjustmentMinutes != settings.FajrAdjustmentMinutes
            || previous.SunriseAdjustmentMinutes != settings.SunriseAdjustmentMinutes
            || previous.DhuhrAdjustmentMinutes != settings.DhuhrAdjustmentMinutes
            || previous.JumuahAdjustmentMinutes != settings.JumuahAdjustmentMinutes
            || previous.AsrAdjustmentMinutes != settings.AsrAdjustmentMinutes
            || previous.MaghribAdjustmentMinutes != settings.MaghribAdjustmentMinutes
            || previous.IshaAdjustmentMinutes != settings.IshaAdjustmentMinutes
            || previous.FixedTimes != settings.FixedTimes;

        Schedule.Update(settings, Location, applySchedule: applySchedule && scheduleRelevant);
        ThemeManager.Apply(settings.Theme);
        StartupManager.SetEnabled(settings.StartWithWindows);
        if (previous.AutoRestartWatchdog != settings.AutoRestartWatchdog)
        {
            WatchdogManager.Apply(settings.AutoRestartWatchdog);
        }

        _ = Reminders.SetPausedAsync(settings.RemindersPaused || !settings.RemindersEnabled);

        SettingsSaved?.Invoke(this, settings);
        RaiseStateChanged();
    }

    public SavedLocation ActivateLocation(GeoLocation location, string? label = null)
    {
        var existing = Locations.GetAll().FirstOrDefault(saved =>
            string.Equals(saved.Location.City, location.City, StringComparison.OrdinalIgnoreCase)
            && Math.Abs(saved.Location.Latitude - location.Latitude) < 0.02
            && Math.Abs(saved.Location.Longitude - location.Longitude) < 0.02);

        long id;
        if (existing is not null)
        {
            Locations.Update(existing.Id, location, existing.Label);
            Locations.SetPrimary(existing.Id);
            id = existing.Id;
        }
        else
        {
            id = Locations.Add(location, label ?? string.Empty, makePrimary: true);
        }

        Locations.MarkUsed(id, Now);

        Settings.ActiveLocationId = id;
        Settings.LocationMode = location.Source == LocationSource.Manual
            ? LocationMode.Manual
            : LocationMode.Automatic;
        SettingsRepository.Save(Settings);

        Location = location;
        Schedule.Update(Settings, Location);
        Schedule.ApplyScheduleChange();
        Schedule.EnsureToday();

        LocationChanged?.Invoke(this, location);
        RaiseStateChanged();
        return Locations.Get(id)!;
    }

    public void DeleteLocation(long id)
    {
        if (Settings.ActiveLocationId == id)
        {
            return;
        }

        Locations.Delete(id);
    }

    public void MarkStatus(
        PrayerOccurrence occurrence,
        PrayerStatus status,
        string? notes = null,
        bool retroactive = false,
        ConfirmationSource source = ConfirmationSource.Manual,
        DateTimeOffset? confirmedAt = null)
    {
        occurrence = Persist(occurrence);
        if (occurrence.Id <= 0)
        {
            return;
        }

        var confirmed = status == PrayerStatus.Prayed ? (DateTimeOffset?)(confirmedAt ?? Now) : null;
        Occurrences.UpdateStatus(occurrence.Id, status, status == PrayerStatus.Unknown ? ConfirmationSource.None : source,
            confirmed, retroactive, notes, updateNotes: true);

        if (status.IsResolved())
        {
            _ = Reminders.NotifyResolvedAsync(occurrence.Id);
        }

        RaiseStateChanged();
    }

    public async Task MarkPrayedAsync(PrayerOccurrence occurrence, bool retroactive = false,
        ConfirmationSource source = ConfirmationSource.Manual)
    {
        occurrence = Persist(occurrence);
        if (occurrence.Id <= 0)
        {
            return;
        }

        Occurrences.UpdateStatus(occurrence.Id, PrayerStatus.Prayed, source, Now, retroactive);
        await Reminders.NotifyResolvedAsync(occurrence.Id);
        RaiseStateChanged();
    }

    /// <summary>History builds lightweight preview rows for days that were never recorded; saving
    /// an edit must materialise the row first or the update would silently match nothing.</summary>
    private PrayerOccurrence Persist(PrayerOccurrence occurrence)
    {
        if (occurrence.Id > 0)
        {
            return occurrence;
        }

        Occurrences.InsertMissing(new[] { occurrence });
        return occurrence.Id > 0
            ? occurrence
            : Occurrences.GetByPrayerDate(occurrence.LocalDate, occurrence.Prayer) ?? occurrence;
    }

    private const string AcknowledgedBacklogKey = "acknowledged_prayer_backlog";

    private HashSet<long> ReadAcknowledgedBacklog() => (State.GetString(AcknowledgedBacklogKey) ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(value => long.TryParse(value, out var id) ? id : 0L)
        .Where(id => id > 0).ToHashSet();

    public void UpdatePrayerBacklog(IEnumerable<PrayerOccurrence> prayers, PrayerStatus status,
        ConfirmationSource source = ConfirmationSource.Manual)
    {
        var updated = Occurrences.UpdateUnresolvedStatuses(prayers.Select(prayer => prayer.Id), status, source, Now);
        if (status == PrayerStatus.Unknown)
        {
            var acknowledged = ReadAcknowledgedBacklog();
            acknowledged.UnionWith(updated);
            State.SetString(AcknowledgedBacklogKey, string.Join(",", acknowledged));
        }
        else
        {
            foreach (var id in updated) _ = Reminders.NotifyResolvedAsync(id);
        }

        RaiseStateChanged();
    }

    public IReadOnlyList<PrayerOccurrence> PrepareRecovery()
    {
        var today = Schedule.TodayDate;
        var heartbeat = State.LastHeartbeat;
        if (heartbeat is null)
        {
            Schedule.EnsureDate(today);
            return Array.Empty<PrayerOccurrence>();
        }

        var start = RecoveryPlanner.RecoveryStartDate(heartbeat.Value, Now, Schedule.Zone);

        Schedule.EnsureWindow(start, today);
        var candidates = Occurrences.GetRange(start, today);
        var acknowledged = ReadAcknowledgedBacklog();
        var recoverable = RecoveryPlanner.FindRecoverable(candidates, heartbeat, Now)
            .Where(prayer => !acknowledged.Contains(prayer.Id)).ToList();
        if (recoverable.Count > 0)
        {
            State.LastRecoveryNotice = Now;
            Logger.Info($"Recovery screen prepared with {recoverable.Count} unresolved prayer(s).");
        }

        return recoverable;
    }

    public IReadOnlyList<PrayerOccurrence> UnresolvedForAttention()
    {
        var today = Schedule.TodayDate;
        var acknowledged = ReadAcknowledgedBacklog();
        return Occurrences.GetUnresolved(today.AddDays(-30), today.AddDays(-1))
            .Where(o => o.Prayer.IsObligatory())
            .Where(o => !acknowledged.Contains(o.Id))
            .Where(o => o.Scheduled <= Now)
            .OrderByDescending(o => o.LocalDate)
            .ThenBy(o => o.Prayer)
            .ToList();
    }

    public async Task RunScheduledBackupAsync()
    {
        if (!Settings.AutoBackupEnabled)
        {
            return;
        }

        var last = State.LastBackup;
        var due = last is null || Now - last.Value >= TimeSpan.FromDays(Settings.AutoBackupEveryDays);
        if (!due)
        {
            return;
        }

        try
        {
            await Task.Run(() =>
            {
                var result = Backups.CreateBackup();
                Backups.Prune(Settings.BackupRetention);
                State.LastBackup = Now;
                Logger.Info($"Automatic backup written to {result.Path}.");
            });
        }
        catch (Exception ex)
        {
            Logger.Error("Automatic backup failed", ex);
        }
    }

    public void ClearHistory(bool alsoLocationsAndSettings)
    {
        try
        {
            Backups.CreateBackup("before-reset");
        }
        catch (Exception ex)
        {
            Logger.Error("Safety backup before reset failed", ex);
        }

        Occurrences.DeleteAll();
        State.ClearRuntimeMarkers();

        if (alsoLocationsAndSettings)
        {
            foreach (var location in Locations.GetAll())
            {
                Locations.Delete(location.Id);
            }

            Settings = AppSettings.CreateDefault();
            SettingsRepository.Save(Settings);
            Location = null;
            Schedule.Update(Settings, null);
            ThemeManager.Apply(Settings.Theme);
            StartupManager.SetEnabled(false);
            _ = Reminders.SetPausedAsync(false);
        }
        else
        {
            Schedule.EnsureToday();
        }

        RaiseStateChanged();
    }

    /// <summary>Dhuhr on a Friday can be prayed as Jumuah instead.</summary>
    public static bool IsFridayDhuhr(PrayerOccurrence occurrence)
        => occurrence.Prayer == Prayer.Dhuhr && occurrence.LocalDate.DayOfWeek == DayOfWeek.Friday;

    /// <summary>On Fridays the Dhuhr slot is Jumuah everywhere, unless the user recorded that
    /// they prayed Dhuhr instead.</summary>
    public bool IsJumuah(Prayer prayer, DateOnly date)
        => prayer == Prayer.Dhuhr && date.DayOfWeek == DayOfWeek.Friday
           && (State.GetJumuahChoice(date) ?? true);

    public bool IsJumuah(PrayerOccurrence occurrence) => IsJumuah(occurrence.Prayer, occurrence.LocalDate);

    /// <summary>Records the choice; null clears it so the slot goes back to the Jumuah default.</summary>
    public void SetJumuah(PrayerOccurrence occurrence, bool? jumuah)
    {
        if (!IsFridayDhuhr(occurrence) || State.GetJumuahChoice(occurrence.LocalDate) == jumuah)
        {
            return;
        }

        State.SetJumuahChoice(occurrence.LocalDate, jumuah);
        RaiseStateChanged();
    }

    private const string HadithShownKey = "hadith_shown";
    private readonly object _hadithLock = new();

    /// <summary>The hadith for a reminder. Which ones were already shown is saved, so none comes
    /// round again until the rest have been shown, even after Namaz restarts.</summary>
    public Hadith? PickHadith(Prayer prayer, bool jumuah)
    {
        lock (_hadithLock)
        {
            try
            {
                var known = HadithLibrary.Catalog.Select(entry => entry.Item.Source).ToHashSet();
                // One "source<TAB>counter" per line. An older save was just a list of sources,
                // so a line without a counter counts as shown once, long ago.
                var lastShown = new Dictionary<string, long>();
                foreach (var line in (State.GetString(HadithShownKey) ?? string.Empty)
                             .Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = line.Split('\t');
                    if (known.Contains(parts[0]))
                    {
                        lastShown[parts[0]] = parts.Length > 1 && long.TryParse(parts[1], out var n) ? n : 1;
                    }
                }

                var hadith = HadithLibrary.Pick(prayer, jumuah, Settings.DisabledHadith, lastShown);
                State.SetString(HadithShownKey,
                    string.Join('\n', lastShown.Select(entry => entry.Key + "\t" + entry.Value)));
                return hadith;
            }
            catch (Exception ex)
            {
                Logger.Warn($"Could not use the hadith history: {ex.Message}");
                return HadithLibrary.Pick(prayer, jumuah, Settings.DisabledHadith, new Dictionary<string, long>());
            }
        }
    }

    public string PrayerLabel(Prayer prayer, DateOnly date)
        => IsJumuah(prayer, date) ? "Jumuah" : prayer.ToDisplayName();

    public string PrayerArabicLabel(Prayer prayer, DateOnly date)
        => IsJumuah(prayer, date) ? "الجمعة" : prayer.ToArabicName();

    public string PrayerLabel(PrayerOccurrence occurrence) => PrayerLabel(occurrence.Prayer, occurrence.LocalDate);

    public string PrayerArabicLabel(PrayerOccurrence occurrence)
        => PrayerArabicLabel(occurrence.Prayer, occurrence.LocalDate);

    public void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Re-reads persisted state after the database file was replaced by a restore.</summary>
    public void ReloadAfterRestore()
    {
        Settings = SettingsRepository.Load();
        Location = ResolveActiveLocation()?.Location;
        Schedule.Update(Settings, Location);
        Schedule.EnsureToday();
        ThemeManager.Apply(Settings.Theme);
        _ = Reminders.SetPausedAsync(Settings.RemindersPaused || !Settings.RemindersEnabled);
        RaiseStateChanged();
    }

    public void Dispose()
    {
        Reminders?.Dispose();
        try
        {
            Database?.Checkpoint();
        }
        catch (Exception ex)
        {
            Logger.Error("Checkpoint at shutdown failed", ex);
        }
    }
}
