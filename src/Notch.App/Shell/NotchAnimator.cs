using System.Windows.Media;
using Notch.Core.Animation;

namespace Notch.App.Shell;

/// <summary>Drives the notch's width, height and corner radius with springs, one step per rendered frame.</summary>
internal sealed class NotchAnimator(double width, double height, double radius)
{
    private readonly Spring _width = new(width);
    private readonly Spring _height = new(height);
    private readonly Spring _radius = new(radius);
    private TimeSpan? _lastFrame;
    private bool _running;

    /// <summary>
    /// How it moves (<see cref="MotionStyle"/>). With the default, growing, the island stretches sideways a beat before
    /// it drops down with a soft overshoot; shrinking, it pulls in quicker and settles without a wobble, height first.
    /// </summary>
    public MotionTuning Tuning { get; set; } = MotionTuning.For(MotionStyle.Smooth);

    public event Action? Frame;

    /// <summary>Raised once the shape has come to rest.</summary>
    public event Action? Settled;

    public double Width => _width.Value;

    public double Height => _height.Value;

    public double Radius => _radius.Value;

    /// <summary>True while the shape is still moving towards its target.</summary>
    public bool IsRunning => _running;

    public void AnimateTo(double width, double height, double radius)
    {
        bool grows = width * height > _width.Value * _height.Value;
        MotionTuning tuning = Tuning;
        Tuned(_width, grows ? tuning.GrowWidth : tuning.ShrinkWidth);
        Tuned(_height, grows ? tuning.GrowHeight : tuning.ShrinkHeight);
        Tuned(_radius, tuning.Corners);
        _width.Target = width;
        _height.Target = height;
        _radius.Target = radius;

        if (!_running)
        {
            _running = true;
            _lastFrame = null;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
        if (_lastFrame is not { } last)
        {
            _lastFrame = now;
            return;
        }

        // Rendering can fire more than once per frame with the same timestamp.
        double seconds = (now - last).TotalSeconds;
        if (seconds <= 0)
        {
            return;
        }

        _lastFrame = now;
        _width.Step(seconds);
        _height.Step(seconds);
        _radius.Step(seconds);
        Frame?.Invoke();

        if (_width.IsSettled && _height.IsSettled && _radius.IsSettled)
        {
            _running = false;
            CompositionTarget.Rendering -= OnRendering;
            Settled?.Invoke();
        }
    }

    private static void Tuned(Spring spring, (double Response, double Damping) tuning) =>
        spring.Tune(tuning.Response, tuning.Damping);
}
