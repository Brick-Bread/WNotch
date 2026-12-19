namespace Notch.Core.Activities;

public readonly record struct GlowColor(byte R, byte G, byte B)
{
    public static GlowColor White { get; } = new(0xF2, 0xF2, 0xF2);
    public static GlowColor Blue { get; } = new(0x3D, 0x8B, 0xFF);
    public static GlowColor Cyan { get; } = new(0x2E, 0xC4, 0xFF);
    public static GlowColor Green { get; } = new(0x3F, 0xD8, 0x6B);
    public static GlowColor Amber { get; } = new(0xFF, 0xB0, 0x1F);
    public static GlowColor Orange { get; } = new(0xFF, 0x7A, 0x2E);
    public static GlowColor Red { get; } = new(0xFF, 0x3B, 0x3B);
    public static GlowColor Yellow { get; } = new(0xFF, 0xD8, 0x4A);
    public static GlowColor Violet { get; } = new(0xA8, 0x6B, 0xFF);

    /// <summary>The presets by name, in the order a colour picker shows them.</summary>
    public static IReadOnlyList<KeyValuePair<string, GlowColor>> Named { get; } =
    [
        new(nameof(Blue), Blue),
        new(nameof(Cyan), Cyan),
        new(nameof(Green), Green),
        new(nameof(Yellow), Yellow),
        new(nameof(Amber), Amber),
        new(nameof(Orange), Orange),
        new(nameof(Red), Red),
        new(nameof(Violet), Violet),
    ];

    /// <summary>The preset called <paramref name="name"/> (case does not matter), or null when there is none.</summary>
    public static GlowColor? FromName(string? name)
    {
        foreach ((string key, GlowColor color) in Named)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                return color;
            }
        }

        return null;
    }

    /// <summary>
    /// The presets are picked to shine on black. This is the same colour deepened enough to
    /// read as text or a thin line on a light background.
    /// </summary>
    public GlowColor OnLight() => Lerp(new GlowColor(0, 0, 0), 0.3);

    /// <summary>Linear blend: 0 gives this colour, 1 gives <paramref name="other"/>.</summary>
    public GlowColor Lerp(GlowColor other, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return new GlowColor(Mix(R, other.R), Mix(G, other.G), Mix(B, other.B));

        byte Mix(byte from, byte to) => (byte)Math.Round(from + ((to - from) * amount));
    }
}

public enum GlowPattern
{
    /// <summary>Constant light.</summary>
    Steady,

    /// <summary>Slow rise and fall: something is in progress.</summary>
    Breathe,

    /// <summary>Quick, strong beats: something wants the user.</summary>
    Pulse,

    /// <summary>A bright burst that settles to a low glow: a one-off event.</summary>
    Flash,

    /// <summary>Follows the loudness of what is playing.</summary>
    Audio,

    /// <summary>Two quick beats and a rest, like a heart: something is alive and wants a look. API version 12.</summary>
    Heartbeat,

    /// <summary>The plugin's own brightness curve: <see cref="Glow.Keyframes"/>, looped over <see cref="Glow.Period"/>. API version 12.</summary>
    Custom,
}

/// <summary>How the light moves around the pill, on top of how bright it is (<see cref="GlowPattern"/>). API version 12.</summary>
public enum GlowMotion
{
    /// <summary>The light is even all the way round.</summary>
    None,

    /// <summary>A brighter patch glides slowly from one end of the pill to the other and back.</summary>
    Shimmer,

    /// <summary>A bright band sweeps across the pill from left to right, again and again.</summary>
    Sweep,

    /// <summary>The colours (<see cref="Glow.Color"/> and <see cref="Glow.Accent"/>) slowly trade places, end to end.</summary>
    Drift,
}

/// <summary>The light around the notch while an activity is on top.</summary>
/// <param name="Strength">Overall brightness, 0..1.</param>
public sealed record Glow(GlowColor Color, GlowPattern Pattern, double Strength = 1)
{
    private const double BreathePeriod = 3.2;
    private const double PulsePeriod = 1.1;
    private const double FlashDecay = 1.2;
    private const double HeartbeatPeriod = 1.4;

