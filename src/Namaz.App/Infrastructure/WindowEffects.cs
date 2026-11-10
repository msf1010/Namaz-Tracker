using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Namaz.App.Infrastructure;

/// <summary>Applies Windows 11 window polish (rounded corners, dark title bar) with graceful
/// fallbacks on older Windows versions.</summary>
public static class WindowEffects
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaSystemBackdropType = 38;

    public static void Apply(Window window, bool dark, bool rounded = true)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        TrySet(handle, DwmwaUseImmersiveDarkMode, dark ? 1 : 0);
        TrySet(handle, DwmwaWindowCornerPreference, rounded ? 2 : 1);
        TrySet(handle, DwmwaSystemBackdropType, 2);
    }

    private static void TrySet(IntPtr handle, int attribute, int value)
    {
        try
        {
            DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
