using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Notch.Core.Activities;
using Notch.Core.Agents;
using Notch.Core.Deadlines;
using Notch.Core.Media;
using Notch.Core.Shell;
using Notch.Core.Widgets;
using Windows.System.Power;

namespace Notch.App.Shell;

// The info strip: small segments (clock, weather, battery, agents, what is next...) either side of the pill's
// activity, between thin dividers, so the closed notch can grow wide and show a lot at a glance. With nothing
// going on, the segments alone make the resting pill.
public partial class NotchWindow
{
    /// <summary>A divider: a gap, a one-pixel line, a gap. With Spaces the line is left out and the gap kept.</summary>
    private const double InfoDividerGap = 10;
    private const double LinedDividerRoom = (2 * InfoDividerGap) + 1;

    /// <summary>Stacked against the left, segments sit closer together.</summary>
    private const double StackedDividerRoom = 12;

    private PillSeparators Separators => _settings.PillSeparators;

    private double InfoDividerRoom => Separators == PillSeparators.StackedLeft ? StackedDividerRoom : LinedDividerRoom;

    /// <summary>The pill's ends when the strip is all it shows: CompactLayer's margins plus a little room.</summary>
    private const double InfoBareSides = 8 + 12 + 6;

    /// <summary>Segment widths are rounded up to this, so a figure that ticks over does not make the pill twitch.</summary>
    private const double InfoWidthStep = 6;

    private static readonly TimeSpan PillWeatherEvery = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan PillWeatherRetry = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PillStatsEvery = TimeSpan.FromSeconds(2);

    private readonly Dictionary<string, InfoSegment> _infoSegments = [];

    /// <summary>The pill's width with the strip, worked out by <see cref="ArrangeInfoStrip"/>; 0 while it shows none.</summary>
    private double _infoWidth;

    /// <summary>What the strip holds and where, and how wide each was, so a tick only lays it out again when that changes.</summary>
    private string _infoArrangement = "";

    // What the arrangement in _infoArrangement was made of, to tell cheaply that a tick changed nothing.
    private readonly List<(InfoSegment Segment, double Width)> _arrangedLeft = [];
    private readonly List<(InfoSegment Segment, double Width)> _arrangedRight = [];
    private string? _arrangedKey;
    private bool _arrangedWithCentre;
    private PillSeparators _arrangedSeparators;

    // Working lists for ArrangeInfoStrip, kept so a tick allocates none.
    private readonly List<InfoSegment> _infoShown = [];
    private readonly List<double> _infoWidths = [];
    private readonly List<bool> _infoOnRight = [];

    private (string Key, string Text, string Glyph)? _pillWeather;
    private DateTime _pillWeatherDue;
    private bool _pillWeatherFetching;
    private Notch.Core.Widgets.SystemStats? _pillStats;
    private DateTime _pillStatsDue;

    private bool InfoStripOn => _settings.PillInfoStrip && _settings.PillSegments.Any(s => s.Enabled);

    private bool SegmentOn(PillSegmentKind kind) =>
        InfoStripOn && _settings.PillSegments.Any(s => s.Kind == kind && s.Enabled);

    /// <summary>True when the resting notch, with no activity, is the strip rather than the slim bar.</summary>
    private bool IdleShowsStrip => InfoStripOn && !_aside && _infoWidth > 0 && !_expanded;

    private double InfoMaxWidth
    {
        get
        {
            double max = PillInfo.ClampMaxWidth(_settings.PillMaxWidth);
            return _placement.AtBottom ? Math.Min(max, PillInfo.TaskbarMaxWidth) : max;
        }
    }

