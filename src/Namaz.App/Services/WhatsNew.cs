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
