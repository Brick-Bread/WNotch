using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Notch.Core.Activities;
using Notch.Core.Plugins;
using Notch.Platform.Media;

namespace Notch.App.Shell;

/// <summary>
/// Animates the light around the notch, in layers, softest first: a blurred bloom that carries the colours along the
/// pill (two tones, a patch of light gliding along it), then a wide halo and a tight core, and a crisp lit rim where
/// the island's edge meets them. The halo and core sit behind the island, reaching just past its edge
/// (<see cref="Spread"/>). Runs on a timer only while lit, and only redraws when the light changed.
/// </summary>
internal sealed class GlowController : IDisposable
{
    // A wider, softer halo around a crisp lit rim, rather than a tight smudge.
    private const double HaloBlur = 22;
    private const double HaloExtraBlur = 14;
    private const double CoreBlur = 9;

    // How far the lit layers reach past the island at standard brightness. The shadow of a
    // layer hidden exactly behind the island is already half faded where it comes into view;
    // letting it peek out puts a rim of full-strength light around the pill.
    private const double BaseSpread = 2.5;

    private const double SpectrumPad = 9;

    // The bloom: how many colour stops it has along the pill, and how strong it is beside the halo and core.
    private const int BloomStops = 12;
    private const double BloomStrength = 0.6;

    // A soft glow looks the same at 30 fps, and every frame redraws the whole transparent window. A timer rather
    // than CompositionTarget.Rendering: subscribing to that keeps WPF rendering at the display's full rate.
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(33);

    // Light that follows the music is already eased (quick attack, slow release), so 20 fps reads the same.
    private static readonly TimeSpan AudioFrameInterval = TimeSpan.FromMilliseconds(50);

    // A monotonic clock: the tick count jumps by the timer resolution (about 16 ms), which made the steps uneven.
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    // Changes smaller than this are not drawn: they cannot be seen, and each draw copies the whole window.
    private const double OpacityStep = 1.0 / 128;