    /// <summary>
    /// Fills the segments and puts the ones that fit either side of the activity, for the mode the notch is going to.
    /// Called by Refresh before the shape is worked out, which then uses <see cref="_infoWidth"/>.
    /// </summary>
    /// <param name="centre">The width the activity takes, or 0 when the pill has none.</param>
    private void ArrangeInfoStrip(NotchMode mode, Activity? top, double centre)
    {
        StackPillLeft(InfoStripOn && !_aside && Separators == PillSeparators.StackedLeft && mode is NotchMode.Compact or NotchMode.Idle, centre);

        // A HUD is brief and must read at once; the open notch has room for everything anyway.
        // Over a window what comes up is as narrow as it can be.
        if (!InfoStripOn || _aside || mode is NotchMode.Peek or NotchMode.Expanded)
        {
            ClearInfoStrip(keepWidth: (_aside || mode is NotchMode.Expanded) && InfoStripOn);
            return;
        }

        // The lists are kept between calls: this runs every second, and usually finds what it found the last time.
        List<InfoSegment> shown = _infoShown;
        shown.Clear();
        List<bool> onRight = _infoOnRight;
        onRight.Clear();
        foreach (PillSegmentSetting setting in _settings.PillSegments)
        {
            if (!setting.Enabled)
            {
                continue;
            }

            if (setting.Kind == PillSegmentKind.Plugins)
            {
                // Every plugin segment, in their own order, where the user placed "Plugin segments".
                foreach ((string pluginId, Notch.Core.Plugins.PluginPillSegment item) in _pluginPill.Snapshot())
                {
                    InfoSegment segment = SegmentFor(PillSegmentKind.Plugins, $"{pluginId}/{item.Id}");
                    if (FillPluginSegment(segment, item))
                    {
                        shown.Add(segment);
                        onRight.Add(setting.Side == PillSide.Right);
                    }
                }

                continue;
            }

            InfoSegment own = SegmentFor(setting.Kind, setting.Kind.ToString());
            if (FillSegment(own, setting, top))
            {
                shown.Add(own);
                onRight.Add(setting.Side == PillSide.Right);
            }
        }

        List<double> widths = _infoWidths;
        widths.Clear();
        foreach (InfoSegment segment in shown)
        {
            // Measured again only when what it shows changed; a segment that kept its text keeps its width.
            if (segment.NeedsMeasure)
            {
                segment.Root.MinWidth = 0;
                segment.Root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                segment.Width = Math.Ceiling(segment.Root.DesiredSize.Width / InfoWidthStep) * InfoWidthStep;
                segment.Root.MinWidth = segment.Width;
                segment.NeedsMeasure = false;
            }

            widths.Add(segment.Width);
        }

        bool stacked = Separators == PillSeparators.StackedLeft;
        PillLayout layout = PillInfo.Fit(widths, onRight, centre, InfoDividerRoom, centre > 0 ? 0 : InfoBareSides, InfoMaxWidth, split: !stacked);
        if (layout.Left.Count + layout.Right.Count == 0)
        {
            ClearInfoStrip(keepWidth: false);
            return;
        }

        // The key naming the arrangement is only written out when it may differ from the last one.
        string arrangement = SameArrangement(layout, shown, widths, centre > 0)
            ? _infoArrangement
            : string.Join(",", layout.Left.Select(i => $"{shown[i].Key}:{widths[i]}"))
                + "|" + string.Join(",", layout.Right.Select(i => $"{shown[i].Key}:{widths[i]}"))
                + "|" + (centre > 0) + "|" + Separators;
        _infoWidth = layout.Width;

        bool bare = centre <= 0;
        if (bare)
        {
            // The strip is the whole pill: nothing of the activity's own parts shows.
            CompactIcon.Visibility = CompactText.Visibility = CompactRight.Visibility = GlanceRow.Visibility = CompactCustom.Visibility = Visibility.Collapsed;
            StopPillAnimations();
        }

        if (arrangement == _infoArrangement)
        {
            RememberArrangement(layout, shown, widths, centre > 0);
            return;
        }

        _infoArrangement = arrangement;
        RememberArrangement(layout, shown, widths, centre > 0);
        Place(InfoLeft, [.. layout.Left.Select(i => shown[i].Root)], dividerBefore: false, dividerAfter: !bare);
        Place(InfoRight, [.. layout.Right.Select(i => shown[i].Root)], dividerBefore: true, dividerAfter: false);
        InfoLeft.Margin = new Thickness(bare ? 6 : 4, 0, 0, 0);
        InfoRight.Margin = new Thickness(0, 0, 2, 0);

        void Place(StackPanel panel, List<FrameworkElement> items, bool dividerBefore, bool dividerAfter)
        {
            foreach (FrameworkElement item in items)
            {
                (item.Parent as Panel)?.Children.Remove(item);
            }

            panel.Children.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0 || dividerBefore)
                {
                    panel.Children.Add(Divider());
                }

                panel.Children.Add(items[i]);
            }

            if (items.Count > 0 && dividerAfter)
            {
                panel.Children.Add(Divider());
            }

