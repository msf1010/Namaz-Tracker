using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Namaz.App.Infrastructure;

internal static class ReminderFocus
{
    public static bool TryActivate(Window reminder)
    {
        if (reminder.Activate()) return true;

        var handle = new WindowInteropHelper(reminder).Handle;
        var foreground = GetForegroundWindow();
        if (handle == 0 || foreground == 0) return false;

        var foregroundThread = GetWindowThreadProcessId(foreground, 0);
        var reminderThread = GetWindowThreadProcessId(handle, 0);
        if (foregroundThread == 0 || reminderThread == 0) return false;
        if (foregroundThread == reminderThread) return SetForegroundWindow(handle);

        // Attach only for the activation call so the reminder does not share input afterward.
        if (!AttachThreadInput(reminderThread, foregroundThread, true)) return false;
        try
        {
            return SetForegroundWindow(handle);
        }
        finally
        {
            AttachThreadInput(reminderThread, foregroundThread, false);
        }
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, nint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint thread, uint target, [MarshalAs(UnmanagedType.Bool)] bool attach);
}
