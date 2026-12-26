using System.Reflection;
using System.Windows;
using Namaz.App.Views.Dialogs;

namespace Namaz.App.Services;

/// <summary>
/// Shows a one-time "What's new" popup the first time a newly updated version is opened.
/// Add an entry to <see cref="Notes"/> for every release you publish.
/// </summary>
public static class WhatsNew
{
    private const string SeenKey = "whats_new_seen_version";

    // Keep each note to one short line, written for the person using the app.
    private static readonly Dictionary<string, string[]> Notes = new()
    {
        ["1.2.7"] = new[]
        {
            "Reminders start right away. Review overdue prayers on the dashboard, individually or in bulk.",
            "Upcoming prayers appear separately. Statistics count only prayers already due, and History offers recording options when each prayer is due.",
            "Use the Qaza tracker to mark a prayer as made up or undo it. Namaz saves the date and keeps your original Qaza entry and streak.",
            "Select a day in the 12-week Statistics grid to open its prayer history. The grid now shows months and weekdays."
        },
        ["1.2.5"] = new[]
        {
            "Set fixed local prayer times, including a separate Friday Jumuah time, under Settings → Calculation.",
            "The dashboard shows sunrise when Isha or Fajr is next. Today's progress shows prayer counts and the link to today's records."
        },
        ["1.2.4"] = new[]
        {
            "Choose automatic or manual app updates under Settings → About. In manual mode, look for Update available to install and restart.",
            "Reminders now request keyboard focus when they appear and briefly block held arrow-key repeats after Not yet or Remind me later."
        },
        ["1.2.3"] = new[] { "General Bug fixes" },
        ["1.2.1"] = new[]
        {
            "Islamic Calendar: browse Hijri months, adjust dates for local moon sightings, and see daily prayer counts with links to your records.",
            "Ramadan: see the monthly Fajr and iftar timetable, live countdowns, and optional advance reminders.",
            "Jumuah: set a separate Friday prayer time adjustment in Settings → Calculation.",
            "Today's Salah: upcoming cards show larger times. The status and buttons appear when each prayer is due.",
            "The الحمد لله confirmation now starts fading after 1.5 seconds."
        },
        ["1.1.3"] = new[]
        {
            "Reminders now show a short authentic hadith about that prayer, with its source (Bukhari, Muslim and so on). Jumuah gets its own on Fridays. You can turn this off, or untick any hadith you do not want, in Settings → Reminders.",
            "A Qaza or missed prayer now ends your current streak straight away, instead of when the day is over.",
            "Auto-restart is more reliable: Namaz comes back in the tray if it was closed by something other than you. Choosing Exit in the tray menu is still respected.",
            "Settings has tabs at the top, so you can jump straight to General, Location, Calculation, Reminders, Data or About."
        },
        ["1.1.2"] = new[]
        {
            "Auto-restart: if Namaz ever stops unexpectedly, it now restarts itself in the tray so you do not miss reminders. You can turn this off in Settings → General.",
            "The reminder no longer has a \"Mark manually\" button. To record a prayer by hand, use Edit on the dashboard or in Prayer history.",
            "This \"What's new\" note now appears once after each update."
        }
    };

    public static string CurrentVersion
    {
        get
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            return version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    /// <param name="existingUser">False on the very first run of a fresh install, which has
    /// nothing to compare against and so shows nothing.</param>
    public static void ShowIfNew(AppServices services, Window? owner, bool existingUser)
    {
        var current = CurrentVersion;
        var seen = services.State.GetString(SeenKey);
        if (seen == current)
        {
            return;
        }

        services.State.SetString(SeenKey, current);

        // A missing marker on an existing install means it was updated from a build that did not
        // keep one, so that still counts as "new".
        if (seen is null && !existingUser)
        {
            return;
        }

        if (!Notes.TryGetValue(current, out var notes))
        {
            return;
        }

        MessageDialog.Show(owner, $"What's new in Namaz {current}",
            string.Join("\n\n", notes.Select(note => "•  " + note)), "Got it");
    }
}
