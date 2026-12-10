using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;

namespace Namaz.App.Infrastructure;

internal sealed class ArrowRepeatShield
{
    private const int LowLevelKeyboard = 13;
    private const int KeyUp = 0x0101;
    private const int SystemKeyUp = 0x0105;
    private readonly int _virtualKey;
    private readonly HookCallback _callback;
    private readonly DispatcherTimer _timeout = new() { Interval = TimeSpan.FromSeconds(4) };
    private nint _hook;

    private ArrowRepeatShield(int virtualKey)
    {
        _virtualKey = virtualKey;
        _callback = FilterArrow;
        _timeout.Tick += (_, _) => Stop();
    }

    public static void Start(Key arrow)
    {
        var virtualKey = KeyInterop.VirtualKeyFromKey(arrow);
        var shield = new ArrowRepeatShield(virtualKey);
        shield._hook = SetWindowsHookEx(LowLevelKeyboard, shield._callback, GetModuleHandle(null), 0);
        if (shield._hook == 0)
        {
            Logger.Warn($"Could not suppress reminder arrow repeats: {Marshal.GetLastWin32Error()}.");
            return;
        }

        shield._timeout.Start();
        if (GetAsyncKeyState(virtualKey) >= 0) shield.Stop();
    }

    private nint FilterArrow(int code, nint message, nint data)
    {
        // The first field of KBDLLHOOKSTRUCT is the virtual-key code.
        if (code < 0 || Marshal.ReadInt32(data) != _virtualKey)
        {
            return CallNextHookEx(0, code, message, data);
        }

        if (message == KeyUp || message == SystemKeyUp) Stop();
        return 1;
    }

    private void Stop()
    {
        _timeout.Stop();
        if (_hook == 0) return;
        UnhookWindowsHookEx(_hook);
        _hook = 0;
    }

    private delegate nint HookCallback(int code, nint message, nint data);

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static extern nint SetWindowsHookEx(int hook, HookCallback callback, nint module, uint threadId);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? moduleName);
}