    /// <summary>The most keyframes a custom curve may have; any more are ignored.</summary>
    public const int MaxKeyframes = 64;

    /// <summary>
    /// A second colour: the light blends from <see cref="Color"/> at the left of the pill to this at the right, for a
    /// two-tone glow. Null for one colour. API version 12.
    /// </summary>
    public GlowColor? Accent { get; init; }

    /// <summary>How the light moves around the pill. API version 12.</summary>
    public GlowMotion Motion { get; init; }

    /// <summary>
    /// For <see cref="GlowPattern.Custom"/>: brightnesses (0..1) spread evenly over <see cref="Period"/> and blended
    /// smoothly, then repeated. Two or more; at most <see cref="MaxKeyframes"/> are used. API version 12.
    /// </summary>
    public IReadOnlyList<double>? Keyframes { get; init; }

    /// <summary>
    /// Seconds for one round of <see cref="Keyframes"/>, or of <see cref="Motion"/>; null for the usual pace.
    /// Clamped to 0.2..60. API version 12.
    /// </summary>
    public double? Period { get; init; }

    /// <summary>Seconds for one round of the motion.</summary>
    public double MotionPeriod => Math.Clamp(Period ?? (Motion == GlowMotion.Sweep ? 2.6 : 5), 0.2, 60);

    /// <summary>Brightness (0..1) at <paramref name="seconds"/> since the glow started.</summary>
    /// <param name="audioLevel">Smoothed output loudness, 0..1; only used by <see cref="GlowPattern.Audio"/>.</param>
    public double IntensityAt(double seconds, double audioLevel = 0)
    {
        seconds = Math.Max(0, seconds);
        double intensity = Pattern switch
        {
            GlowPattern.Breathe => 0.45 + (0.55 * Wave(seconds, BreathePeriod)),
            GlowPattern.Pulse => 0.25 + (0.75 * Wave(seconds, PulsePeriod)),
            GlowPattern.Flash => 0.35 + (0.65 * Math.Max(0, 1 - (seconds / FlashDecay))),
            GlowPattern.Audio => 0.2 + (0.8 * Math.Clamp(audioLevel, 0, 1)),
            GlowPattern.Heartbeat => 0.3 + (0.7 * Heartbeat(seconds % HeartbeatPeriod)),
            GlowPattern.Custom => Curve(seconds),
            _ => 0.8,
        };

        return Math.Clamp(intensity * Strength, 0, 1);
    }

    /// <summary>True when the brightness or the light's place changes over time and needs a per-frame update.</summary>
    public bool IsAnimated => Pattern != GlowPattern.Steady || Motion != GlowMotion.None;

    /// <summary>
    /// How bright the light is at a point along the pill, from 0 (left end) to 1 (right end), as a multiple of the
    /// glow's overall brightness, <paramref name="seconds"/> after it started. 1 everywhere without a motion.
    /// </summary>
    public double ShapeAt(double position, double seconds)
    {
        double phase = (Math.Max(0, seconds) % MotionPeriod) / MotionPeriod;
        switch (Motion)
        {
            case GlowMotion.Shimmer:
            {
                // Back and forth, easing at the ends, as a soft bump about a third of the pill wide.
                double centre = 0.5 - (0.5 * Math.Cos(2 * Math.PI * phase));
                double d = (position - centre) / 0.28;
                return 0.55 + (0.6 * Math.Exp(-d * d));
            }

            case GlowMotion.Sweep:
            {
                // Enters past the left end and leaves past the right, so it is never cut off mid-pill.
                double centre = -0.25 + (1.5 * phase);
                double d = (position - centre) / 0.16;
                return 0.45 + (0.8 * Math.Exp(-d * d));
            }

            default:
                return 1;
        }
    }

    /// <summary>The colour at a point along the pill (0 left, 1 right), with <see cref="Accent"/> and <see cref="Motion"/>.</summary>
    public GlowColor ColorAt(double position, double seconds)
    {
        if (Accent is not { } accent)
        {
            return Color;
        }

        double mix = position;
        if (Motion == GlowMotion.Drift)
        {
            double phase = (Math.Max(0, seconds) % MotionPeriod) / MotionPeriod;
            mix = 0.5 + (0.5 * Math.Sin((2 * Math.PI * phase) + (Math.PI * (position - 0.5))));
        }

        return Color.Lerp(accent, mix);
    }

