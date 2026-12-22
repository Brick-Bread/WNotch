using System.Text.Json.Serialization;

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

/// <summary>One segment in the user's list: whether it shows, in the list's order, on which side, and how.</summary>
public sealed class PillSegmentSetting
{
    public PillSegmentKind Kind { get; set; }

    public bool Enabled { get; set; }

    /// <summary>The side of the activity it is on. Null in settings from before this could be chosen; <see cref="PillInfo.Normalize"/> fills it in.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<PillSide>))]
    public PillSide? Side { get; set; }

    /// <summary>The <see cref="PillInfo.Options"/> the user changed, by key; the rest are as they come.</summary>
    public Dictionary<string, bool> Options { get; set; } = [];

    /// <summary>Whether an option is on.</summary>
    public bool Has(string key) =>
        Options.TryGetValue(key, out bool on) ? on : PillInfo.Options(Kind).FirstOrDefault(o => o.Key == key)?.Default ?? false;
}

/// <summary>Where a segment is in the pill: before the activity or after it.</summary>
public enum PillSide
{
    Left,
    Right,
}

/// <summary>Something about a segment the user can switch on or off.</summary>
public sealed record PillSegmentOption(string Key, string Label, bool Default);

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

    /// <summary>Clock and weather on the left, agents, battery and whatever plugins add on the right; the rest listed, off.</summary>
    public static List<PillSegmentSetting> Defaults() =>
    [
        On(PillSegmentKind.Clock),
        On(PillSegmentKind.Weather),
        On(PillSegmentKind.Agents),
        On(PillSegmentKind.Battery),
        Off(PillSegmentKind.Event),
        Off(PillSegmentKind.Deadline),
        Off(PillSegmentKind.Timer),
        Off(PillSegmentKind.Media),
        Off(PillSegmentKind.Stats),
        On(PillSegmentKind.Plugins),
    ];

    private static PillSegmentSetting On(PillSegmentKind kind) => new() { Kind = kind, Enabled = true, Side = DefaultSide(kind) };

    private static PillSegmentSetting Off(PillSegmentKind kind) => new() { Kind = kind, Enabled = false, Side = DefaultSide(kind) };

    private static PillSide DefaultSide(PillSegmentKind kind) =>
        kind is PillSegmentKind.Clock or PillSegmentKind.Weather or PillSegmentKind.Event ? PillSide.Left : PillSide.Right;

    /// <summary>What the user can switch on and off about a segment.</summary>
    public static IReadOnlyList<PillSegmentOption> Options(PillSegmentKind kind) => kind switch
    {
        PillSegmentKind.Clock => [new("date", "Date", true), new("seconds", "Seconds", false)],
        PillSegmentKind.Weather => [new("icon", "Icon", true)],
        PillSegmentKind.Battery => [new("icon", "Icon", true), new("low", "Only while charging or below 30%", false)],
        PillSegmentKind.Agents => [new("needs", "Only when one needs you", false)],
        PillSegmentKind.Event => [new("title", "Title", true), new("soon", "Only in the hour before", false)],
        PillSegmentKind.Deadline => [new("title", "Title", true)],
        PillSegmentKind.Timer => [new("name", "Name", true)],
        PillSegmentKind.Media => [new("title", "Title", true), new("bar", "Progress bar", true), new("left", "Time left", true)],
        PillSegmentKind.Stats => [new("cpu", "CPU", true), new("memory", "Memory", true)],
        _ => [],
    };

    /// <summary>The name on a chip in the pill's editor, where <see cref="Name"/> would not fit.</summary>
    public static string ShortName(PillSegmentKind kind) => kind switch
    {
        PillSegmentKind.Event => "Next event",
        PillSegmentKind.Media => "Music",
        PillSegmentKind.Stats => "CPU, RAM",
        _ => kind.ToString(),
    };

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
    /// version are appended, switched off, so an older settings file still lists them all. Segments saved before they
    /// had a side get the one they were drawn on: the first half of those that show on the left, the rest on the right.
    /// </summary>
    public static List<PillSegmentSetting> Normalize(IEnumerable<PillSegmentSetting>? saved)
    {
        var result = new List<PillSegmentSetting>();
        var seen = new HashSet<PillSegmentKind>();
        foreach (PillSegmentSetting item in saved ?? [])
        {
            if (item is not null && Enum.IsDefined(item.Kind) && seen.Add(item.Kind))
            {
                result.Add(new PillSegmentSetting
                {
                    Kind = item.Kind,
                    Enabled = item.Enabled,
                    Side = item.Side is { } side && Enum.IsDefined(side) ? side : null,
                    Options = new Dictionary<string, bool>(item.Options ?? []),
                });
            }
        }

        int showing = result.Count(s => s.Enabled);
        int before = 0;
        foreach (PillSegmentSetting item in result)
        {
            item.Side ??= !item.Enabled ? DefaultSide(item.Kind) : before < (showing + 1) / 2 ? PillSide.Left : PillSide.Right;
            before += item.Enabled ? 1 : 0;
        }

        foreach (PillSegmentKind kind in Enum.GetValues<PillSegmentKind>())
        {
            if (seen.Add(kind))
            {
                result.Add(Off(kind));
            }
        }

        return result;
    }

    public static int ClampMaxWidth(int width) => Math.Clamp(width, MinMaxWidth, MaxMaxWidth);

    /// <summary>
    /// Which segments fit, and on which side of the activity they go. Room goes to the ones furthest out first, from
    /// both ends inwards, while the pill stays within <paramref name="maxWidth"/>; one too wide is left out and those
    /// after it still get their chance. Each side keeps its order.
    /// </summary>
    /// <param name="widths">The width of each segment that has something to show, in the user's order.</param>
    /// <param name="right">Whether each of them is on the right of the activity.</param>
    /// <param name="centre">The width of the activity in the middle, or 0 when there is none.</param>
    /// <param name="divider">The room a divider between two neighbours takes, gaps included.</param>
    /// <param name="sides">The pill's ends: the padding before the first and after the last thing in it.</param>
    /// <param name="split">False to keep every segment on the left, before the activity, instead of either side of it.</param>
    /// <returns>Indices into <paramref name="widths"/> for each side, and the pill's total width.</returns>
    public static PillLayout Fit(IReadOnlyList<double> widths, IReadOnlyList<bool> right, double centre, double divider, double sides, double maxWidth, bool split = true)
    {
        var lefts = new List<int>();
        var rights = new List<int>();
        for (int i = 0; i < widths.Count; i++)
        {
            (right[i] ? rights : lefts).Add(i);
        }

        var taken = new HashSet<int>();
        double used = sides + centre;
        for (int step = 0; step < Math.Max(lefts.Count, rights.Count); step++)
        {
            if (step < lefts.Count)
            {
                Take(lefts[step]);
            }

            if (step < rights.Count)
            {
                Take(rights[^(step + 1)]);
            }
        }

        lefts.RemoveAll(i => !taken.Contains(i));
        rights.RemoveAll(i => !taken.Contains(i));
        return centre <= 0 || !split
            ? new PillLayout([.. lefts, .. rights], [], Math.Ceiling(used))
            : new PillLayout(lefts, rights, Math.Ceiling(used));

        void Take(int i)
        {
            double extra = widths[i] + (taken.Count == 0 && centre <= 0 ? 0 : divider);
            if (used + extra <= maxWidth)
            {
                taken.Add(i);
                used += extra;
            }
        }
    }
}

/// <param name="Left">Segments before the activity, or all of them when there is none.</param>
/// <param name="Right">Segments after the activity.</param>
/// <param name="Width">The pill's width with them: its ends, the activity, the segments and their dividers.</param>
public sealed record PillLayout(IReadOnlyList<int> Left, IReadOnlyList<int> Right, double Width);
