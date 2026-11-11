using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Namaz.Core.Settings;
using Forms = System.Windows.Forms;

namespace Namaz.App.Infrastructure;

public sealed record ScreenOption(string DeviceName, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Bridges the saved monitor names to the monitors that are connected right now. Windows are
/// placed with physical pixels because Namaz is per-monitor DPI aware while WPF coordinates
/// are device independent and would drift on displays with a different scale.
/// </summary>
public static class ScreenTargets
{
    private const int SwpNoZOrder = 0x0004;
    private const int SwpNoSize = 0x0001;
    private const int SwpNoActivate = 0x0010;
    private const int WmGetMinMaxInfo = 0x0024;
    private const int MonitorDefaultToNearest = 0x0002;

    public static bool MultipleDisplays => Forms.Screen.AllScreens.Length > 1;

    public static string PrimaryDeviceName => Primary.DeviceName;

    public static IReadOnlyList<ScreenOption> Options()
    {
        var screens = Forms.Screen.AllScreens;
        var primary = Primary;
        var options = new List<ScreenOption>(screens.Length);
        foreach (var screen in screens)
        {
            options.Add(new ScreenOption(screen.DeviceName, Describe(screen, primary)));
        }

        return options;
    }

    public static Forms.Screen Resolve(string? deviceName)
    {
        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            foreach (var screen in Forms.Screen.AllScreens)
            {
                if (string.Equals(screen.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
                {
                    return screen;
                }
            }
        }

        return Primary;
    }

    /// <summary>Moves a window onto the monitor's working area, keeping its current size.
    /// Call before maximizing so Windows maximizes on the selected monitor.</summary>
    public static void MoveToScreen(Window window, Forms.Screen screen)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || !GetWindowRect(handle, out var rect))
        {
            return;
        }

        var area = screen.WorkingArea;
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        SetWindowPos(handle, IntPtr.Zero, area.Left, area.Top, width, height, SwpNoZOrder | SwpNoActivate);
    }

    /// <summary>Places a shown window on the monitor according to the reminder position.</summary>
    public static void PlacePopup(Window window, Forms.Screen screen, PopupPosition position)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var area = screen.WorkingArea;

        // A first move lands the window on the target monitor so Windows reports its DPI
        // there; the second pass uses the resized bounds for a precise corner or centre.
        SetWindowPos(handle, IntPtr.Zero, area.Left, area.Top, 0, 0,
            SwpNoZOrder | SwpNoActivate | SwpNoSize);

        if (!GetWindowRect(handle, out var rect))
        {
            return;
        }

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        var scale = GetScale(handle);
        var gap = (int)Math.Round(22 * scale);
        var margin = (int)Math.Round(20 * scale);

        var left = position switch
        {
            PopupPosition.TopRight or PopupPosition.BottomRight => area.Right - width - gap,
            PopupPosition.BottomLeft => area.Left + gap,
            _ => area.Left + (area.Width - width) / 2
        };

        var top = position switch
        {
            PopupPosition.TopRight => area.Top + gap,
            PopupPosition.BottomRight or PopupPosition.BottomLeft => area.Bottom - height - gap,
            _ => area.Top + (area.Height - height) / 2
        };

        left = Math.Max(left, area.Left + margin);
        top = Math.Max(top, area.Top + margin);

        SetWindowPos(handle, IntPtr.Zero, left, top, width, height, SwpNoZOrder | SwpNoActivate);
    }

    /// <summary>A window without a system frame maximizes to the whole monitor, which puts the
    /// bottom edge behind the taskbar and clips the last rows. Keep maximize inside the working
    /// area of whichever monitor the window is on.</summary>
    public static void ConstrainMaximizeToWorkArea(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle != IntPtr.Zero)
        {
            AttachMaximizeHook(handle);
            return;
        }

        window.SourceInitialized += (_, _) =>
        {
            var created = new WindowInteropHelper(window).Handle;
            if (created != IntPtr.Zero)
            {
                AttachMaximizeHook(created);
            }
        };
    }

    private static void AttachMaximizeHook(IntPtr handle)
        => HwndSource.FromHwnd(handle)?.AddHook(MaximizeHook);

    private static IntPtr MaximizeHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmGetMinMaxInfo)
        {
            return IntPtr.Zero;
        }

        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(hwnd, MonitorDefaultToNearest), ref info))
        {
            return IntPtr.Zero;
        }

        // A frame-less window aligns ptMaxPosition from the monitor's top-left corner rather
        // than using screen coordinates; all values are physical pixels.
        var bounds = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        bounds.MaxPosition = new NativePoint(
            info.Work.Left - info.Monitor.Left,
            info.Work.Top - info.Monitor.Top);
        bounds.MaxSize = new NativePoint(info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
        Marshal.StructureToPtr(bounds, lParam, false);
        handled = true;
        return IntPtr.Zero;
    }

    private static Forms.Screen Primary
        => Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0];

    private static string Describe(Forms.Screen screen, Forms.Screen primary)
    {
        var name = screen.DeviceName.Replace(@"\\.\", string.Empty);
        var bounds = screen.Bounds;
        var label = $"{name} · {bounds.Width} × {bounds.Height}";
        if (string.Equals(screen.DeviceName, primary.DeviceName, StringComparison.OrdinalIgnoreCase))
        {
            return label + " · Primary";
        }

        var relation = DescribeRelation(bounds, primary.Bounds);
        return relation.Length == 0 ? label : label + " · " + relation;
    }

    private static string DescribeRelation(System.Drawing.Rectangle bounds, System.Drawing.Rectangle primary)
    {
        var dx = bounds.Left + bounds.Width / 2 - (primary.Left + primary.Width / 2);
        var dy = bounds.Top + bounds.Height / 2 - (primary.Top + primary.Height / 2);

        if (Math.Abs(dx) >= Math.Abs(dy))
        {
            return dx >= 0 ? "Right of primary" : "Left of primary";
        }

        return dy >= 0 ? "Below primary" : "Above primary";
    }

    private static double GetScale(IntPtr handle)
    {
        try
        {
            var dpi = GetDpiForWindow(handle);
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch (EntryPointNotFoundException)
        {
            return 1.0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public NativePoint(int x, int y)
        {
            X = x;
            Y = y;
        }

        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public int Flags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter,
        int x, int y, int width, int height, int flags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