    private readonly Border _halo;
    private readonly Border _core;
    private readonly Border _spectrum;
    private readonly BlurEffect _spectrumBlur = new() { RenderingBias = RenderingBias.Performance, KernelType = KernelType.Gaussian };
    private readonly LinearGradientBrush _spectrumBrush = new() { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
    private readonly DropShadowEffect _haloShadow = CreateShadow(HaloBlur);
    private readonly DropShadowEffect _coreShadow = CreateShadow(CoreBlur);
    private readonly LinearGradientBrush _rim = new() { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
    private readonly Lazy<AudioLevelMeter> _meter = new(() => new AudioLevelMeter());
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = FrameInterval };
    private (Color Color, int Opacity, int Core, double Reach) _drawn = (Colors.Transparent, -1, -1, 0);
    private int _bloomDrawn = -1;

    /// <summary>The second colour as it is drawn: eased towards the glow's accent, or its own colour when it has none.</summary>
    private GlowColor _accent;

    /// <summary>How much of the glow's motion shows, 0..1, eased so the light settles or starts moving softly.</summary>
    private double _motionMix;

    /// <summary>The last glow that was lit, kept so its shape and colours stay while it fades out.</summary>
    private Glow? _shapeGlow;

    private Glow? _glow;
    private GlowColor _targetColor;
    private GlowColor _color;
    private TimeSpan _startedAt;
    private TimeSpan? _lastFrame;
    private double _intensity;
    private double _audioLevel;
    private bool _running;
    private PluginGlowBoard? _plugin;

    /// <summary>The user's brightness setting as a multiplier; see <see cref="GlowOutput.Gain"/>.</summary>
    public double Gain
    {
        get => _gain;
        set
        {
            _gain = value;

            // A glow resting at its steady brightness is not ticking; it is drawn again at the new one.
            Wake();
        }
    }

    private double _gain = 1;

    /// <summary>How far, in DIPs, the glow layers must extend past the island's sides and bottom.</summary>
    public double Spread => BaseSpread * Gain;

    /// <summary>How far, in DIPs, a plugin's segmented glow layer reaches past the island: the light's own extent, since a blur does not spill past its layer.</summary>
    public double SpectrumReach => SpectrumPad * Math.Sqrt(Gain);

    public GlowController(Border halo, Border core, Border spectrum)
    {
        _halo = halo;
        _core = core;
        _spectrum = spectrum;
        _spectrum.Background = _spectrumBrush;
        _spectrum.Effect = _spectrumBlur;
        _rim.GradientStops = Uniform(Colors.Transparent, BloomStops);
        _halo.Background = _rim;
        _core.Background = _rim;
        _halo.Effect = _haloShadow;
        _core.Effect = _coreShadow;
        _timer.Tick += OnFrame;
        SetVisible(false);
    }

    /// <summary>Lights the notch for <paramref name="glow"/>, or fades it out when null.</summary>
    /// <param name="color">Replaces the glow's own colour, e.g. with one taken from album art.</param>
    public void Show(Glow? glow, GlowColor? color = null)
    {
        if (glow is not null && color is { } custom)
        {
            glow = glow with { Color = custom };
        }

        if (glow == _glow)
        {
            return;
        }

        // A new pattern starts from its beginning; the colour blends over from the old one.
        bool wasDark = _glow is null && _intensity < 0.001;
        _glow = glow;
        _startedAt = CurrentTime();
        if (glow is not null)
        {
            _targetColor = glow.Color;
            _shapeGlow = glow;
            if (wasDark)
            {
                _color = glow.Color;
                _accent = glow.Accent ?? glow.Color;
                _motionMix = glow.Motion == GlowMotion.None ? 0 : 1;
            }
        }

        Start();
    }

    /// <summary>
    /// Puts the light out at once, without the fade <see cref="Show"/> gives it. For the notch opening: the large
    /// panel takes the glow's place straight away, and a fade would redraw the glow's blurs on every frame of the
    /// island's growth.
    /// </summary>
    public void HideNow()
    {
        _glow = null;
        _intensity = 0;
        _audioLevel = 0;
        Stop();
    }

    /// <summary>
    /// Lets the frames plugins set draw the glow in place of the activity's, or stops doing so when null.
    /// Called when the notch's mode changes; plugins draw nothing while it is expanded.
    /// </summary>
    public void Allow(PluginGlowBoard? plugin)
    {
        _plugin = plugin;
        if (plugin?.Current is not null)
        {
            Start();
        }
    }

    public void Dispose()
    {
        Stop();
        if (_meter.IsValueCreated)
        {
            _meter.Value.Dispose();
        }
    }

    private static DropShadowEffect CreateShadow(double blur) => new()
    {
        ShadowDepth = 0,
        BlurRadius = blur,
        Opacity = 0,
        RenderingBias = RenderingBias.Performance,
    };

    private static TimeSpan CurrentTime() => Clock.Elapsed;

    /// <summary>
    /// A frozen set of evenly spaced stops. The brushes get a new one per frame rather than having each stop
    /// recoloured: one change for the brush to pass on instead of one per stop.
    /// </summary>
    private static GradientStopCollection Stops(ReadOnlySpan<Color> colors)
    {
        var stops = new GradientStopCollection(colors.Length);
        for (int i = 0; i < colors.Length; i++)
        {
            stops.Add(new GradientStop(colors[i], colors.Length == 1 ? 0.5 : (double)i / (colors.Length - 1)));
        }

        stops.Freeze();
        return stops;
    }

    private static GradientStopCollection Uniform(Color color, int count)
    {
        // Not on the stack: a WPF colour holds a reference, which only shows when the app runs, not in the compiler.
        var colors = new Color[count];
        Array.Fill(colors, color);
        return Stops(colors);
    }

    private void SetSpectrumBlur(double radius)
    {
        // Setting the radius, even to the same value, makes the blur be drawn again.
        if (_spectrumBlur.Radius != radius)
        {
            _spectrumBlur.Radius = radius;
        }
    }

    private void SetVisible(bool visible)
    {
        Visibility visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _halo.Visibility = visibility;
        _core.Visibility = visibility;
        if (!visible)
        {
            _spectrum.Visibility = Visibility.Collapsed;
        }
    }

    private void Start()
    {
        if (_running)
        {
            Wake();
            return;
        }

        _running = true;
        _lastFrame = null;
        _drawn = (Colors.Transparent, -1, -1, 0);
        _bloomDrawn = -1;
        SetVisible(true);
        UpdateInterval();
        _timer.Start();
    }

    /// <summary>Starts the frames again for a glow that is lit but resting, which needs none until something changes.</summary>
    private void Wake()
    {
        if (_running && !_timer.IsEnabled)
        {
            _lastFrame = null;
            _drawn = (Colors.Transparent, -1, -1, 0);
            _bloomDrawn = -1;
            UpdateInterval();
            _timer.Start();
        }
    }

    private void UpdateInterval()
    {
        TimeSpan interval = _plugin?.Current is null && _glow is { Pattern: GlowPattern.Audio } ? AudioFrameInterval : FrameInterval;
        if (_timer.Interval != interval)
        {
            _timer.Interval = interval;
        }
    }

    private void Stop()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _timer.Stop();
        SetVisible(false);
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        UpdateInterval();
        TimeSpan now = CurrentTime();
        double dt = _lastFrame is { } last ? Math.Clamp((now - last).TotalSeconds, 0, 0.1) : 0;
        _lastFrame = now;

        GlowFrame? frame = _plugin?.Current;
        double target = 0;
        if (frame is not null)
        {
            // A plugin that draws the glow has already shaped the motion; easing it would only smear it.
            target = frame.Segments is { Count: > 0 } segments ? segments.Max(s => s.Intensity) : frame.Intensity;
            _intensity = target;
            _color = _targetColor = frame.Color;
        }
        else if (_glow is { } glow)
        {
            if (glow.Pattern == GlowPattern.Audio)
            {
                // Square root lifts quiet passages; quick attack and slow release keeps it from flickering.
                double peak = Math.Sqrt(_meter.Value.Read());
                _audioLevel = peak > _audioLevel
                    ? _audioLevel + ((peak - _audioLevel) * 0.6)
                    : _audioLevel * Math.Pow(0.08, dt);
            }

            target = glow.IntensityAt((now - _startedAt).TotalSeconds, _audioLevel);
        }

        // Ease towards the target so pattern changes and fade-outs never jump: quick to light, slower to let go, and
        // the colours, the second tone and the motion blend over rather than switching.
        bool easing = false;
        if (frame is null)
        {
            GlowColor colorWas = _color;
            GlowColor accentWas = _accent;
            double rate = target > _intensity ? 12 : 5;
            _intensity += (target - _intensity) * Math.Min(1, dt * rate);
            _color = _color.Lerp(_targetColor, Math.Min(1, dt * 4));
            GlowColor accentTarget = _glow is { } shown ? shown.Accent ?? shown.Color : _accent;
            _accent = _accent.Lerp(accentTarget, Math.Min(1, dt * 4));
            double motionTarget = _glow is { Motion: not GlowMotion.None } ? 1 : _glow is null ? _motionMix : 0;
            _motionMix += (motionTarget - _motionMix) * Math.Min(1, dt * 3);

            // The first frame has no time step, so nothing has moved yet: it never counts as settled.
            easing = dt <= 0
                || colorWas != _color
                || accentWas != _accent
                || Math.Abs(target - _intensity) > 1e-3
                || Math.Abs(motionTarget - _motionMix) > 1e-3;
        }

        // Opacity tops out at 1, so brightness beyond that is spent on a wider halo.
        double level = GlowOutput.Level(_intensity, Gain);
        double opacity = Math.Min(1, level);
        double reach = Math.Sqrt(Gain) * (frame?.Reach ?? 1);

        if (frame?.Segments is { Count: > 0 } lit)
        {
            // The halo and core would only add one colour over the segments' own.
            DrawSegments(lit, reach);
            opacity = 0;
            level = 0;
        }
        else if (frame is null && level > 0.002)
        {
            DrawBloom(level, reach, (now - _startedAt).TotalSeconds);
        }
        else
        {
            _spectrum.Visibility = Visibility.Collapsed;
        }

        // The halo and core take the colour half way along the pill: one colour for a plain glow, the blend of two tones.
        GlowColor middle = frame is null ? _color.Lerp(_accent, 0.5) : _color;
        var color = Color.FromRgb(middle.R, middle.G, middle.B);
        int opacitySteps = (int)Math.Round(opacity / OpacityStep);
        int coreSteps = (int)Math.Round(Math.Min(1, level * 1.1) / OpacityStep);
        if ((color, opacitySteps, coreSteps, reach) != _drawn)
        {
            _drawn = (color, opacitySteps, coreSteps, reach);
            double shown = opacitySteps * OpacityStep;
            _haloShadow.Color = color;
            _haloShadow.Opacity = shown;
            _haloShadow.BlurRadius = (HaloBlur + (HaloExtraBlur * shown)) * reach;
            _coreShadow.Color = color;
            _coreShadow.Opacity = coreSteps * OpacityStep;
            _coreShadow.BlurRadius = CoreBlur * reach;
            if (frame is not null || _shapeGlow is null)
            {
                _rim.GradientStops = Uniform(Color.FromArgb((byte)(255 * shown), color.R, color.G, color.B), BloomStops);

                // The bloom paints the rim afresh when the activity's glow comes back.
                _bloomDrawn = -1;
            }
        }

        if (_glow is null && frame is null && _intensity < 0.001)
        {
            _intensity = 0;
            Stop();
        }
        else if (frame is null && _glow is { IsAnimated: false } && !easing)
        {
            // A steady glow that has finished blending in looks the same on every frame from here on: the timer
            // rests, and the light stays as drawn, until a new glow, a plugin's frames or a brightness change wakes it.
            _timer.Stop();
        }
    }

