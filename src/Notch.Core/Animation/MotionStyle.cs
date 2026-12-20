namespace Notch.Core.Animation;

/// <summary>How the notch moves as it opens, closes and changes size. Chosen in Settings > Appearance.</summary>
public enum MotionStyle
{
    /// <summary>Stretches sideways a beat before it drops, with a soft overshoot, the way the Dynamic Island opens.</summary>
    Smooth,

    /// <summary>More spring: a livelier overshoot that settles with a little wobble.</summary>
    Bouncy,

    /// <summary>Quick and firm: no overshoot, short fades.</summary>
    Snappy,

    /// <summary>Slow and soft, for those who prefer less movement: no overshoot, no blur, long gentle fades.</summary>
    Gentle,
}

/// <summary>The springs and fades of one <see cref="MotionStyle"/>. Responses in seconds; damping as a ratio (1 is critical).</summary>
/// <param name="FadeScale">Multiplies the content fades' durations and delays.</param>
/// <param name="ContentBlur">Content comes in from, and leaves to, a blur of this radius; 0 for none.</param>
/// <param name="ContentRise">How far, in DIPs, the open notch's content rises into place as it comes in.</param>
public sealed record MotionTuning(
    (double Response, double Damping) GrowWidth,
    (double Response, double Damping) GrowHeight,
    (double Response, double Damping) ShrinkWidth,
    (double Response, double Damping) ShrinkHeight,
    (double Response, double Damping) Corners,
    double FadeScale,
    double ContentBlur,
    double ContentRise)
{
    /// <summary>The slowest, usual and fastest speeds, as percentages of the style's own pace.</summary>
    public const int MinSpeed = 50;
    public const int DefaultSpeed = 100;
    public const int MaxSpeed = 250;

    /// <summary>
    /// The same motion at <paramref name="percent"/> of its pace: springs answer sooner and fades are shorter when
    /// faster. Their feel (overshoot, damping) stays. Clamped to 50..250.
    /// </summary>
    public MotionTuning AtSpeed(int percent)
    {
        double factor = Math.Clamp(percent, MinSpeed, MaxSpeed) / 100.0;
        (double, double) Faster((double Response, double Damping) spring) => (spring.Response / factor, spring.Damping);
        return this with
        {
            GrowWidth = Faster(GrowWidth),
            GrowHeight = Faster(GrowHeight),
            ShrinkWidth = Faster(ShrinkWidth),
            ShrinkHeight = Faster(ShrinkHeight),
            Corners = Faster(Corners),
            FadeScale = FadeScale / factor,
        };
    }

    public static MotionTuning For(MotionStyle style, int speed) => For(style).AtSpeed(speed);

    public static MotionTuning For(MotionStyle style) => style switch
    {
        MotionStyle.Bouncy => new((0.38, 0.6), (0.46, 0.62), (0.36, 0.78), (0.3, 0.82), (0.3, 0.9), 1, 8, 10),
        MotionStyle.Snappy => new((0.24, 0.9), (0.28, 0.92), (0.22, 1), (0.2, 1), (0.2, 1), 0.7, 4, 4),
        MotionStyle.Gentle => new((0.5, 1), (0.56, 1), (0.46, 1), (0.42, 1), (0.42, 1), 1.5, 0, 0),
        _ => new((0.34, 0.74), (0.42, 0.76), (0.34, 0.9), (0.28, 0.94), (0.3, 1), 1, 6, 8),
    };
}
