using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Namaz.App.Infrastructure;

/// <summary>
/// Turns a button into a "press and hold" control. While the button is held (mouse, or Space/Enter)
/// a fill sweeps across an overlay border from left to right; when it reaches the end the action runs.
/// Releasing early, or moving the pointer off the button, drains the fill and does nothing.
/// A hold of zero seconds means "no hold needed": a normal click runs the action immediately.
/// </summary>
internal sealed class HoldToActivate
{
    private static readonly Duration DrainDuration = new(TimeSpan.FromMilliseconds(180));

    private readonly Button _button;
    private readonly Border _fill;
    private readonly Action _activated;
    private readonly LinearGradientBrush _brush;
    private readonly GradientStop _edgeStart;
    private readonly GradientStop _edgeEnd;

    private TimeSpan _hold;
    private bool _holding;
    private bool _completed;
    private int _generation;

    public HoldToActivate(Button button, Border fill, TimeSpan hold, Action activated)
    {
        _button = button;
        _fill = fill;
        _hold = hold;
        _activated = activated;

        var color = ResolveFillColor(button);
        var transparent = Color.FromArgb(0, color.R, color.G, color.B);

        // Hard edge at "progress": [fill colour 0..progress][transparent progress..1].
        _edgeStart = new GradientStop(color, 0);
        _edgeEnd = new GradientStop(transparent, 0);
        _brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            GradientStops =
            {
                new GradientStop(color, 0),
                _edgeStart,
                _edgeEnd,
                new GradientStop(transparent, 1)
            }
        };
        _fill.Background = _brush;
        _fill.IsHitTestVisible = false;

        _button.PreviewMouseLeftButtonDown += OnMouseDown;
        _button.PreviewMouseLeftButtonUp += OnMouseUp;
        _button.PreviewMouseMove += OnMouseMove;
        _button.MouseLeave += (_, _) => Cancel();
        _button.LostMouseCapture += (_, _) => Cancel();
        _button.LostKeyboardFocus += (_, _) => Cancel();
        _button.PreviewKeyDown += OnKeyDown;
        _button.PreviewKeyUp += OnKeyUp;
    }

    public TimeSpan Hold
    {
        get => _hold;
        set => _hold = value < TimeSpan.Zero ? TimeSpan.Zero : value;
    }

    private static Color ResolveFillColor(FrameworkElement owner)
    {
        var color = owner.TryFindResource("Accent") is SolidColorBrush accent
            ? accent.Color
            : Color.FromRgb(0x2F, 0x80, 0xED);
        // Translucent so the button label stays readable underneath the fill.
        return Color.FromArgb(0x55, color.R, color.G, color.B);
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_hold <= TimeSpan.Zero)
        {
            // No hold configured: behave like an ordinary click.
            e.Handled = true;
            Complete();
            return;
        }

        e.Handled = true;
        _button.CaptureMouse();
        Begin();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Cancel();
        if (_button.IsMouseCaptured)
        {
            _button.ReleaseMouseCapture();
        }
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_holding)
        {
            return;
        }

        var p = e.GetPosition(_button);
        if (p.X < 0 || p.Y < 0 || p.X > _button.ActualWidth || p.Y > _button.ActualHeight)
        {
            Cancel();
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Space or Key.Enter))
        {
            return;
        }

        e.Handled = true;
        if (e.IsRepeat || _holding)
        {
            return;
        }

        if (_hold <= TimeSpan.Zero)
        {
            Complete();
            return;
        }

        Begin();
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Space or Key.Enter)
        {
            e.Handled = true;
            Cancel();
        }
    }

    private void Begin()
    {
        if (_holding || _completed)
        {
            return;
        }

        _holding = true;
        var generation = ++_generation;
        var duration = new Duration(_hold);

        var start = new DoubleAnimation(0, 1, duration) { FillBehavior = FillBehavior.HoldEnd };
        var end = new DoubleAnimation(0, 1, duration) { FillBehavior = FillBehavior.HoldEnd };
        end.Completed += (_, _) =>
        {
            if (generation != _generation || !_holding)
            {
                return;
            }

            Complete();
        };

        _edgeStart.BeginAnimation(GradientStop.OffsetProperty, start);
        _edgeEnd.BeginAnimation(GradientStop.OffsetProperty, end);
    }

    private void Cancel()
    {
        if (!_holding)
        {
            return;
        }

        _holding = false;
        _generation++;
        DrainFill();
    }

    private void Complete()
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _holding = false;
        _generation++;

        if (_button.IsMouseCaptured)
        {
            _button.ReleaseMouseCapture();
        }

        _activated();
    }

    private void DrainFill()
    {
        // Animate back from wherever the fill currently is so releasing early feels intentional.
        var currentStart = _edgeStart.Offset;
        var currentEnd = _edgeEnd.Offset;
        _edgeStart.BeginAnimation(GradientStop.OffsetProperty, new DoubleAnimation(currentStart, 0, DrainDuration));
        _edgeEnd.BeginAnimation(GradientStop.OffsetProperty, new DoubleAnimation(currentEnd, 0, DrainDuration));
    }
}
