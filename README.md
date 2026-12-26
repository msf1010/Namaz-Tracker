# Namaz — Prayer Tracker

<p align="center">
  <img src="assets-work/icon-preview.png" alt="Namaz icon" width="96"/>
</p>

A native Windows 11 desktop app that calculates the five daily prayer times, reminds you when a
prayer is due, and keeps an honest local record of what you actually prayed. No account, no
cloud, no telemetry — your history lives in a single SQLite file on your PC.

Built as a WPF app (.NET 8) on top of a UI-free calculation and reminder core, so the reminder
engine keeps working independently of the dashboard.

---

## Table of contents

- [Design rules](#design-rules)
- [Features](#features)
- [Prayer time calculation](#prayer-time-calculation)
- [Reminder engine](#reminder-engine)
- [Recovery after downtime](#recovery-after-downtime)
- [Record model and immutability](#record-model-and-immutability)
- [History and statistics](#history-and-statistics)
- [Data storage, backup and privacy](#data-storage-backup-and-privacy)
- [Settings reference](#settings-reference)
- [Build and run](#build-and-run)
- [Tests](#tests)
- [Packaging and install](#packaging-and-install)
- [Project layout](#project-layout)
- [Troubleshooting](#troubleshooting)
- [Limitations](#limitations)
- [Uninstall](#uninstall)

---

## Design rules

These five rules shaped every screen and every line of the engine:

1. **Silence is not a missed prayer.** An unrecorded prayer stays `Unknown`/`Pending` until you
   answer. Only your explicit choices produce *Prayed*, *Missed* or *Qaza*. Nothing in the
   app — not the reminder, not startup recovery, not statistics — reclassifies silence as a
   miss.
2. **History is immutable.** Every occurrence snapshots the scheduled time, timezone, location
   and calculation method it was created with. Moving city or changing the method only
   recalculates prayers that have not happened yet; yesterday's rows keep their original times
   and location.
3. **Recovery instead of guilt.** The dashboard lists unresolved prayers after downtime.
   You can update them individually or in bulk while reminders run.
4. **Everything is local.** SQLite in `%LOCALAPPDATA%\Namaz`. Calculation, reminders,
   recovery, statistics, backup, export/import and the integrity check all work offline. The
   only optional network call is an IP-based location lookup that you actively trigger.
5. **The reminder engine does not depend on the UI.** `Namaz.Core` contains a UI-free state
   machine with persisted due times, snooze and stop state. Closing the window leaves it in the
   tray, a crash is recovered on the next start, and only one reminder window can be active at
   a time.

A sixth entry, **Tahajjud**, is tracked alongside the five obligatory prayers: it is calculated
as the last third of the night before Fajr, recorded in history, but **never reminded**, never
included in recovery prompts, and never counted in consistency figures or streaks.

---

## Features

### Prayer times

- Nine built-in calculation methods plus a custom one (see [table](#prayer-time-calculation)).
- Hanafi or Shafiʿi Asr.
- High-latitude rules: middle of the night, one-seventh of the night, angle-based.
- Per-prayer minute offsets (Fajr, Sunrise, Dhuhr, Asr, Maghrib, Isha).
- Optional custom Fajr/Isha angles or an Isha interval (e.g. 90 minutes after Maghrib).
- Timezone and DST resolved per location through the Windows timezone database, so a saved
  Karachi day stays correct when the clock format or timezone changes later.

### Reminders

- A borderless popup with **Yes, I prayed**, **Not yet**, **Remind me later (n min)** and
  **Mark manually**.
- When the reminder is late, the popup states the delay in red (for example
  *"You are already 37 minutes late"*), so a delayed reminder is never mistaken for the
  prayer time itself.
- Configurable repeat interval, snooze length, auto-close countdown, always-on-top, position,
  sound, volume and quiet hours.
- Per-prayer reminder switches (obligatory prayers only).
- A single active popup; attempts are counted and persisted ("Reminder 4 · still waiting for
  your answer").
- Pause and resume from the tray at any time.

### Record keeping

- Dashboard for today with the five obligatory prayers, progress segments and obligation count,
  plus Tahajjud as an optional card.
- History by day, week, month and year, with notes, filters and status editing.
- The month view stops at today: future dates are not drawn, because there is nothing to
  record yet.
- Find-records search across all dates and prayers.
- Statistics: consistency over a window, per-prayer breakdown, day heat-map, current and
  longest streaks.
- Retroactive marking for past days.

### Windows 11 feel

- Borderless shell with the native DWM rounded corners and dark title-bar preference.
- The window always opens maximized, whether launched from a shortcut or restored from the
  notification area.
- With more than one monitor connected, *Settings → Screens* chooses the display the window
  opens on and the display reminders appear on. Each display is listed by number, resolution
  and position relative to the primary one, and both choices also govern maximized restores
  from the tray. If a chosen monitor is unplugged, the primary display is used until it
  returns.
- Minimize and Close both move the app to the notification area, where it keeps running and
  reminders continue. At Windows sign-in it can start silently in the tray (*Settings →
  Start minimized*).
- Short fades and scales when the window is restored from the tray, sent to the tray,
  minimized, maximized/restored, when pages change, and when the reminder card opens or
  closes.
- All motion is skipped when Windows animation effects are turned off in
  *Settings → Accessibility → Visual effects*, matching the rest of the OS.

### Data tools

- JSON and CSV export, JSON and CSV import (merge-safe).
- Automatic daily backups with retention, plus manual backups.
- Integrity check and restore.
- Reset, with an explicit warning.

### Windows integration

- Tray icon with a pause badge, today's remaining times and a quick menu.
- Close-to-tray, optional start with Windows (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`).
- Single instance — a second launch activates the existing window.
- Light and dark themes that follow the system by default.

---

## Prayer time calculation

`PrayerCalculator` implements the standard solar equations (Meeus-style declination and equation
of time) and works entirely in `DateTimeOffset`, so daylight-saving transitions cannot shift a
scheduled time by an hour.

| Method | Fajr angle | Isha | Notes |
| --- | --- | --- | --- |
| Muslim World League (MWL) | 18° | 17° | Default |
| Islamic Society of North America (ISNA) | 15° | 15° | |
| University of Islamic Sciences, Karachi | 18° | 18° | |
| Umm al-Qura, Makkah | 18.5° | 90 min after Maghrib | |
| Egyptian General Authority | 19.5° | 17.5° | |
| Dubai | 18.2° | 18.2° | Dubai offsets |
| Qatar | 18° | 90 min after Maghrib | |
| Kuwait | 18° | 17.5° | |
| Singapore (MUIS) | 20° | 18° | |
| Diyanet (Turkey) | 18° | 17° | |
| Custom | your angle | your angle or interval | Based on 18°/17° |

**Asr** uses the shadow ratio: Shafiʿi (shadow = 1× object) or Hanafi (2×).

**Sunrise** is computed for the high-latitude rule and shown on the dashboard; it is not a
prayer and is never reminded.

**High latitudes.** When the sun never reaches the required depression angle, the app falls back
to the configured rule (middle of the night, one-seventh, or angle-based), so prayers still get
a defensible time instead of disappearing.

**Tahajjud** starts at the beginning of the last third of the night that ends at that day's
Fajr:

```
lastThird = previousMaghrib + 2/3 × (thisFajr − previousMaghrib)
```

The span is measured in absolute time so a DST change between Maghrib and Fajr is handled
correctly. If the window is implausible (polar day, extreme latitude), the fallback is
`Fajr − 2h`.

**Manual correction.** Every prayer's calculated time is rounded to the minute. Per-prayer
offsets in Settings are applied after calculation and are snapshotted with the record, so
changing them later cannot rewrite history.

---

## Reminder engine

```
ReminderHost (WPF dispatcher timer, 15 s)      UI shell, tray, popup
        │                                              ▲
        ▼                                              │ ReminderDue / ReminderWithdrawn
ReminderEngine (Namaz.Core)  ── persisted state ──►  SQLite reminder_state
        │
        └─ ReminderPolicy built from AppSettings on every evaluation
```

- **No UI, no database dependency.** `ReminderEngine` receives an `IReminderStore`, an `IClock`,
  a policy provider and a timezone provider. It can be driven headlessly — the test suite does
  exactly that.
- **Persisted state.** For each occurrence the engine stores `next_due_utc`, `snooze_until_utc`,
  `last_shown_utc`, `reminder_count`, a stopped flag and a stop reason. A crash between ticks
  loses nothing.
- **Evaluation.** On each tick the engine finds obligatory prayers that are unresolved, due and
  not snoozed, keeps only those whose own window is still open, picks the earliest, marks it as
  shown and raises `ReminderDue`. Non-obligatory prayers (Tahajjud) are never candidates.
- **On-time window.** A prayer is reminded only from its start until the next obligatory prayer
  starts (Isha until the next Fajr). When that next time arrives the earlier prayer is no longer
  offered, its popup is withdrawn, and it is left as *Not recorded* — never automatically
  marked missed — so it can still be recorded by hand later.
- **Popup lifecycle.** Only one popup is active. If it stays open longer than 20 minutes the
  engine treats it as abandoned and can re-evaluate. Closing the popup never records a status.
- **Actions map to state:**
  - *Yes, I prayed* → records `Prayed` with `ConfirmationSource.Reminder`; retroactive if the
    prayer is from a past day.
  - *Not yet* → keeps the record unresolved (`Pending`) and re-arms it in `interval` minutes
    while the prayer's window is open. Once the next prayer starts it returns to *Not recorded*.
  - *Remind me later* → snoozes it for the configured snooze length.
  - *Mark manually* → opens the editor; the engine keeps offering the prayer if the editor is
    cancelled.
  - *Dismiss* → either re-arms it (if "keep reminding after dismiss" is on) or stops reminders
    for that occurrence. The record stays unresolved either way.
- **Quiet hours** are evaluated in the location's timezone and suppress popups without losing
  state; reminders resume when the window ends.
- **Why it is separate.** The engine has no reference to WPF, so a dashboard crash cannot stop
  the timer from advancing, and a restart reads the same persisted due times.

---

## Recovery after downtime

`RecoveryPlanner` compares the persisted heartbeat with the current time:

```
offlineStart = lastHeartbeat − 30 min (crash guard)
cutoff       = max(offlineStart, now − 7 days)
```

At startup the app fills missing schedules from the cutoff date through today and starts
reminders. **Prayers awaiting an update** on the dashboard lists unresolved obligatory prayers
from the past 30 days and today's closed prayer windows. You can mark them *Prayed*, *Missed*
or *Qaza* individually or in bulk. Older records are available in History.

The Qaza tracker records when you make up a prayer and lets you undo that completion.
The original Qaza status and streak calculation stay intact.

---

## Record model and immutability

A record (`PrayerOccurrence`) stores:

| Field | Meaning |
| --- | --- |
| `local_date` | The prayer's local calendar day |
| `prayer` | Fajr / Dhuhr / Asr / Maghrib / Isha / Tahajjud |
| `scheduled_utc`, `scheduled_local_text`, `scheduled_offset_minutes` | The exact scheduled instant |
| `timezone_id` | The timezone used when the day was created |
| `city`, `region`, `country`, `latitude`, `longitude`, `location_source` | The location snapshot |
| `calc_method`, `asr_madhab` | The method snapshot |
| `status` | `Unknown`, `Pending`, `Prayed`, `Missed`, `Qaza` |
| `confirmed_utc`, `confirmation_source` | When and how you answered |
| `is_retroactive`, `is_recovered`, `notes` | Provenance and free text |

`UNIQUE(local_date, prayer)` guarantees one record per prayer per day. When the location,
method or offsets change, the app regenerates only occurrences in the future; rows already
created are left untouched.

`Unknown` and `Pending` are both *unresolved*: they appear as "awaiting confirmation" and are
never displayed as missed.

---

## History and statistics

- **Consistency** = prayed ÷ (prayed + missed + qaza). Unknown and pending entries are
  excluded from the denominator, so an unanswered day does not drag the percentage down.
- **Streaks** count consecutive days where all five obligatory prayers are recorded as prayed.
  A day with unknowns does not break a streak by being *missed*; it simply does not extend it.
- **Heat-map** colours days by how many of the five obligatory prayers were prayed.
- **Breakdown** always shows the five obligatory prayers. Tahajjud is recorded separately and
  never enters these figures; filtering explicitly by Tahajjud shows its own count.

---

## Data storage, backup and privacy

| Path | Contents |
| --- | --- |
| `%LOCALAPPDATA%\Namaz\namaz.db` | Prayer records, locations, settings, reminder state (SQLite, WAL mode) |
| `%LOCALAPPDATA%\Namaz\backups\` | Automatic and manual backups (`namaz-*.db`) |
| `%LOCALAPPDATA%\Namaz\logs\` | Plain-text log, one file per month |
| `%LOCALAPPDATA%\Programs\Namaz\` | The installed application |
| `%USERPROFILE%\Documents\Namaz Exports\` | Default folder for CSV/JSON exports |

Schema (version 1):

- `locations` — saved places, one flagged primary.
- `occurrences` — the immutable prayer records described above.
- `reminder_state` — per-occurrence engine state.
- `settings` — a single JSON document (`app`), validated and clamped on load.
- `app_state` — heartbeat, onboarding flag, recovery notice timestamp and similar key/values.

**Network use.** None by default. The IP-based location lookup runs only if you press that
button, and the app sends nothing else. Coordinates from Windows geolocation stay on the
machine; the city search uses a bundled offline GeoNames extract (`Assets/cities.tsv`).

**Export formats.**

- CSV — one row per occurrence with status, scheduled time, timezone, location, method,
  confirmation, flags and notes. Quoted per RFC 4180.
- JSON — `format: "namaz-prayer-history"`, `version: 1`, an array of records.
- Import merges by date + prayer. An existing resolved record is never downgraded by an
  unknown row, and imported rows are tagged with `ConfirmationSource.Import`.

---

## Settings reference

| Setting | Default | Notes |
| --- | --- | --- |
| Theme | System | Light / Dark / System |
| Clock format | 12-hour | 12 or 24 hour |
| Start with Windows | off | Per-user `Run` entry |
| Start minimized | off | Stay in the tray when Windows starts |
| Close to tray | on | Closing also hides the window (minimize hides too) |
| Show sunrise | on | Dashboard/info only |
| Window screen | Primary | With two or more monitors: where the window opens and maximizes |
| Reminder screen | Primary | With two or more monitors: where reminder cards appear |
| Location mode | Automatic | Automatic, saved list or manual; the first launch asks |
| Refresh location daily | on | Only for geolocation-based locations |
| Calculation method | MWL | See the method table |
| Asr madhab | Shafiʿi | Hanafi or Shafiʿi |
| High-latitude rule | Middle of the night | Middle, one-seventh, angle |
| Custom Fajr/Isha angle | off | Degrees |
| Custom Isha interval | off | Minutes after Maghrib |
| Per-prayer offsets | 0 | −60…+60 minutes, applied on top of the method's own offsets |
| Reminders enabled | on | Master switch |
| Reminders paused | off | Tray toggle |
| Repeat interval | 2 min | 1–720 |
| Snooze length | 10 min | 1–720 |
| Per-prayer reminders | all on | Five obligatory prayers only |
| Quiet hours | off | 22:30–05:00 by default |
| Persistent popup | on | Stays until answered |
| Always on top | on | |
| Allow dismiss | on | Shows the close button |
| Keep reminding after dismiss | on | Otherwise dismiss stops that occurrence |
| Auto-close | 0 s | 0 = never |
| Popup position | Center | Center, top-right, bottom-right, bottom-left |
| Sound / volume | on / 70 | Bundled chime or your own WAV |
| Automatic backup | on | Daily |
| Backup retention | 14 | Files kept |

Settings are validated and clamped when loaded, so a hand-edited database cannot put the app
into an invalid state.

---

## Build and run

Requirements:

- Windows 10 19041 or later (Windows 11 recommended).
- .NET SDK 8.0 (`dotnet --version` ≥ 8.0).

```powershell
dotnet restore Namaz.sln
dotnet build Namaz.sln -c Release
dotnet test Namaz.sln -c Release
dotnet run --project src/Namaz.App/Namaz.App.csproj
```

The app targets `net8.0-windows10.0.19041.0` with WPF and WinForms (for the tray icon and
notifications) enabled. Debug builds still require the .NET 8 desktop runtime; the packaged
build is self-contained.

A small calculation probe prints London's July times under all three high-latitude rules — handy
for checking extreme-latitude behaviour:

```powershell
dotnet run --project tools/CalcProbe
```

---

## Tests

The suite is UI-free and runs in seconds:

| Project | Covers |
| --- | --- |
| `tests/Namaz.Core.Tests` | Solar calculation, high-latitude fallbacks, Tahajjud window, DST boundaries, reminder state machine, recovery planner, statistics and streaks |
| `tests/Namaz.Data.Tests` | Schema creation, repositories, immutability on relocations, CSV/JSON export and import, backup pruning and restore, integrity checks |

Current status: **65 tests passing** (41 core, 24 data).

```powershell
dotnet test Namaz.sln -c Release
```

---

## Packaging and install

Download the Windows setup from [Namaz Releases](https://github.com/msf1010/Namaz-Releases/releases/latest).
Copies installed with this setup check for updates at launch and apply downloaded updates after Namaz exits.
The release notes link to the matching source tag.

`tools/install.ps1` builds a self-contained `win-x64` publish, installs it per user and
recreates shortcuts:

```powershell
powershell -ExecutionPolicy Bypass -File tools/install.ps1
```

What it does:

1. `dotnet publish src/Namaz.App -c Release -r win-x64 --self-contained true -o dist/Namaz`
2. Copies `dist/Namaz/*` to `%LOCALAPPDATA%\Programs\Namaz`
3. Creates `Namaz.lnk` on the Desktop and in the Start Menu, using the app icon

It never touches `%LOCALAPPDATA%\Namaz`, so reinstalling or updating keeps your prayer history.
No administrator rights are required.

---

## Project layout

```
Directory.Build.props          Shared MSBuild settings (nullable, latest C#, version)
Namaz.sln

src/Namaz.Core/
  Domain/                      Prayer, statuses, occurrence, location models
  Calculation/                 Solar equations, method catalog, daily times, Tahajjud
  Scheduling/                  Builds a day's occurrences from settings + location
  Reminders/                   ReminderEngine, policy, recovery planner (no UI)
  Analytics/                   Counts, streaks, per-prayer statistics
  Settings/                    AppSettings, defaults, validation
  Time/                        Clock abstraction, timezone resolution

src/Namaz.Data/
  NamazDatabase.cs             Schema creation and WAL setup
  OccurrenceRepository.cs      Records, status transitions, reminder-state persistence
  LocationRepository.cs        Saved locations
  SettingsRepository.cs        JSON settings document
  BackupService.cs             Create, verify, restore, prune
  ExportService.cs             CSV/JSON writers
  ImportService.cs             CSV/JSON readers with merge rules

src/Namaz.App/
  App.xaml(.cs)                Startup, single instance, recovery, reminder actions
  Views/ShellWindow            Custom caption, navigation
  Views/Pages/                 Dashboard, History, Statistics, Settings
  Views/ReminderPopup          The reminder card
  Views/Pages/QazaView         Qaza tracker and completion dates
  Views/Dialogs/               Prayer editor, find records, location picker
  Services/                    ReminderHost, tray, location, theme, startup
  Infrastructure/ScreenTargets Monitor names, labels and physical-pixel window placement
  Themes/                      Colors, styles, control templates
  Assets/                      Icon, chime, offline city list

tests/                         xUnit suites for core and data
tools/                         install.ps1, CalcProbe
assets-work/                   Icon/chime/city-list generation scripts and previews
```

---

## Troubleshooting

**The window disappeared after I closed it.** That is close-to-tray. Use the tray icon → *Open*
or double-click it. To quit fully, use *Exit* in the tray menu.

**No reminder appeared.** Check *Reminders enabled*, *Paused*, the per-prayer switches and
quiet hours. The popup only fires for an unanswered prayer whose scheduled time has passed.
Tahajjud never produces reminders.

**Times differ from my mosque by a minute or two.** Pick the method your mosque uses, adjust
the per-prayer offsets, and remember that offsets only affect future days — history stays
stable by design.

**I moved to another city.** Change the location; only future occurrences are recalculated.
Past days keep their original city and times.

**The app was closed for a week.** On launch, the Welcome-back screen offers the prayers from
the downtime window (up to 7 days). Older unresolved days stay in History.

**A backup restore.** Settings → Data → Restore from backup; a safety backup of the current
database is created first.

**Logs.** `%LOCALAPPDATA%\Namaz\logs\` contains a daily text log with startup, reminder and
backup events — no prayer content.

---

## Limitations

- Windows only; the UI is WPF.
- Times are calculated, not announced by a local authority. Confirm your mosque's method and
  offsets; this app is a tracker, not a fatwa.
- No cloud sync — by design. Move data between machines with JSON/CSV export.
- Automatic location depends on Windows location services being enabled; otherwise use the city
  search or coordinates.
- Tahajjud history begins when the feature was added; earlier days correctly show no Tahajjud
  entry instead of fabricated data.

---

## Uninstall

1. Exit Namaz from the tray menu (closing the window only hides it).
2. Delete `%LOCALAPPDATA%\Programs\Namaz` and the two `Namaz` shortcuts.
3. Optional: delete `%LOCALAPPDATA%\Namaz` — this permanently removes prayer history,
   settings, logs and automatic backups. Export first from Settings if you want a copy.

---

*Personal project. No license is granted unless one is added to the repository.*
