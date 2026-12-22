using Notch.Core.Settings;
using Notch.Core.Shell;

namespace Notch.Core.Tests;

public class PillInfoTests
{
    [Fact]
    public void Defaults_switch_on_clock_weather_agents_battery_and_plugin_segments()
    {
        Assert.Equal(
            [PillSegmentKind.Clock, PillSegmentKind.Weather, PillSegmentKind.Agents, PillSegmentKind.Battery, PillSegmentKind.Plugins],
            PillInfo.Defaults().Where(s => s.Enabled).Select(s => s.Kind));
        Assert.Equal(Enum.GetValues<PillSegmentKind>().Length, PillInfo.Defaults().Count);
    }

    [Fact]
    public void Normalize_keeps_order_drops_repeats_and_appends_missing_kinds_switched_off()
    {
        List<PillSegmentSetting> result = PillInfo.Normalize(
        [
            new() { Kind = PillSegmentKind.Stats, Enabled = true },
            new() { Kind = (PillSegmentKind)99, Enabled = true },
            new() { Kind = PillSegmentKind.Clock, Enabled = false },
            new() { Kind = PillSegmentKind.Stats, Enabled = false },
        ]);

        Assert.Equal(PillSegmentKind.Stats, result[0].Kind);
        Assert.True(result[0].Enabled);
        Assert.Equal(PillSegmentKind.Clock, result[1].Kind);
        Assert.Equal(Enum.GetValues<PillSegmentKind>().Length, result.Count);
        Assert.All(result.Skip(2), s => Assert.False(s.Enabled));
        Assert.All(result, s => Assert.NotNull(s.Side));
    }

    [Fact]
    public void Segments_saved_without_a_side_stay_where_they_were_drawn()
    {
        List<PillSegmentSetting> result = PillInfo.Normalize(
        [
            new() { Kind = PillSegmentKind.Battery, Enabled = true },
            new() { Kind = PillSegmentKind.Media },
            new() { Kind = PillSegmentKind.Stats, Enabled = true },
            new() { Kind = PillSegmentKind.Clock, Enabled = true },
        ]);

        Assert.Equal(
            [PillSide.Left, PillSide.Left, PillSide.Right],
            result.Where(s => s.Enabled).Select(s => s.Side!.Value));
        Assert.Equal(PillSide.Right, PillInfo.Normalize([new() { Kind = PillSegmentKind.Clock, Enabled = true, Side = PillSide.Right }])[0].Side);
    }

    [Fact]
    public void Options_are_as_they_come_until_changed_and_survive_saving()
    {
        var clock = new PillSegmentSetting { Kind = PillSegmentKind.Clock, Enabled = true };
        Assert.True(clock.Has("date"));
        Assert.False(clock.Has("seconds"));
        clock.Options["seconds"] = true;
        clock.Options["date"] = false;

        string path = Path.Combine(Path.GetTempPath(), $"notch-pill-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(path);
            var settings = new AppSettings { PillSegments = PillInfo.Normalize([clock]) };
            settings.PillCentre.Reverse();
            store.Save(settings);
            AppSettings loaded = store.Load();
            Assert.True(loaded.PillSegments[0].Has("seconds"));
            Assert.False(loaded.PillSegments[0].Has("date"));
            Assert.Equal(PillCentreKind.Other, loaded.PillCentre[0].Kind);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Fit_gives_room_to_the_ends_first()
    {
        PillLayout layout = PillInfo.Fit([50, 50, 50, 50], [false, false, true, true], centre: 100, divider: 10, sides: 0, maxWidth: 220);

        Assert.Equal([0], layout.Left);
        Assert.Equal([3], layout.Right);
    }

    [Fact]
    public void Normalize_of_nothing_lists_every_kind()
    {
        Assert.Equal(Enum.GetValues<PillSegmentKind>().Length, PillInfo.Normalize(null).Count);
    }

    [Fact]
    public void Fit_without_an_activity_puts_everything_on_one_side()
    {
        PillLayout layout = PillInfo.Fit([50, 40, 30], [false, false, true], centre: 0, divider: 21, sides: 28, maxWidth: 900);

        Assert.Equal([0, 1, 2], layout.Left);
        Assert.Empty(layout.Right);
        Assert.Equal(28 + 50 + 40 + 30 + (2 * 21), layout.Width);
    }

    [Fact]
    public void Fit_with_an_activity_splits_in_order_around_it()
    {
        PillLayout layout = PillInfo.Fit([50, 40, 30], [false, false, true], centre: 300, divider: 21, sides: 28, maxWidth: 900);

        Assert.Equal([0, 1], layout.Left);
        Assert.Equal([2], layout.Right);
        Assert.Equal(28 + 300 + 50 + 40 + 30 + (3 * 21), layout.Width);
    }

    [Fact]
    public void Fit_stacked_keeps_every_segment_before_the_activity()
    {
        PillLayout layout = PillInfo.Fit([50, 40, 30], [false, false, true], centre: 300, divider: 12, sides: 0, maxWidth: 900, split: false);

        Assert.Equal([0, 1, 2], layout.Left);
        Assert.Empty(layout.Right);
        Assert.Equal(300 + 50 + 40 + 30 + (3 * 12), layout.Width);
    }

    [Fact]
    public void Fit_drops_what_does_not_fit_but_keeps_narrower_later_segments()
    {
        PillLayout layout = PillInfo.Fit([100, 400, 60], [false, false, true], centre: 300, divider: 20, sides: 20, maxWidth: 520);

        Assert.Equal([0], layout.Left);
        Assert.Equal([2], layout.Right);
        Assert.True(layout.Width <= 520);
    }

    [Fact]
    public void Old_settings_files_get_the_info_strip_on_with_defaults()
    {
        string path = Path.Combine(Path.GetTempPath(), $"notch-pill-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{ \"ShowMedia\": true }");
        try
        {
            AppSettings settings = new SettingsStore(path).Load();
            Assert.True(settings.PillInfoStrip);
            Assert.Equal(PillInfo.DefaultMaxWidth, settings.PillMaxWidth);
            Assert.Contains(settings.PillSegments, s => s is { Kind: PillSegmentKind.Clock, Enabled: true });
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class MotionSpeedTests
{
    [Fact]
    public void Faster_answers_sooner_and_keeps_the_feel()
    {
        var normal = Notch.Core.Animation.MotionTuning.For(Notch.Core.Animation.MotionStyle.Bouncy);
        var fast = normal.AtSpeed(200);

        Assert.Equal(normal.GrowWidth.Response / 2, fast.GrowWidth.Response, precision: 6);
        Assert.Equal(normal.GrowWidth.Damping, fast.GrowWidth.Damping);
        Assert.Equal(normal.FadeScale / 2, fast.FadeScale, precision: 6);
        Assert.Equal(normal, normal.AtSpeed(100));
    }

    [Fact]
    public void Speeds_out_of_range_are_pulled_in()
    {
        var normal = Notch.Core.Animation.MotionTuning.For(Notch.Core.Animation.MotionStyle.Smooth);
        Assert.Equal(normal.AtSpeed(250), normal.AtSpeed(9000));
        Assert.Equal(normal.AtSpeed(50), normal.AtSpeed(1));
    }
}
