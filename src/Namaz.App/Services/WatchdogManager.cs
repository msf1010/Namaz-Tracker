using System.IO;
using System.Diagnostics;
using System.Security;
using System.Text;
using Namaz.App.Infrastructure;

namespace Namaz.App.Services;

/// <summary>
/// Keeps reminders alive: a per-user Windows scheduled task starts "Namaz.exe --keepalive" every
/// few minutes. That launch does nothing when Namaz is already running or was closed on purpose;
/// it only restarts Namaz (hidden in the tray) when the last session ended without a clean exit.
/// No administrator rights are needed and nothing runs while you are signed out.
/// </summary>
public static class WatchdogManager
{
    public const string KeepAliveArgument = "--keepalive";
    private const string TaskName = "Namaz keepalive";
    private const int IntervalMinutes = 5;

    /// <summary>Creates, refreshes or removes the task in the background.</summary>
    public static void Apply(bool enabled) => Task.Run(() => ApplyBlocking(enabled));

    public static void ApplyBlocking(bool enabled)
    {
        try
        {
            if (enabled)
            {
                Register();
            }
            else
            {
                Remove();
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"Could not update the auto-restart task: {ex.Message}");
        }
    }

    public static void Remove() => RunSchtasks($"/Delete /TN \"{TaskName}\" /F", ignoreFailure: true);

    private static void Register()
    {
        var exe = Environment.ProcessPath;

        // Only the real app: a `dotnet run` host or test runner must never get a task of its own.
        if (string.IsNullOrEmpty(exe)
            || !string.Equals(Path.GetFileName(exe), "Namaz.exe", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // XML (rather than command-line switches) so the task has no 3-day time limit, does not
        // stop on battery, and never starts a second copy while the first is still running.
        var xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Restarts Namaz in the tray if it stopped unexpectedly.</Description>
              </RegistrationInfo>
              <Triggers>
                <TimeTrigger>
                  <Repetition>
                    <Interval>PT{IntervalMinutes}M</Interval>
                    <StopAtDurationEnd>false</StopAtDurationEnd>
                  </Repetition>
                  <StartBoundary>2026-01-01T00:00:00</StartBoundary>
                  <Enabled>true</Enabled>
                </TimeTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>LeastPrivilege</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <StartWhenAvailable>true</StartWhenAvailable>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Enabled>true</Enabled>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(exe)}</Command>
                  <Arguments>{KeepAliveArgument}</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;

        var file = Path.Combine(Path.GetTempPath(), $"namaz-keepalive-{Environment.ProcessId}.xml");
        try
        {
            File.WriteAllText(file, xml, Encoding.Unicode);
            RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{file}\" /F", ignoreFailure: false);
        }
        finally
        {
            try
            {
                File.Delete(file);
            }
            catch
            {
                // A leftover temp file is harmless.
            }
        }
    }

    private static void RunSchtasks(string arguments, bool ignoreFailure)
    {
        using var process = Process.Start(new ProcessStartInfo("schtasks.exe", arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        });

        if (process is null)
        {
            return;
        }

        var error = process.StandardError.ReadToEnd();
        process.WaitForExit(15000);
        if (!ignoreFailure && process.HasExited && process.ExitCode != 0)
        {
            Logger.Warn($"schtasks failed ({process.ExitCode}): {error.Trim()}");
        }
    }
}
