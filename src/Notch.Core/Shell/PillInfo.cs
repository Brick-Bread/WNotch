namespace Notch.Core.Shell;

/// <summary>A piece of information the closed pill can show beside its activity, between dividers.</summary>
public enum PillSegmentKind
{
    Clock,
    Weather,
    Battery,
    Agents,
    Event,
    Deadline,
    Timer,
    Media,
    Stats,

    /// <summary>Every segment plugins set (<see cref="Plugins.IPluginPill"/>), in their order.</summary>
    Plugins,
}

/// <summary>How the info strip's segments are set out in the pill.</summary>
public enum PillSeparators
{
    /// <summary>Either side of the activity, a thin line between each.</summary>
    Lines,

    /// <summary>Either side of the activity, a gap between each and no line.</summary>
    Spaces,

    /// <summary>Every segment and then the activity, packed against the pill's left edge; spare room is on the right.</summary>
    StackedLeft,
}

/// <summary>One segment in the user's list: whether it shows, in the list's order.</summary>
public sealed class PillSegmentSetting
{
    public PillSegmentKind Kind { get; set; }

    public bool Enabled { get; set; }
}

/// <summary>The info strip's segments: their names, defaults, and how they are laid out in the pill.</summary>
public static class PillInfo
{
    /// <summary>The narrowest and widest the user may let the closed pill grow, in DIPs.</summary>
    public const int MinMaxWidth = 360;

    /// <summary>The window is 980 DIPs wide; this leaves room for the glow on both sides.</summary>
    public const int MaxMaxWidth = 920;

    public const int DefaultMaxWidth = 900;

    /// <summary>In the taskbar the pill sits over the taskbar's own buttons, so it never grows past this there.</summary>
    public const int TaskbarMaxWidth = 560;

    /// <summary>Clock, weather, battery and agents on, and whatever plugins add; the rest listed, off.</summary>
    public static List<PillSegmentSetting> Defaults() =>
    [
        new() { Kind = PillSegmentKind.Clock, Enabled = true },
        new() { Kind = PillSegmentKind.Weather, Enabled = true },
        new() { Kind = PillSegmentKind.Agents, Enabled = true },
        new() { Kind = PillSegmentKind.Battery, Enabled = true },
        new() { Kind = PillSegmentKind.Event, Enabled = false },
        new() { Kind = PillSegmentKind.Deadline, Enabled = false },
        new() { Kind = PillSegmentKind.Timer, Enabled = false },
        new() { Kind = PillSegmentKind.Media, Enabled = false },
        new() { Kind = PillSegmentKind.Stats, Enabled = false },
        new() { Kind = PillSegmentKind.Plugins, Enabled = true },
    ];

    public static string Name(PillSegmentKind kind) => kind switch
    {
        PillSegmentKind.Clock => "Clock and date",
        PillSegmentKind.Weather => "Weather",
        PillSegmentKind.Battery => "Battery",
        PillSegmentKind.Agents => "Agents (working, needs you, done)",
        PillSegmentKind.Event => "Next calendar event",
        PillSegmentKind.Deadline => "Next deadline",
        PillSegmentKind.Timer => "Timer and Pomodoro",
        PillSegmentKind.Media => "Media progress and time left",
        PillSegmentKind.Stats => "CPU and memory",
        PillSegmentKind.Plugins => "Plugin segments",
        _ => kind.ToString(),
    };

    /// <summary>
    /// Each kind once, in the saved order: unknown or repeated entries are dropped, and kinds added in a later
    /// version are appended, switched off, so an older settings file still lists them all.
    /// </summary>
    public static List<PillSegmentSetting> Normalize(IEnumerable<PillSegmentSetting>? saved)
    {
        var result = new List<PillSegmentSetting>();
        var seen = new HashSet<PillSegmentKind>();
        foreach (PillSegmentSetting item in saved ?? [])
        {
            if (item is not null && Enum.IsDefined(item.Kind) && seen.Add(item.Kind))
            {
                result.Add(new PillSegmentSetting { Kind = item.Kind, Enabled = item.Enabled });
            }
        }

        foreach (PillSegmentKind kind in Enum.GetValues<PillSegmentKind>())
        {
            if (seen.Add(kind))
            {
                result.Add(new PillSegmentSetting { Kind = kind, Enabled = false });
            }
        }

        return result;
    }

    public static int ClampMaxWidth(int width) => Math.Clamp(width, MinMaxWidth, MaxMaxWidth);

    /// <summary>
    /// Which segments fit, and on which side of the activity they go. Segments are taken in priority order (the
    /// user's list order) while the pill stays within <paramref name="maxWidth"/>; then the ones that fit are
    /// split, keeping their order, into a left half and a right half, so reading left to right follows the list.
    /// </summary>
    /// <param name="widths">The width of each segment that has something to show, in priority order.</param>
    /// <param name="centre">The width of the activity in the middle, or 0 when there is none.</param>
    /// <param name="divider">The room a divider between two neighbours takes, gaps included.</param>
    /// <param name="sides">The pill's ends: the padding before the first and after the last thing in it.</param>
    /// <returns>Indices into <paramref name="widths"/> for each side, and the pill's total width.</returns>
    /// <param name="split">False to keep every segment on the left, before the activity, instead of either side of it.</param>
    public static PillLayout Fit(IReadOnlyList<double> widths, double centre, double divider, double sides, double maxWidth, bool split = true)
    {
        var taken = new List<int>();
        double used = sides + centre;
        for (int i = 0; i < widths.Count; i++)
        {
            bool first = taken.Count == 0 && centre <= 0;
            double extra = widths[i] + (first ? 0 : divider);
            if (used + extra > maxWidth)
            {
                // Lower priorities may still be narrow enough; skip only this one.
                continue;
            }

            taken.Add(i);
            used += extra;
        }

        if (centre <= 0 || !split)
        {
            return new PillLayout(taken, [], Math.Ceiling(used));
        }

        int leftCount = (taken.Count + 1) / 2;
        return new PillLayout(taken[..leftCount], taken[leftCount..], Math.Ceiling(used));
    }
}

/// <param name="Left">Segments before the activity, or all of them when there is none.</param>
/// <param name="Right">Segments after the activity.</param>
/// <param name="Width">The pill's width with them: its ends, the activity, the segments and their dividers.</param>
public sealed record PillLayout(IReadOnlyList<int> Left, IReadOnlyList<int> Right, double Width);
