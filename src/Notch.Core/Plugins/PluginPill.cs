namespace Notch.Core.Plugins;

/// <summary>
/// One of a plugin's segments in the pill's info strip: a small glyph, a short text, an optional bar and a quieter
/// second text, between dividers beside whatever the pill shows. API version 12.
/// </summary>
public sealed record PluginPillSegment
{
    /// <summary>Stable per plugin; setting the same id again updates the segment.</summary>
    public required string Id { get; init; }

    /// <summary>The main text, kept short: a figure, a name. Trimmed with an ellipsis past about 160 DIPs.</summary>
    public required string Text { get; init; }

    /// <summary>A quieter text after it, such as a unit or "in 5m".</summary>
    public string? Detail { get; init; }

    /// <summary>A Segoe Fluent Icons code point shown before the text.</summary>
    public string? Glyph { get; init; }

    /// <summary>Colours the glyph, and the text when <see cref="TintText"/> is set. Null for the theme's colours.</summary>
    public Activities.GlowColor? Color { get; init; }

    /// <summary>Colours the text as well as the glyph.</summary>
    public bool TintText { get; init; }

    /// <summary>0..1 for a small bar between the text and the detail; null for none.</summary>
    public double? Progress { get; init; }

    /// <summary>Its place among the plugin segments (from all plugins), lower first. Ties go by plugin and id.</summary>
    public int Order { get; init; }

    /// <summary>
    /// Optionally, the segment's own view: returns a <c>System.Windows.FrameworkElement</c> drawn in place of the
    /// glyph and texts, at most 18 DIPs tall and 220 wide. Called on the UI thread each time the segment is set.
    /// </summary>
    public Func<object>? View { get; init; }

    /// <summary>A longer description. The closed pill opens when the pointer reaches it, so this is rarely seen.</summary>
    public string? ToolTip { get; init; }
}

/// <summary>
/// The plugin's segments in the pill's info strip. The user switches plugin segments on or off, and places them among
/// Notch's own, in Settings > Pill; they show only while the info strip is on. API version 12.
/// </summary>
public interface IPluginPill
{
    /// <summary>Shows <paramref name="segment"/>, or updates the one with the same id.</summary>
    void SetSegment(PluginPillSegment segment);

    /// <summary>Takes a segment away. False when it was not showing.</summary>
    bool RemoveSegment(string id);

    /// <summary>Takes all the plugin's segments away.</summary>
    void Clear();
}

/// <summary>Every plugin's segments, for the shell to draw. Thread-safe.</summary>
public sealed class PluginPillBoard
{
    /// <summary>How many segments one plugin may have; more are not shown.</summary>
    public const int MaxPerPlugin = 4;

    private readonly Lock _gate = new();
    private readonly Dictionary<(string Plugin, string Id), PluginPillSegment> _segments = [];

    /// <summary>Raised, on the thread that caused it, when a segment is set or removed.</summary>
    public event EventHandler? Changed;

    public bool Set(string pluginId, PluginPillSegment segment)
    {
        lock (_gate)
        {
            if (!_segments.ContainsKey((pluginId, segment.Id)) && _segments.Keys.Count(k => k.Plugin == pluginId) >= MaxPerPlugin)
            {
                return false;
            }

            _segments[(pluginId, segment.Id)] = segment;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool Remove(string pluginId, string id)
    {
        bool removed;
        lock (_gate)
        {
            removed = _segments.Remove((pluginId, id));
        }

        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    public void Clear(string pluginId)
    {
        bool any;
        lock (_gate)
        {
            List<(string, string)> keys = [.. _segments.Keys.Where(k => k.Plugin == pluginId)];
            keys.ForEach(k => _segments.Remove(k));
            any = keys.Count > 0;
        }

        if (any)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Every segment, in order, with the plugin it is from.</summary>
    public IReadOnlyList<(string PluginId, PluginPillSegment Segment)> Snapshot()
    {
        lock (_gate)
        {
            return [.. _segments
                .OrderBy(e => e.Value.Order)
                .ThenBy(e => e.Key.Plugin, StringComparer.Ordinal)
                .ThenBy(e => e.Key.Id, StringComparer.Ordinal)
                .Select(e => (e.Key.Plugin, e.Value))];
        }
    }
}
