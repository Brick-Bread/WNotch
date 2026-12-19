namespace Notch.Core.Activities;

/// <summary>Higher tiers win the pill. Ties go to the most recently published activity.</summary>
public enum ActivityTier
{
    /// <summary>
    /// A figure to glance at, such as a stopwatch or a player count. While nothing of a higher tier is showing, every
    /// glance activity is drawn side by side in the pill, from any source: its glyph or image and its title (or its
    /// clock, see <see cref="Activity.CountingFrom"/>), in <see cref="Activity.Order"/>. Stays until removed. API version 10.
    /// </summary>
    Glance = -1,

    /// <summary>Long-running background state: media playing, timer running, agent working.</summary>
    Ongoing = 0,

    /// <summary>Something wants the user: agent waiting for input, timer finished.</summary>
    Attention = 1,

    /// <summary>Short-lived HUD (volume, brightness, charging) that expires on its own.</summary>
    Transient = 2,
}

/// <summary>How an activity's closed view comes into the pill when it takes it. API version 12.</summary>
public enum PillEntrance
{
    /// <summary>Notch's choice: a soft fade, or for its own activities, what suits them.</summary>
    Default,

    /// <summary>Fades in from slightly smaller and out of focus.</summary>
    Fade,

    /// <summary>Slides in from the screen edge.</summary>
    Slide,

    /// <summary>Pops up from small with a little overshoot.</summary>
    Pop,

    /// <summary>Drops in and bounces to rest.</summary>
    Bounce,

    /// <summary>Comes into focus from a strong blur.</summary>
    Blur,
}

/// <summary>A movement an activity's closed view keeps making while it is in the pill. API version 12.</summary>
public enum PillEffect
{
    /// <summary>Notch's choice: none, or for its own activities, what suits them.</summary>
    Default,

    /// <summary>Stays still.</summary>
    None,

    /// <summary>Bobs gently up and down.</summary>
    Float,

    /// <summary>Swells and settles slowly, as if breathing.</summary>
    Pulse,

    /// <summary>A short wiggle every few seconds, to catch the eye.</summary>
    Shake,

    /// <summary>A glint of light passes over it every few seconds.</summary>
    Glint,
}

public sealed record Activity
{
    /// <summary>Stable per source, e.g. "media" or "hud.volume". Publishing the same id replaces it.</summary>
    public required string Id { get; init; }

    public required ActivityTier Tier { get; init; }

    public required string Title { get; init; }

    public string? Detail { get; init; }

    /// <summary>A Segoe Fluent Icons code point.</summary>
    public string? Glyph { get; init; }

    /// <summary>
    /// The coding agent this is about, by <see cref="Agents.AgentCatalog"/> id ("claude", "codex", ...). The pill
    /// shows that agent's logo in place of <see cref="Glyph"/> when it has one.
    /// </summary>
    public string? AgentId { get; init; }

    /// <summary>What that agent is doing, for an activity about an agent; null otherwise.</summary>
    public Agents.AgentState? AgentState { get; init; }

    /// <summary>Encoded image bytes (PNG or JPEG) shown in place of <see cref="Glyph"/>, e.g. album art.</summary>
    public byte[]? Image { get; init; }

    /// <summary>0..1, or null when the activity has no meaningful progress.</summary>
    public double? Progress { get; init; }

    /// <summary>Light around the notch while this activity is on top; null for none.</summary>
    public Glow? Glow { get; init; }

    /// <summary>Only used by <see cref="ActivityTier.Transient"/>; defaults to <see cref="ActivityManager.DefaultTransientLifetime"/>.</summary>
    public TimeSpan? Lifetime { get; init; }

    /// <summary>
    /// For a plugin's activity: the <see cref="Plugins.PluginPage.Id"/> of one of the plugin's pages, which clicking the
    /// pill opens while this activity is showing, instead of Home. Null opens Home as usual. API version 9.
    /// </summary>
    public string? OpensPage { get; init; }

    /// <summary>
    /// A clock that counts up from this moment, shown in place of <see cref="Detail"/>. Notch keeps it ticking, so a
    /// running stopwatch needs no update each second. To pause, publish again with the time it stopped at as the
    /// detail and no clock. API version 9.
    /// </summary>
    public DateTimeOffset? CountingFrom { get; init; }

    /// <summary>
    /// For a <see cref="ActivityTier.Glance"/> activity: its place in the row, lower first. Activities with the same
    /// order stand in the order of their ids. API version 10.
    /// </summary>
    public int Order { get; init; }

    /// <summary>
    /// The activity's own closed view: returns a <c>System.Windows.FrameworkElement</c> drawn in the middle of the closed
    /// pill, in place of the glyph, title and detail, while this activity is on top. Notch calls it on the UI thread
    /// when the activity is published (again) and keeps the element until then, so the element may animate and update
    /// itself. It is laid out 18 to 26 DIPs tall (the pill's height) and <see cref="PillWidth"/> wide. Not used for
    /// <see cref="ActivityTier.Glance"/> or <see cref="ActivityTier.Transient"/> activities. API version 12.
    /// </summary>
    public Func<object>? PillView { get; init; }

    /// <summary>
    /// How wide the pill is while it shows this activity, in DIPs, ends included; null for Notch's usual width.
    /// Clamped to 120..600. API version 12.
    /// </summary>
    public double? PillWidth { get; init; }

    /// <summary>How the closed view comes into the pill. API version 12.</summary>
    public PillEntrance PillEntrance { get; init; }

    /// <summary>A movement the closed view keeps making while it is in the pill. API version 12.</summary>
    public PillEffect PillEffect { get; init; }
}