    /// <summary>
    /// Paints the light along the pill: the bloom behind everything, blurred soft, and the crisp rim, both from the same
    /// colours and brightnesses, so two tones and moving light show at the edge and in the glow around it.
    /// </summary>
    private void DrawBloom(double level, double reach, double seconds)
    {
        Glow? shape = _shapeGlow;
        double rimLevel = Math.Min(1, level);
        int signature = 17;
        var blooms = new Color[BloomStops];
        var rims = new Color[BloomStops];
        for (int i = 0; i < BloomStops; i++)
        {
            double position = (double)i / (BloomStops - 1);
            double lift = shape is null ? 1 : 1 + (_motionMix * (shape.ShapeAt(position, seconds) - 1));
            // Drift trades the two tones' places slowly; otherwise the first is on the left and the second on the right.
            double mix = position;
            if (shape is { Motion: GlowMotion.Drift })
            {
                double phase = (seconds % shape.MotionPeriod) / shape.MotionPeriod;
                double drift = 0.5 + (0.5 * Math.Sin((2 * Math.PI * phase) + (Math.PI * (position - 0.5))));
                mix = position + (_motionMix * (drift - position));
            }

            GlowColor at = _color.Lerp(_accent, mix);
            double bloom = Math.Clamp(level * BloomStrength * lift, 0, 1);
            double rim = Math.Clamp(rimLevel * lift, 0, 1);
            blooms[i] = Color.FromArgb((byte)(255 * bloom), at.R, at.G, at.B);
            rims[i] = Color.FromArgb((byte)(255 * rim), at.R, at.G, at.B);
            signature = HashCode.Combine(signature, at, (int)(bloom / OpacityStep), (int)(rim / OpacityStep));
        }

        signature = HashCode.Combine(signature, reach);
        if (signature != _bloomDrawn)
        {
            _bloomDrawn = signature;
            _spectrumBrush.GradientStops = Stops(blooms);
            _rim.GradientStops = Stops(rims);
            SetSpectrumBlur(SpectrumPad * 1.8 * reach);
        }

        _spectrum.Visibility = Visibility.Visible;
    }

    /// <summary>Paints the segments as a gradient from the left of the pill to the right, which the blur softens into light.</summary>
    private void DrawSegments(IReadOnlyList<GlowSegment> segments, double reach)
    {
        int count = segments.Count;
        var colors = new Color[count];
        for (int i = 0; i < count; i++)
        {
            GlowSegment segment = segments[i];
            double alpha = Math.Min(1, GlowOutput.Level(segment.Intensity, Gain));
            colors[i] = Color.FromArgb((byte)(255 * alpha), segment.Color.R, segment.Color.G, segment.Color.B);
        }

        _spectrumBrush.GradientStops = Stops(colors);
        SetSpectrumBlur(SpectrumPad * 1.6 * reach);
        _spectrum.Visibility = Visibility.Visible;
    }
}
