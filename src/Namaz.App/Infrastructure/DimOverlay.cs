using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Forms = System.Windows.Forms;

namespace Namaz.App.Infrastructure;

/// <summary>
/// A non-activating overlay that consumes clicks outside the reminder. The reminder monitor
/// is dimmed while the other monitors have a nearly transparent input shield.
/// </summary>
public sealed class DimOverlay : Window
{
    private const double DimOpacity = 0.9;
    private const int GwlExStyle = -20;
    private const double ShieldOpacity = 0.01;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivateAndEat = 4;
    private const int SwpNoSize = 0x0001;
    private const int SwpNoMove = 0x0002;
    private const int SwpNoActivate = 0x0010;
    private static readonly IntPtr HwndTopmost = new(-1);
    private static readonly IntPtr HwndNoTopmost = new(-2);

    private DimOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Black;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        Opacity = ShieldOpacity;
        // Real bounds are applied in physical pixels once the handle exists.
        Left = 0;
        Top = 0;
        Width = 1;
        Height = 1;
    }

    /// <summary>Shows the veil on the screen and lifts <paramref name="popup"/> above it.
    /// The veil closes itself when the popup closes.</summary>
    public static void ShowBehind(Window popup, Forms.Screen screen, bool topmost)
    {
        var overlays = new List<DimOverlay>();
        try
        {
            foreach (var monitor in Forms.Screen.AllScreens)
            {
                var overlay = new DimOverlay { Topmost = topmost };
                overlays.Add(overlay);
                overlay.SourceInitialized += (_, _) => overlay.Configure(monitor);
                overlay.Show();
                if (monitor.DeviceName == screen.DeviceName)
                {
                    // An owned window stays above its owner even if Windows raises the veil.
                    popup.Owner = overlay;
                    overlay.BeginAnimation(OpacityProperty,
                        new DoubleAnimation(ShieldOpacity, DimOpacity, TimeSpan.FromMilliseconds(220)));
                }
            }

            var popupHandle = new WindowInteropHelper(popup).Handle;
            if (popupHandle != IntPtr.Zero)
            {
                SetWindowPos(popupHandle, topmost ? HwndTopmost : HwndNoTopmost, 0, 0, 0, 0,
                    SwpNoMove | SwpNoSize | SwpNoActivate);
            }

            popup.Closed += (_, _) => overlays.ForEach(overlay => overlay.Close());
        }
        catch (Exception ex)
        {
            if (popup.Owner is DimOverlay)
            {
                popup.Owner = null;
            }

            overlays.ForEach(overlay => overlay.Close());
            Logger.Warn($"Could not show dim overlay: {ex.Message}");
        }
    }

    private void Configure(Forms.Screen screen)
    {
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(HandleMouseActivate);
        var style = GetWindowLong(handle, GwlExStyle);
        SetWindowLong(handle, GwlExStyle, style | WsExToolWindow | WsExNoActivate);

        var bounds = screen.Bounds;
        SetWindowPos(handle, IntPtr.Zero, bounds.Left, bounds.Top, bounds.Width, bounds.Height,
            SwpNoActivate);
    }

    private static IntPtr HandleMouseActivate(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam,
        ref bool handled)
    {
        if (message == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivateAndEat);
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter,
        int x, int y, int width, int height, int flags);
}
