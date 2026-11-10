using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Namaz.App.Infrastructure;

/// <summary>Short fades and scales that make windows and page changes feel like the rest of
/// Windows 11. Each helper no-ops when animation effects are disabled in Windows.</summary>
public static class WindowMotion
{
    private static readonly Duration EnterDuration = new(TimeSpan.FromMilliseconds(190));
    private static readonly Duration ExitDuration = new(TimeSpan.FromMilliseconds(140));
    private static readonly Duration PulseDuration = new(TimeSpan.FromMilliseconds(160));

    private static readonly IEasingFunction EaseOut = new QuadraticEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction EaseIn = new QuadraticEase { EasingMode = EasingMode.EaseIn };

    public static bool Enabled => SystemParameters.ClientAreaAnimation && SystemParameters.MinimizeAnimation;

    /// <summary>Fades a window in and eases its content out from a slightly smaller scale.</summary>
    public static void Enter(Window window, ScaleTransform? scale, double fromScale = 0.97)
    {
        if (!Enabled)
        {
            Reset(window, scale);
            return;
        }

        var fade = new DoubleAnimation(0, 1, EnterDuration) { EasingFunction = EaseOut };
        fade.Completed += (_, _) =>
        {
            window.BeginAnimation(UIElement.OpacityProperty, null);
            window.Opacity = 1;
        };
        window.BeginAnimation(UIElement.OpacityProperty, fade);
        AnimateScale(scale, fromScale, 1, EnterDuration, EaseOut, hold: false);
    }

    /// <summary>Fades a window out, then runs <paramref name="after"/> (usually Hide or Close).</summary>
    public static void Exit(Window window, ScaleTransform? scale, Action after)
    {
        if (!Enabled)
        {
            Reset(window, scale);
            after();
            return;
        }

        var fade = new DoubleAnimation(1, 0, ExitDuration) { EasingFunction = EaseIn };
        fade.Completed += (_, _) =>
        {
            after();
            Reset(window, scale);
        };
        window.BeginAnimation(UIElement.OpacityProperty, fade);
        AnimateScale(scale, 1, 0.985, ExitDuration, EaseIn, hold: true);
    }

    /// <summary>Soft settle after maximize/restore, where the window frame itself snaps.</summary>
    public static void Pulse(Window window, ScaleTransform? scale)
    {
        if (!Enabled)
        {
            return;
        }

        AnimateScale(scale, 0.985, 1, PulseDuration, EaseOut, hold: false);
    }

    public static void FadeIn(UIElement element, double from = 0, int milliseconds = 150)
    {
        if (!Enabled)
        {
            element.Opacity = 1;
            return;
        }

        var fade = new DoubleAnimation(from, 1, new Duration(TimeSpan.FromMilliseconds(milliseconds)))
        {
            EasingFunction = EaseOut
        };
        fade.Completed += (_, _) =>
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1;
        };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>Fades a modal or popup window in once it has loaded. Call from the constructor.</summary>
    public static void Attach(Window window, ScaleTransform? scale = null, double fromScale = 0.97)
    {
        if (!Enabled)
        {
            return;
        }

        window.Opacity = 0;
        if (window.IsLoaded)
        {
            Enter(window, scale, fromScale);
            return;
        }

        window.Loaded += (_, _) => Enter(window, scale, fromScale);
    }

    private static void AnimateScale(
        ScaleTransform? scale,
        double from,
        double to,
        Duration duration,
        IEasingFunction ease,
        bool hold)
    {
        if (scale is null)
        {
            return;
        }

        var animation = new DoubleAnimation(from, to, duration)
        {
            EasingFunction = ease,
            FillBehavior = hold ? FillBehavior.HoldEnd : FillBehavior.Stop
        };

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    private static void Reset(Window window, ScaleTransform? scale)
    {
        window.BeginAnimation(UIElement.OpacityProperty, null);
        window.Opacity = 1;

        if (scale is null)
        {
            return;
        }

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        scale.ScaleX = 1;
        scale.ScaleY = 1;
    }
}
