using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Notch.App.Shell;

/// <summary>
/// Shows one line of text that may be wider than the room it has. When it does not fit, it holds still for a moment,
/// scrolls until its end is in view, holds again and scrolls back, over and over. The edges fade out while it
/// overflows. Text that fits stays still.
/// </summary>
internal sealed class Marquee : Decorator
{
    private const double Speed = 30; // DIPs a second
    private const double Hold = 1.4; // seconds at each end
    private const double Fade = 10; // DIPs of fade at an edge

    private readonly TranslateTransform _shift = new();

    // The edges' fade, made once; only where the fade ends moves with the width.
    private readonly GradientStop _fadeIn = new(Colors.Black, 0);
    private readonly GradientStop _fadeOut = new(Colors.Black, 1);
    private readonly LinearGradientBrush _mask;

    // Waits out a changing width, and the holds at either end: nothing ticks while the text keeps still.
    private readonly DispatcherTimer _wait = new();

    private double _overflow = -1;

    /// <summary>Counts the scrolls started, so the end of one that was stopped does not carry on.</summary>
    private int _run;

    public Marquee()
    {
        ClipToBounds = true;
        _mask = new LinearGradientBrush(
            new GradientStopCollection { new(Colors.Transparent, 0), _fadeIn, _fadeOut, new(Colors.Transparent, 1) },
            new Point(0, 0),
            new Point(1, 0));
        _wait.Tick += (_, _) =>
        {
            _wait.Stop();
            _next?.Invoke();
        };

        // Out of sight it stops, so a long title left in a hidden pill or card does not scroll forever; it
        // starts again the next time it is laid out on screen.
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                StopScroll();
                _overflow = -1;
            }
            else
            {
                InvalidateArrange();
            }
        };
    }

    /// <summary>What the wait timer does when it fires: start the scroll, or the next leg of it.</summary>
    private Action? _next;

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null)
        {
            return default;
        }

        // The child measures as wide as its text wants; the marquee takes no more than it is given.
        Child.Measure(new Size(double.PositiveInfinity, constraint.Height));
        Size wanted = Child.DesiredSize;
        return new Size(Math.Min(wanted.Width, constraint.Width), wanted.Height);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        if (Child is null)
        {
            return arrangeSize;
        }

        Child.RenderTransform = _shift;
        Child.Arrange(new Rect(0, 0, Math.Max(Child.DesiredSize.Width, arrangeSize.Width), arrangeSize.Height));
        Restart(Math.Max(0, Child.DesiredSize.Width - arrangeSize.Width), arrangeSize.Width);
        return arrangeSize;
    }

    private void Restart(double overflow, double width)
    {
        // Arrange runs often; only a change in how far there is to go starts the scroll again.
        if (Math.Abs(overflow - _overflow) < 0.5)
        {
            return;
        }

        _overflow = overflow;
        StopScroll();

        if (overflow < 1 || width <= 0 || !IsVisible)
        {
            OpacityMask = null;
            return;
        }

        double edge = Math.Min(0.25, Fade / width);
        _fadeIn.Offset = edge;
        _fadeOut.Offset = 1 - edge;
        OpacityMask = _mask;

        // It holds at the start first. A width still changing (the island growing or shrinking around the text)
        // only puts that hold back each frame, a timer reset, rather than building a new scroll every frame.
        int run = _run;
        Wait(TimeSpan.FromSeconds(Hold), () => Leg(run, there: true));
    }

    /// <summary>Scrolls to the end, or back to the start, then holds there before the next leg.</summary>
    private void Leg(int run, bool there)
    {
        if (run != _run || !IsVisible)
        {
            return;
        }

        double travel = _overflow / Speed;
        var scroll = new DoubleAnimation(there ? -_overflow : 0, TimeSpan.FromSeconds(travel))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Timeline.SetDesiredFrameRate(scroll, NotchWindow.LoopFrameRate);
        scroll.Completed += (_, _) =>
        {
            if (run != _run)
            {
                return;
            }

            // Back at the start it rests for two holds, the end of one round and the start of the next.
            Wait(TimeSpan.FromSeconds(there ? Hold : 2 * Hold), () => Leg(run, !there));
        };
        _shift.BeginAnimation(TranslateTransform.XProperty, scroll);
    }

    private void Wait(TimeSpan delay, Action next)
    {
        _next = next;
        _wait.Stop();
        _wait.Interval = delay;
        _wait.Start();
    }

    private void StopScroll()
    {
        _run++;
        _wait.Stop();
        _next = null;
        _shift.BeginAnimation(TranslateTransform.XProperty, null);
        _shift.X = 0;
    }
}