    // Two beats, the second softer, then a rest; 0..1.
    private static double Heartbeat(double t)
    {
        static double Beat(double t, double at, double width) => Math.Exp(-Math.Pow((t - at) / width, 2));
        return Math.Clamp(Beat(t, 0.15, 0.07) + (0.65 * Beat(t, 0.42, 0.08)), 0, 1);
    }

    private double Curve(double seconds)
    {
        if (Keyframes is not { Count: >= 2 } frames)
        {
            return 0.8;
        }

        int count = Math.Min(frames.Count, MaxKeyframes);
        double period = Math.Clamp(Period ?? 2, 0.2, 60);
        double at = (seconds % period) / period * count;
        int i = (int)Math.Floor(at) % count;
        double t = at - Math.Floor(at);

        // Smooth between neighbours, wrapping round to the first.
        double eased = t * t * (3 - (2 * t));
        double from = Math.Clamp(frames[i], 0, 1);
        double to = Math.Clamp(frames[(i + 1) % count], 0, 1);
        return from + ((to - from) * eased);
    }

    // 0 at the start of each period, 1 half way through, smooth in between.
    private static double Wave(double seconds, double period)
    {
        double phase = Math.Sin(Math.PI * (seconds % period) / period);
        return phase * phase;
    }
}

/// <summary>How a glow's intensity is put on screen, including the user's brightness setting.</summary>
public static class GlowOutput
{
    public const int MinPercent = 25;
    public const int MaxPercent = 200;
    public const int DefaultPercent = 100;

    // Below 1 this lifts dim glows much more than bright ones, so a subtle glow is still
    // clearly visible while the difference between subtle and strong remains.
    private const double Lift = 0.6;

    /// <summary>The user's setting as a multiplier, with anything out of range pulled back in.</summary>
    public static double Gain(int percent) => Math.Clamp(percent, MinPercent, MaxPercent) / 100.0;

    /// <summary>
    /// How strongly to draw a glow of <paramref name="intensity"/> (0..1). 1 is full opacity;
    /// above that, which takes a <paramref name="gain"/> over 1, there is only size left to add.
    /// </summary>
    public static double Level(double intensity, double gain) =>
        Math.Pow(Math.Clamp(intensity, 0, 1), Lift) * Math.Max(0, gain);
}

/// <summary>Picks a glow colour that represents an image, such as album art.</summary>
public static class AccentColor
{
    /// <summary>Weighted average of the image's colourful pixels, brightened to read as light. Null for greyscale images.</summary>
    /// <param name="bgra">32-bit pixels in B, G, R, A order.</param>
    public static GlowColor? FromPixels(ReadOnlySpan<byte> bgra)
    {
        double r = 0, g = 0, b = 0, weight = 0;
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            if (bgra[i + 3] < 128)
            {
                continue;
            }

            double pb = bgra[i] / 255.0, pg = bgra[i + 1] / 255.0, pr = bgra[i + 2] / 255.0;
            double max = Math.Max(pr, Math.Max(pg, pb));
            double min = Math.Min(pr, Math.Min(pg, pb));
            double saturation = max <= 0 ? 0 : (max - min) / max;

            // Vivid, reasonably bright pixels describe an image better than its greys and shadows.
            double w = saturation * saturation * max;
            r += pr * w;
            g += pg * w;
            b += pb * w;
            weight += w;
        }

        if (weight < 1e-3)
        {
            return null;
        }

        r /= weight;
        g /= weight;
        b /= weight;

        // Scale up so the brightest channel is at full strength: a glow should never be murky.
        double peak = Math.Max(r, Math.Max(g, b));
        double scale = peak > 0 ? 1 / peak : 1;
        return new GlowColor(ToByte(r * scale), ToByte(g * scale), ToByte(b * scale));

        static byte ToByte(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
    }
}