            panel.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>
    /// True when the layout puts the same segments, as wide, on the same sides as the arrangement in
    /// <see cref="_infoArrangement"/>, so its key need not be written out again. Anything that set the key
    /// itself (to force a new layout, or clear it) makes this false.
    /// </summary>
    private bool SameArrangement(PillLayout layout, List<InfoSegment> shown, List<double> widths, bool withCentre)
    {
        if (!ReferenceEquals(_infoArrangement, _arrangedKey) || _arrangedWithCentre != withCentre || _arrangedSeparators != Separators)
        {
            return false;
        }

        return Same(_arrangedLeft, layout.Left) && Same(_arrangedRight, layout.Right);

        bool Same(List<(InfoSegment Segment, double Width)> before, IReadOnlyList<int> now)
        {
            if (before.Count != now.Count)
            {
                return false;
            }

            for (int i = 0; i < now.Count; i++)
            {
                if (!ReferenceEquals(before[i].Segment, shown[now[i]]) || before[i].Width != widths[now[i]])
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Keeps what <see cref="SameArrangement"/> compares against, for the key now in <see cref="_infoArrangement"/>.</summary>
    private void RememberArrangement(PillLayout layout, List<InfoSegment> shown, List<double> widths, bool withCentre)
    {
        _arrangedKey = _infoArrangement;
        _arrangedWithCentre = withCentre;
        _arrangedSeparators = Separators;
        _arrangedLeft.Clear();
        _arrangedRight.Clear();
        foreach (int i in layout.Left)
        {
            _arrangedLeft.Add((shown[i], widths[i]));
        }

        foreach (int i in layout.Right)
        {
            _arrangedRight.Add((shown[i], widths[i]));
        }
    }

    private void ClearInfoStrip(bool keepWidth)
    {
        // Opening keeps the last width: closing again returns straight to it instead of passing through the bare pill.
        if (!keepWidth)
        {
            _infoWidth = 0;
        }

        if (_infoArrangement.Length == 0)
        {
            return;
        }

        _infoArrangement = "";
        InfoLeft.Children.Clear();
        InfoRight.Children.Clear();
        InfoLeft.Visibility = InfoRight.Visibility = Visibility.Collapsed;
    }

    /// <summary>What goes between two segments: a thin line with a gap either side, or the gap alone.</summary>
    private Border Divider()
    {
        bool stacked = Separators == PillSeparators.StackedLeft;
        var line = new Border
        {
            Width = stacked ? StackedDividerRoom : 1,
            Height = 12,
            Margin = stacked ? new Thickness(0) : new Thickness(InfoDividerGap, 0, InfoDividerGap, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.32,
            IsHitTestVisible = false,
        };
        if (Separators == PillSeparators.Lines)
        {
            line.SetResourceReference(Border.BackgroundProperty, "SecondaryTextBrush");
        }

        return line;
    }

    /// <summary>
    /// Stacked against the left, the activity takes only the room it needs, right after the segments, and the pill's
    /// spare room moves to its right end; its title still scrolls when it is longer than the room the activity has.
    /// </summary>
    private void StackPillLeft(bool stacked, double centre)
    {
        CompactTextColumn.Width = stacked ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        CompactSpareColumn.Width = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        GlanceRow.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        if (!stacked || centre <= 0)
        {
            CompactText.ClearValue(MaxWidthProperty);
            return;
        }

        CompactRight.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Thickness ends = CompactLayer.Margin;
        Thickness gap = CompactText.Margin;
        double room = centre - ends.Left - ends.Right - CompactIcon.Width - gap.Left - gap.Right - CompactRight.DesiredSize.Width;
        CompactText.MaxWidth = Math.Max(40, room);
    }

    /// <summary>Once a second: moves the segments on and, when one appeared, went or changed size, lays the pill out again.</summary>
    private void TickInfoStrip()
    {
        if (!InfoStripOn || _aside || _hiddenForFullscreen || _expanded)
        {
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (SegmentOn(PillSegmentKind.Weather) && now >= _pillWeatherDue)
        {
            _ = FetchPillWeatherAsync();
        }

        // The pill shows only CPU and memory: two cheap calls, on this thread, rather than the full sample with the
        // GPU counters and temperatures the Stats tab reads. Not while a full sample is under way on another thread.
        if (SegmentOn(PillSegmentKind.Stats) && now >= _pillStatsDue && !_statsTimer.IsEnabled && !_statsSampling)
        {
            _pillStatsDue = now + PillStatsEvery;
            _pillStats = _stats.SampleCpuAndMemory();
        }

        string before = _infoArrangement;
        double width = _infoWidth;
        IReadOnlyList<Activity> activities = PillActivities();
        NotchMode mode = NotchModeResolver.Resolve(false, activities);
        ArrangeInfoStrip(mode, activities.Count > 0 ? activities[0] : null, CentreWidth(mode, activities.Count > 0 ? activities[0] : null));
        if (before != _infoArrangement || Math.Abs(width - _infoWidth) > 0.5)
        {
            Refresh();
        }
    }

    /// <summary>What the activity in the middle of the pill takes, as it would be without the strip.</summary>
    private double CentreWidth(NotchMode mode, Activity? top) => mode switch
    {
        NotchMode.Compact when top?.Tier == ActivityTier.Glance => _glanceWidth,
        NotchMode.Compact when top is not null && IsMedia(top) && top.PillWidth is null => _mediaPillWidth + (_deadlineChipShown ? DeadlineChipRoom : 0),
        NotchMode.Compact => PillWidth(top) + (_deadlineChipShown ? DeadlineChipRoom : 0),
        _ => 0,
    };

    private InfoSegment SegmentFor(PillSegmentKind kind, string key)
    {
        if (!_infoSegments.TryGetValue(key, out InfoSegment? segment))
        {
            segment = new InfoSegment(kind, key);
            _infoSegments[key] = segment;
        }

        return segment;
    }

    /// <summary>A plugin's segment: its glyph, texts and bar, or the view it draws itself.</summary>
    private bool FillPluginSegment(InfoSegment segment, Notch.Core.Plugins.PluginPillSegment item)
    {
        // The board hands out the same item until the plugin sets the segment again.
        if (!segment.Refill(item))
        {
            return segment.Shows;
        }

        segment.Shows = true;

        segment.Root.ToolTip = item.ToolTip;
        if (item.View is { } view)
        {
            // Built again only when the plugin set the segment anew; otherwise its element keeps its own state.
            if (!ReferenceEquals(segment.Source, item))
            {
                segment.Source = item;
                UIElement element = PluginViews.Create(view);
                segment.Custom.Child = element;
            }

            segment.Custom.Visibility = Visibility.Visible;
            return true;
        }

        segment.Custom.Child = null;
        segment.Source = null;
        if (string.IsNullOrWhiteSpace(item.Text) && string.IsNullOrEmpty(item.Glyph))
        {
            // Remembered, so the item is not looked at again until the plugin changes it.
            segment.Shows = false;
            return false;
        }

        segment.Set(item.Text, item.Detail, item.Glyph, maxText: 160);
        if (item.Color is { } color)
        {
            Brush tint = ThemeManager.Brush(ThemeManager.IsLight ? color.OnLight() : color);
            segment.Glyph.Foreground = tint;
            if (item.TintText)
            {
                segment.Text.Foreground = tint;
            }

            segment.Bar.Foreground = tint;
        }

        if (item.Progress is { } progress && double.IsFinite(progress))
        {
            segment.Bar.Value = Math.Clamp(progress, 0, 1);
            segment.Bar.Visibility = Visibility.Visible;
        }

        return true;
    }

    private void OnPluginPillChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        _infoArrangement = "\0";
        if (!_expanded)
        {
            Refresh();
        }
    });

    /// <summary>
    /// Puts what the segment is about in it; false when it has nothing to show just now. A segment that would show
    /// what it shows already is left as it is (see <see cref="InfoSegment.Refill"/>), so a tick that changes nothing
    /// sets nothing and measures nothing.
    /// </summary>
    private bool FillSegment(InfoSegment segment, PillSegmentSetting setting, Activity? top)
    {
        DateTimeOffset now = DateTimeOffset.Now;
        switch (segment.Kind)
        {
            case PillSegmentKind.Clock:
                // Asked every second, but the text only changes once a minute, unless it has seconds.
                string clock = now.ToString(setting.Has("seconds") ? "T" : "t");
                string day = setting.Has("date") ? now.ToString("ddd d") : "";
                if (segment.Refill(clock + "\n" + day))
                {
                    segment.Set(clock, day);
                }

                return true;

            case PillSegmentKind.Weather:
                if (_pillWeather is not { } weather || weather.Key != PillWeatherKey())
                {
                    return false;
                }

                if (segment.Refill(weather.Text + "\n" + weather.Glyph))
                {
                    segment.Set(weather.Text, glyph: setting.Has("icon") ? weather.Glyph : null);
                }

                return true;

            case PillSegmentKind.Battery:
                return FillBattery(segment, setting);

            case PillSegmentKind.Agents:
                return FillAgents(segment, setting, top);

            case PillSegmentKind.Event:
                return FillEvent(segment, setting, now);

            case PillSegmentKind.Deadline:
                if (_deadlines.Next() is not { } next || top?.Id == DeadlineActivities.PillId)
                {
                    return false;
                }

                TimeSpan left = next.Due - now;
                SolidColorBrush tint = ThemeManager.Brush(DeadlineTiming.Color(DeadlineTiming.Urgency(left, DeadlineNear)));
                string chip = DeadlineTiming.Chip(left);
                string tip = $"{next.Title}, {DeadlineTiming.Describe(left)}";
                if (segment.Refill(tip + "\n" + chip + "\n" + tint.Color))
                {
                    segment.Set(setting.Has("title") ? next.Title : "", chip, "", maxText: 140);
                    segment.Secondary.Foreground = tint;
                    segment.Glyph.Foreground = tint;
                    segment.Root.ToolTip = tip;
                }

                return true;

            case PillSegmentKind.Timer:
                if (_countdown.State is Notch.Core.Widgets.CountdownState.Idle || top?.Id == TimerActivityId)
                {
                    return false;
                }

                string time = _countdown.State == Notch.Core.Widgets.CountdownState.Finished ? "Done" : CountdownTimer.Format(_countdown.Remaining);
                string timerDetail = _countdown.State == Notch.Core.Widgets.CountdownState.Paused ? "paused" : TimerTitle;
                SolidColorBrush timerTint = ThemeManager.Brush(TimerColor);
                if (segment.Refill(time + "\n" + timerDetail + "\n" + timerTint.Color))
                {
                    segment.Set(time, setting.Has("name") ? timerDetail : null, TimerGlyph);
                    segment.Text.Foreground = segment.Glyph.Foreground = timerTint;
                }

                return true;

            case PillSegmentKind.Media:
                return FillMedia(segment, setting, top, now);

            case PillSegmentKind.Stats:
                if (_pillStats is not { } stats)
                {
                    return false;
                }

                string cpu = StatsFormat.Percent(stats.CpuUsage);
                string memory = StatsFormat.Percent(stats.MemoryUsage);
                bool showCpu = setting.Has("cpu");
                bool showMemory = setting.Has("memory");
                if (!showCpu && !showMemory)
                {
                    return false;
                }

                if (segment.Refill((showCpu ? cpu : "") + "\n" + (showMemory ? memory : "")))
                {
                    if (showCpu)
                    {
                        segment.Text.Inlines.Add(new Run("CPU ") { Foreground = SecondaryBrush() });
                        segment.Text.Inlines.Add(new Run(cpu));
                    }

                    if (showMemory)
                    {
                        segment.Text.Inlines.Add(new Run(showCpu ? "   RAM " : "RAM ") { Foreground = SecondaryBrush() });
                        segment.Text.Inlines.Add(new Run(memory));
                    }

                    segment.Text.Visibility = Visibility.Visible;
                }

                return true;

            default:
                return false;
        }
    }

    private Brush SecondaryBrush() => (Brush)FindResource("SecondaryTextBrush");

    private static bool FillBattery(InfoSegment segment, PillSegmentSetting setting)
    {
        // Kept up to date by Windows' change events rather than asked three times a second.
        if (PillBattery.Read() is not { } battery || !battery.Present)
        {
            return false;
        }

        int percent = Math.Clamp(battery.Percent, 0, 100);
        bool plugged = battery.Plugged;
        if (setting.Has("low") && !plugged && percent >= 30)
        {
            return false;
        }

        if (!segment.Refill(plugged ? $"{percent}+" : $"{percent}"))
        {
            return true;
        }

        // Segoe's battery glyphs go up in tenths: Battery0..9 at E850, Charging0..9 at E85A, and full at E83F/E83E.
        int tenth = Math.Clamp((int)Math.Round(percent / 10.0), 0, 10);
        char glyph = tenth == 10 ? (plugged ? '' : '') : (char)((plugged ? 0xE85A : 0xE850) + tenth);
        segment.Set($"{percent}%", glyph: setting.Has("icon") ? glyph.ToString() : null);
        if (plugged)
        {
            segment.Glyph.SetResourceReference(TextBlock.ForegroundProperty, "DoneBrush");
        }
        else if (percent <= 15)
        {
            segment.Glyph.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            segment.Text.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        }

        return true;
    }

    private bool FillAgents(InfoSegment segment, PillSegmentSetting setting, Activity? top)
    {
        IReadOnlyList<AgentEntry> all = _agents.Snapshot();
        if (all.Count == 0)
        {
            return false;
        }

        int working = 0, needs = 0, done = 0;
        foreach (AgentEntry agent in all)
        {
            switch (agent.State)
            {
                case AgentState.Working:
                    working++;
                    break;
                case AgentState.NeedsInput:
                    needs++;
                    break;
                case AgentState.Done:
                    done++;
                    break;
            }
        }

        // The pill's own activity already says what one agent is doing; the strip earns its room only with more.
        if (top?.AgentState is not null && working + needs + done <= 1)
        {
            return false;
        }

        if (setting.Has("needs") && needs == 0)
        {
            return false;
        }

        if (!segment.Refill($"{all.Count} {working} {needs} {done}"))
        {
            return true;
        }

        segment.ShowGlyph("");
        if (working + needs + done == 0)
        {
            segment.Text.Inlines.Add(new Run($"{all.Count} open"));
        }
        else
        {
            Add(needs, "AttentionBrush", "needs you");
            Add(working, "WorkingBrush", "working");
            Add(done, "DoneBrush", "done");
        }

        segment.Text.Visibility = Visibility.Visible;
        segment.Root.ToolTip = $"{working} working, {needs} need you, {done} done, {all.Count} in all";
        return true;

        void Add(int count, string brush, string what)
        {
            if (count == 0)
            {
                return;
            }

            if (segment.Text.Inlines.Count > 0)
            {
                segment.Text.Inlines.Add(new Run("  "));
            }

            var dot = new Run("● ") { FontSize = 8, BaselineAlignment = BaselineAlignment.Center };
            dot.SetResourceReference(TextElement.ForegroundProperty, brush);
            segment.Text.Inlines.Add(dot);
            segment.Text.Inlines.Add(new Run(count.ToString()));
            if (needs + working + done == count)
            {
                // Just one state: say which in words, there is room.
                segment.Text.Inlines.Add(new Run(" " + what) { Foreground = SecondaryBrush(), FontWeight = FontWeights.Medium });
            }
        }
    }

    private bool FillEvent(InfoSegment segment, PillSegmentSetting setting, DateTimeOffset now)
    {
        CalendarEntry? next = null;
        foreach (CalendarEntry entry in _calendar.Upcoming)
        {
            // Earliest start wins; a tie keeps the first, as a stable sort would.
            if (entry.End > now && !entry.IsAllDay && entry.Start < now.AddHours(24) && (next is null || entry.Start < next.Start))
            {
                next = entry;
            }
        }

        if (next is null)
        {
            return false;
        }

        TimeSpan until = next.Start - now;
        if (setting.Has("soon") && until > TimeSpan.FromHours(1))
        {
            return false;
        }

        string when = until <= TimeSpan.Zero ? "now"
            : until < TimeSpan.FromHours(1) ? $"in {Math.Max(1, (int)Math.Ceiling(until.TotalMinutes))}m"
            : next.Start.ToString("t");
        bool soon = until <= TimeSpan.FromMinutes(10);
        if (!segment.Refill(next.Title + "\n" + when + (soon ? "\n!" : "")))
        {
            return true;
        }

        segment.Set(setting.Has("title") ? next.Title : "", when, "", maxText: 150);
        if (soon)
        {
            segment.Secondary.SetResourceReference(TextBlock.ForegroundProperty, "AttentionBrush");
        }

        return true;
    }

    private bool FillMedia(InfoSegment segment, PillSegmentSetting setting, Activity? top, DateTimeOffset now)
    {
        if (!_settings.ShowMedia || _media.Current is not { } media || string.IsNullOrWhiteSpace(media.Title))
        {
            return false;
        }

        bool centreIsMedia = top is not null && IsMedia(top);
        bool title = !centreIsMedia && setting.Has("title");
        bool bar = media.HasTimeline && setting.Has("bar");
        bool time = media.HasTimeline && setting.Has("left");
        if (!title && !bar && !time)
        {
            return false;
        }

        double fraction = 0;
        string remaining = "";
        if (media.HasTimeline)
        {
            TimeSpan position = media.PositionAt(now);
            fraction = Math.Clamp(position.TotalSeconds / media.Duration.TotalSeconds, 0, 1);
            TimeSpan left = media.Duration - position;
            remaining = "-" + (left.TotalHours >= 1 ? left.ToString(@"h\:mm\:ss") : left.ToString(@"m\:ss"));
        }

        // The bar moves on its own every tick; it takes no room of its own, so it is no reason to lay the segment out again.
        if (segment.Refill($"{media.IsPlaying}\n{(centreIsMedia ? "" : media.Title)}\n{media.HasTimeline}\n{remaining}"))
        {
            segment.ShowGlyph(media.IsPlaying ? "" : "");
            if (title)
            {
                segment.Text.Text = media.Title;
                segment.Text.MaxWidth = 130;
                segment.Text.Visibility = Visibility.Visible;
            }

            if (bar)
            {
                segment.Bar.Visibility = Visibility.Visible;
            }

            if (time)
            {
                segment.Secondary.Text = remaining;
                segment.Secondary.Visibility = Visibility.Visible;
            }
        }

        if (media.HasTimeline)
        {
            segment.Bar.Value = fraction;
        }

        return true;
    }

    /// <summary>The city and units the pill's weather is for: its own setting, else the first Weather widget's.</summary>
    private (string City, bool Fahrenheit) PillWeatherPlace()
    {
        if (_settings.PillWeatherCity.Trim() is { Length: > 0 } city)
        {
            return (city, _settings.PillWeatherFahrenheit);
        }

        HomeWidget? widget = HomeWidgets.FirstOrDefault(w => w.Kind == WidgetKinds.Weather && w.Option("city").Trim().Length > 0);
        return widget is null ? ("", false) : (widget.Option("city").Trim(), widget.Option("units") == "Fahrenheit");
    }

    private string PillWeatherKey()
    {
        (string city, bool fahrenheit) = PillWeatherPlace();
        return city.Length == 0 ? "" : $"{city.ToLowerInvariant()}|{fahrenheit}";
    }

    private async Task FetchPillWeatherAsync()
    {
        (string city, bool fahrenheit) = PillWeatherPlace();
        if (city.Length == 0 || _pillWeatherFetching)
        {
            _pillWeatherDue = DateTime.UtcNow + PillWeatherRetry;
            return;
        }

        _pillWeatherFetching = true;
        string key = PillWeatherKey();
        try
        {
            (WeatherPlace _, WeatherForecast forecast) = await _weather.FetchAsync(city, fahrenheit);
            WeatherReport report = forecast.Now;
            _pillWeather = (key, $"{Math.Round(report.Temperature)}°", WeatherGlyph(report.Code, report.IsDay));
            _pillWeatherDue = DateTime.UtcNow + PillWeatherEvery;
            TickInfoStrip();
        }
        catch (Exception e) when (e is HttpRequestException or FormatException or TaskCanceledException)
        {
            _pillWeatherDue = DateTime.UtcNow + PillWeatherRetry;
        }
        finally
        {
            _pillWeatherFetching = false;
        }
    }

    /// <summary>Settings changed: the strip is laid out afresh, and a new weather city fetched at once.</summary>
    private void ResetInfoStrip()
    {
        _settings.PillSegments = PillInfo.Normalize(_settings.PillSegments);
        _settings.PillCentre = PillCentre.Normalize(_settings.PillCentre);
        _pillWeatherDue = DateTime.MinValue;
        _infoArrangement = "\0";
        ClearInfoStrip(keepWidth: false);

        // The settings may have changed what a segment shows (the weather city, say); every one is filled afresh.
        foreach (InfoSegment segment in _infoSegments.Values)
        {
            segment.Invalidate();
        }

        // Settings were saved: the Caps Lock HUD may have been switched on or off.
        SyncCapsLockTimer();
    }

    /// <summary>Battery figures for the strip, read once and then kept up to date by Windows' change events.</summary>
    private static class PillBattery
    {
        private static readonly Lock Gate = new();
        private static (bool Present, int Percent, bool Plugged)? _state;
        private static bool _listening;

        /// <summary>The battery as last reported; null when Windows would not say, in which case it is asked again next time.</summary>
        public static (bool Present, int Percent, bool Plugged)? Read()
        {
            lock (Gate)
            {
                if (!_listening)
                {
                    try
                    {
                        PowerManager.BatteryStatusChanged += OnChanged;
                        PowerManager.PowerSupplyStatusChanged += OnChanged;
                        PowerManager.RemainingChargePercentChanged += OnChanged;
                        _listening = true;
                    }
                    catch (Exception)
                    {
                        // Power information is a WinRT call that can fail on unusual machines; then it is asked each time.
                    }
                }

                // Without the events the cached figures could go stale, so they are only trusted while listening.
                if (_state is null || !_listening)
                {
                    _state = Query();
                }

                return _state;
            }
        }

        private static void OnChanged(object? sender, object e)
        {
            lock (Gate)
            {
                _state = Query();
            }
        }

        private static (bool Present, int Percent, bool Plugged)? Query()
        {
            try
            {
                return (
                    PowerManager.BatteryStatus != BatteryStatus.NotPresent,
                    PowerManager.RemainingChargePercent,
                    PowerManager.PowerSupplyStatus != PowerSupplyStatus.NotPresent);
            }
            catch (Exception)
            {
                // Power information is a WinRT call that can fail on unusual machines; the segment just stays away.
                return null;
            }
        }
    }

    /// <summary>One segment: an optional glyph, its main text, a small progress bar and a second, quieter text.</summary>
    private sealed class InfoSegment
    {
        public InfoSegment(PillSegmentKind kind, string key)
        {
            Kind = kind;
            Key = key;
            Glyph = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            Glyph.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            Text = new TextBlock
            {
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Text.SetResourceReference(TextBlock.FontSizeProperty, "PillFontSize");
            Bar = new ProgressBar { Width = 40, Height = 4, Maximum = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            Bar.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            Bar.SetResourceReference(Control.BackgroundProperty, "TrackBrush");
            Secondary = new TextBlock { FontSize = 11, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            foreach (TextBlock text in new[] { Text, Secondary })
            {
                // Named here rather than inherited: a segment is measured before it is in the pill.
                text.SetResourceReference(TextBlock.FontFamilyProperty, "PillFontFamily");
                Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
                TextOptions.SetTextFormattingMode(text, TextFormattingMode.Display);
            }

            Root = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
            Root.Children.Add(Glyph);
            Root.Children.Add(Text);
            Root.Children.Add(Bar);
            Root.Children.Add(Secondary);
            Custom = new Border { MaxHeight = 18, MaxWidth = 220, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
            Root.Children.Add(Custom);
        }

        public PillSegmentKind Kind { get; }

        /// <summary>The kind's name, or for a plugin's segment, "plugin/id".</summary>
        public string Key { get; }

        /// <summary>A plugin's own element, when it draws the segment itself.</summary>
        public Border Custom { get; }

        /// <summary>The plugin segment the element in <see cref="Custom"/> was made for.</summary>
        public object? Source { get; set; }

        public StackPanel Root { get; }

        public TextBlock Glyph { get; }

        public TextBlock Text { get; }

        public ProgressBar Bar { get; }

        public TextBlock Secondary { get; }

        /// <summary>Set when what the segment shows changed since it was last measured.</summary>
        public bool NeedsMeasure { get; set; } = true;

        /// <summary>The width it was last measured at, rounded up to the step.</summary>
        public double Width { get; set; }

        /// <summary>For a plugin's segment: whether the item it was last filled from had anything to show.</summary>
        public bool Shows { get; set; }

        /// <summary>What the segment was last filled from, and under which theme.</summary>
        private object? _filledFrom;
        private int _filledTheme;

        /// <summary>
        /// True when the segment must be filled again because <paramref name="source"/> (text that says what it
        /// shows, or the plugin's item itself) or the theme changed; it is then cleared, ready to be filled. False
        /// when it shows that already, and is left alone.
        /// </summary>
        public bool Refill(object source)
        {
            bool same = source is string text ? _filledFrom is string old && text == old : ReferenceEquals(source, _filledFrom);
            if (same && _filledTheme == ThemeManager.Generation)
            {
                return false;
            }

            _filledFrom = source;
            _filledTheme = ThemeManager.Generation;
            NeedsMeasure = true;
            Reset();
            return true;
        }

        /// <summary>Makes the next <see cref="Refill"/> fill the segment whatever it is given.</summary>
        public void Invalidate() => _filledFrom = null;

        public void Reset()
        {
            Glyph.Text = "";
            Text.Inlines.Clear();
            Text.MaxWidth = double.PositiveInfinity;
            Secondary.Text = "";
            Root.ToolTip = null;
            Glyph.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
            Text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            Secondary.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
            Glyph.Visibility = Text.Visibility = Bar.Visibility = Secondary.Visibility = Custom.Visibility = Visibility.Collapsed;
            Bar.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        }

        /// <summary>Shows a glyph before the text, unless the look writes its segments without (Ultra minimal).</summary>
        public void ShowGlyph(string? glyph)
        {
            bool show = !string.IsNullOrEmpty(glyph) && Application.Current.TryFindResource("PillGlyphs") is not false;
            Glyph.Text = show ? glyph : "";
            Glyph.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        public void Set(string text, string? secondary = null, string? glyph = null, double maxText = double.PositiveInfinity)
        {
            Text.Text = text;
            Text.MaxWidth = maxText;
            Text.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            Secondary.Text = secondary ?? "";
            Secondary.Visibility = string.IsNullOrEmpty(secondary) ? Visibility.Collapsed : Visibility.Visible;
            ShowGlyph(glyph);
            Secondary.Margin = new Thickness(Text.Visibility == Visibility.Visible ? 6 : 0, 0, 0, 0);
        }
    }
}
