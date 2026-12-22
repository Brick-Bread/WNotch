using Notch.Core.Activities;
using Notch.Core.Hud;
using Notch.Core.Settings;
using Notch.Core.Shell;
using Notch.Core.Widgets;

namespace Notch.Core.Tests;

public class SettingsTests
{
    [Theory]
    [InlineData(NotchTheme.Dark, true, false)]
    [InlineData(NotchTheme.Light, false, true)]
    [InlineData(NotchTheme.System, true, true)]
    [InlineData(NotchTheme.System, false, false)]
    public void Theme_follows_windows_only_when_asked_to(NotchTheme theme, bool systemIsLight, bool expected) =>
        Assert.Equal(expected, NotchThemes.IsLight(theme, systemIsLight));

    [Fact]
    public void Theme_is_saved_by_name()
    {
        WithStore(store =>
        {
            Assert.Equal(NotchTheme.Dark, store.Load().Theme);

            store.Save(new AppSettings { Theme = NotchTheme.System });

            Assert.Contains("\"Theme\": \"System\"", File.ReadAllText(store.FilePath));
            Assert.Equal(NotchTheme.System, store.Load().Theme);
        });
    }

    [Fact]
    public void Settings_are_read_and_written_as_reflection_would()
    {
        WithStore(store =>
        {
            var settings = new AppSettings { DisplayIndex = 1, EnabledPlugins = ["a", "b"], GlowIntensity = 140 };
            settings.TimerPresets = [new TimerPreset("Tea", 180)];
            settings.HomeWidgets[0].SetSize(WidgetSize.Large);
            store.Save(settings);

            var plain = new System.Text.Json.JsonSerializerOptions { WriteIndented = true };
            string text = File.ReadAllText(store.FilePath);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(settings, plain), text);
            Assert.Equal(text, System.Text.Json.JsonSerializer.Serialize(store.Load(), plain));

            // Settings from an older version lack the newer keys, which must take their defaults.
            File.WriteAllText(store.FilePath, "{ \"HomeWidgets\": [{ \"Kind\": \"clock\" }], \"Pages\": [{ \"Key\": \"home\" }] }");
            AppSettings old = store.Load();
            Assert.True(old.Pages[0].Shown);
            Assert.NotEqual("", old.HomeWidgets[0].Id);
            Assert.Equal(new AppSettings().OpenHotkey, old.OpenHotkey);
        });
    }

    [Fact]
    public void Look_defaults_to_minimal_in_its_own_colour_and_is_saved_by_name()
    {
        WithStore(store =>
        {
            AppSettings fresh = store.Load();
            Assert.Equal(NotchLook.Minimal, fresh.Look);
            Assert.Equal(AppSettings.NoAccent, fresh.AccentColor);
            Assert.True(fresh.BlurBehindGlass);

            store.Save(new AppSettings { Look = NotchLook.Techy, BlurBehindGlass = false });

            Assert.Contains("\"Look\": \"Techy\"", File.ReadAllText(store.FilePath));
            AppSettings saved = store.Load();
            Assert.Equal(NotchLook.Techy, saved.Look);
            Assert.False(saved.BlurBehindGlass);
        });
    }

    [Theory]
    [InlineData(NotchLook.Minimal, false, "MinimalDark")]
    [InlineData(NotchLook.Glassy, false, "GlassyDark")]
    [InlineData(NotchLook.Playful, true, "PlayfulLight")]
    [InlineData(NotchLook.Techy, true, "TechyLight")]
    [InlineData((NotchLook)42, false, "MinimalDark")]
    public void Each_look_has_a_dictionary_per_theme(NotchLook look, bool light, string expected) =>
        Assert.Equal(expected, NotchLooks.DictionaryName(look, light));

    [Theory]
    [InlineData(NotchLook.Minimal, false)]
    [InlineData(NotchLook.Glassy, true)]
    [InlineData(NotchLook.Playful, false)]
    [InlineData(NotchLook.Techy, false)]
    public void Only_the_see_through_look_is_glass(NotchLook look, bool expected) =>
        Assert.Equal(expected, NotchLooks.IsGlass(look));

    [Fact]
    public void Style_and_position_default_to_a_notch_at_the_top_and_are_saved_by_name()
    {
        WithStore(store =>
        {
            AppSettings fresh = store.Load();
            Assert.Equal((NotchStyle.Notch, NotchPosition.TopCenter), (fresh.Style, fresh.Position));

            store.Save(new AppSettings { Style = NotchStyle.Island, Position = NotchPosition.TaskbarLeft });

            string json = File.ReadAllText(store.FilePath);
            Assert.Contains("\"Style\": \"Island\"", json);
            Assert.Contains("\"Position\": \"TaskbarLeft\"", json);
            Assert.Equal(NotchPosition.TaskbarLeft, store.Load().Position);
        });
    }

    [Theory]
    [InlineData(NotchNavigation.Automatic, false, NotchNavigation.Top)]
    [InlineData(NotchNavigation.Automatic, true, NotchNavigation.Dock)]
    [InlineData(NotchNavigation.Rail, true, NotchNavigation.Rail)]
    [InlineData(NotchNavigation.Top, true, NotchNavigation.Top)]
    [InlineData((NotchNavigation)42, false, NotchNavigation.Top)]
    public void Navigation_left_to_notch_follows_its_place(NotchNavigation chosen, bool atBottom, NotchNavigation expected) =>
        Assert.Equal(expected, NotchNavigations.Resolve(chosen, atBottom));

    [Fact]
    public void Navigation_is_automatic_until_chosen_and_saved_by_name() => WithStore(store =>
    {
        Assert.Equal(NotchNavigation.Automatic, store.Load().Navigation);
        store.Save(new AppSettings { Navigation = NotchNavigation.Pages });
        Assert.Contains("\"Navigation\": \"Pages\"", File.ReadAllText(store.FilePath));
        Assert.Equal(NotchNavigation.Pages, store.Load().Navigation);
    });

    [Fact]
    public void Accent_defaults_to_the_styles_own()
    {
        Assert.Null(GlowColor.FromName(new AppSettings().AccentColor));
        Assert.Null(GlowColor.FromName(AppSettings.NoAccent));
    }

    [Fact]
    public void Timer_presets_default_to_the_classic_four_and_round_trip()
    {
        WithStore(store =>
        {
            Assert.Equal(["5m", "15m", "30m", "1h"], store.Load().Timers().Select(preset => preset.Label));

            store.Save(new AppSettings { TimerPresets = [new("Tea", 180)] });

            Assert.Equal([new TimerPreset("Tea", 180)], store.Load().Timers());
            Assert.DoesNotContain("Label", File.ReadAllText(store.FilePath));
        });
    }

    [Fact]
    public void Timer_presets_from_a_hand_edited_file_are_tidied()
    {
        var settings = new AppSettings
        {
            TimerPresets =
            [
                new("  Stretch  ", 120),
                new("Never", 0),
                new("Far too long a name", 60),
                new("", 100_000),
                .. Enumerable.Range(1, 10).Select(i => new TimerPreset("", i * 60)),
            ],
        };

        IReadOnlyList<TimerPreset> timers = settings.Timers();

        Assert.Equal(AppSettings.MaxTimerPresets, timers.Count);
        Assert.Equal(new TimerPreset("Stretch", 120), timers[0]);
        Assert.Equal("Far too lo", timers[1].Name);
        Assert.All(timers, preset => Assert.True(preset.IsValid));
    }

    [Fact]
    public void Shelf_and_hotkey_settings_have_working_defaults_and_round_trip()
    {
        WithStore(store =>
        {
            AppSettings fresh = store.Load();
            Assert.True(fresh.ShelfOpensOnDrag);
            Assert.True(Hotkey.TryParse(fresh.OpenHotkey, out _));

            store.Save(new AppSettings { ShelfOpensOnDrag = false, OpenHotkey = "" });

            AppSettings saved = store.Load();
            Assert.False(saved.ShelfOpensOnDrag);
            Assert.Equal("", saved.OpenHotkey);
        });
    }

    [Fact]
    public void Switching_a_hud_off_suppresses_its_activity()
    {
        Assert.Empty(new AppSettings().SuppressedActivityIds());

        Assert.Equal(
            [HudActivities.BluetoothId, HudActivities.CapsLockId],
            new AppSettings { ShowBluetooth = false, ShowCapsLock = false }.SuppressedActivityIds());
    }

    private static void WithStore(Action<SettingsStore> test)
    {
        string file = Path.Combine(Path.GetTempPath(), $"notch-test-{Guid.NewGuid():N}", "settings.json");
        try
        {
            test(new SettingsStore(file));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }

    [Theory]
    [InlineData("Frosted", NotchLook.Glassy)]
    [InlineData("Glassy", NotchLook.Glassy)]
    [InlineData("Paper", NotchLook.Playful)]
    [InlineData("Classic", NotchLook.Minimal)]
    [InlineData("Hairline", NotchLook.Minimal)]
    [InlineData("techy", NotchLook.Techy)]
    [InlineData("Nonsense", NotchLook.Minimal)]
    public void Looks_saved_under_old_names_still_load(string saved, NotchLook expected)
    {
        string path = Path.Combine(Path.GetTempPath(), $"notch-look-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, $$"""{ "Look": "{{saved}}" }""");
        try
        {
            var store = new SettingsStore(path);
            AppSettings settings = store.Load();
            Assert.Equal(expected, settings.Look);
            store.Save(settings);
            Assert.Contains($"\"{expected}\"", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
