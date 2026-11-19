using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Forms = System.Windows.Forms;

namespace Namaz.App.Infrastructure;

/// <summary>
/// A click-through black veil over one monitor, sitting directly beneath a reminder popup so
/// everything else on that screen fades to ~10% and the reminder stays the only focus.
/// It never takes focus or mouse input, so it can never trap the user.
/// </summary>
public sealed class DimOverlay : Window
{
    private const double DimOpacity = 0.9;
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;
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
        Opacity = 0;
        // Real bounds are applied in physical pixels once the handle exists.
        Left = 0;
        Top = 0;
        Width = 1;
        Height = 1;
    }

    /// <summary>Shows the veil on the screen and lifts <paramref name="popup"/> above it.
    /// The veil closes itself when the popup closes.</summary>
    public static DimOverlay? ShowBehind(Window popup, Forms.Screen screen, bool topmost)
    {
        try
        {
            var overlay = new DimOverlay { Topmost = topmost };
            overlay.SourceInitialized += (_, _) => overlay.Configure(screen);
            overlay.Show();
            popup.Closed += (_, _) => overlay.Close();

            var popupHandle = new WindowInteropHelper(popup).Handle;
            if (popupHandle != IntPtr.Zero)
            {
                SetWindowPos(popupHandle, topmost ? HwndTopmost : HwndNoTopmost, 0, 0, 0, 0,
                    SwpNoMove | SwpNoSize | SwpNoActivate);
            }

            overlay.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, DimOpacity, TimeSpan.FromMilliseconds(220)));
            return overlay;
        }
        catch (Exception ex)
        {
            Logger.Warn($"Could not show dim overlay: {ex.Message}");
            return null;
        }
    }

    private void Configure(Forms.Screen screen)
    {
        var handle = new WindowInteropHelper(this).Handle;
        var style = GetWindowLong(handle, GwlExStyle);
        SetWindowLong(handle, GwlExStyle, style | WsExTransparent | WsExToolWindow | WsExNoActivate);

        var bounds = screen.Bounds;
        SetWindowPos(handle, IntPtr.Zero, bounds.Left, bounds.Top, bounds.Width, bounds.Height,
            SwpNoActivate);
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter,
        int x, int y, int width, int height, int flags);
}
