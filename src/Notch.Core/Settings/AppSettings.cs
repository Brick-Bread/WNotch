using System.Text.Json;
using System.Text.Json.Serialization;
using Notch.Core.Activities;
using Notch.Core.Hud;
using Notch.Core.Media;

namespace Notch.Core.Settings;

public sealed class AppSettings
{
    private const int MaxRecentFolders = 8;

    /// <summary>As many preset buttons as the timer card has room for.</summary>
    public const int MaxTimerPresets = 6;

    /// <summary>Which display hosts the notch, as an index into the system's display list. Null means the primary display.</summary>
    public int? DisplayIndex { get; set; }

    /// <summary>A notch attached to the screen edge, or a floating island.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<NotchStyle>))]
    public NotchStyle Style { get; set; } = NotchStyle.Notch;

    /// <summary>Top of the screen, or the far left of the taskbar.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<NotchPosition>))]
    public NotchPosition Position { get; set; } = NotchPosition.TopCenter;

    /// <summary>How the open notch's pages are switched between: tabs along the top, a dock, a side rail or pages with dots.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<NotchNavigation>))]
    public NotchNavigation Navigation { get; set; } = NotchNavigation.Automatic;

    /// <summary>Open the notch by hovering over it. When off, it opens on click only.</summary>
    public bool ExpandOnHover { get; set; } = true;

    /// <summary>Open the notch on its Shelf tab when files are dragged onto the pill. When off, files can still be dropped on the open Shelf tab.</summary>
    public bool ShelfOpensOnDrag { get; set; } = true;

    /// <summary>
    /// Keys that open and close the notch from any app, as <see cref="Shell.Hotkey.TryParse"/> reads them.
    /// Empty, or anything it cannot read, means no hotkey. The default has no Win key, whose
    /// combinations Windows keeps taking for itself, and not Ctrl+Alt, which is how AltGr types letters.
    /// </summary>
    public string OpenHotkey { get; set; } = "Alt+Shift+N";

    public bool HideInFullscreen { get; set; } = true;

    /// <summary>
    /// At the top of the screen, be a slim bar that lets clicks through while a window (its tabs, its title bar) is
    /// under the closed notch.
    /// </summary>
    public bool StepAsideForWindows { get; set; } = true;

    /// <summary>Dark or light colours, or whichever Windows is set to for apps.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<NotchTheme>))]
    public NotchTheme Theme { get; set; } = NotchTheme.Dark;

    /// <summary>
    /// A theme offered by a plugin, as "plugin-id/theme-id", used instead of <see cref="Theme"/>
    /// while that plugin is running. Null for none. The choice is kept when the plugin is switched
    /// off and takes effect again when it is back.
    /// </summary>
    public string? PluginTheme { get; set; }

    /// <summary>How the island is drawn over the <see cref="Theme"/> colours. A plugin theme replaces it while one is chosen.</summary>
    [JsonConverter(typeof(NotchLookConverter))]
    public NotchLook Look { get; set; } = NotchLook.Minimal;

    /// <summary>
    /// Blur the desktop behind the island in a glass look (<see cref="NotchLooks.IsGlass"/>). Windows draws the
    /// blur; when it misbehaves on a PC, turning this off leaves the glass clear.
    /// </summary>
    public bool BlurBehindGlass { get; set; } = true;

    /// <summary>
    /// Name of the <see cref="GlowColor"/> preset that tints buttons, bars and the selected tab.
    /// Anything that is not a preset, such as <see cref="NoAccent"/>, leaves them in the look's own colour.
    /// </summary>
    public string AccentColor { get; set; } = NoAccent;

    public const string NoAccent = "None";

    /// <summary>Light up the pill in a colour and rhythm that matches what is happening.</summary>
    public bool GlowEffects { get; set; } = true;

    /// <summary>Glow brightness in percent of the standard, <see cref="GlowOutput.MinPercent"/> to <see cref="GlowOutput.MaxPercent"/>.</summary>
    public int GlowIntensity { get; set; } = GlowOutput.DefaultPercent;

    /// <summary>Show a notice in the pill when a newer release exists. Nothing is installed without the user asking.</summary>
    public bool NotifyOfUpdates { get; set; } = true;

    /// <summary>The release tag the user was last told about, so each release is announced once.</summary>
    public string? LastNotifiedUpdateTag { get; set; }

    public bool ShowMedia { get; set; } = true;

    public bool ShowVolume { get; set; } = true;

    public bool ShowBrightness { get; set; } = true;

    public bool ShowPower { get; set; } = true;

    public bool ShowBluetooth { get; set; } = true;

    public bool ShowCapsLock { get; set; } = true;

    public int PomodoroFocusMinutes { get; set; } = 25;

    public int PomodoroShortBreakMinutes { get; set; } = 5;

    public int PomodoroLongBreakMinutes { get; set; } = 15;

    /// <summary>Pomodoro lengths from the settings, with anything out of range replaced by the classic value.</summary>
    public Widgets.PomodoroDurations PomodoroDurations()
    {
        Widgets.PomodoroDurations classic = Widgets.PomodoroDurations.Classic;
        return new Widgets.PomodoroDurations(
            Minutes(PomodoroFocusMinutes, classic.Focus),
            Minutes(PomodoroShortBreakMinutes, classic.ShortBreak),
            Minutes(PomodoroLongBreakMinutes, classic.LongBreak));

        static TimeSpan Minutes(int value, TimeSpan fallback) =>
            value is >= 1 and <= 600 ? TimeSpan.FromMinutes(value) : fallback;
    }

    /// <summary>The one-click timers on the timer card, in the order shown.</summary>
    public List<Widgets.TimerPreset> TimerPresets { get; set; } =
    [
        new("", 5 * 60),
        new("", 15 * 60),
        new("", 30 * 60),
        new("", 60 * 60),
    ];

    /// <summary>The presets from the settings that can be used: sensible lengths, tidy names, no more than fit.</summary>
    public IReadOnlyList<Widgets.TimerPreset> Timers() => [.. TimerPresets
        .Where(preset => preset is { IsValid: true })
        .Take(MaxTimerPresets)
        .Select(preset =>
        {
            string name = (preset.Name ?? "").Trim();
            return preset with { Name = name.Length > Widgets.TimerPreset.MaxNameLength ? name[..Widgets.TimerPreset.MaxNameLength].TrimEnd() : name };
        })];

    /// <summary>Show the next deadline in the pill: a chip beside whatever it shows, or the deadline itself when it is near.</summary>
    public bool DeadlinesInPill { get; set; } = true;

    /// <summary>How many hours before it is due a deadline takes the pill over, in amber, then red once overdue.</summary>
    public int DeadlineNearHours { get; set; } = 24;

    /// <summary>The pill lights up a day, an hour and a quarter of an hour before a deadline, and when it is due.</summary>
    public bool DeadlineAlerts { get; set; } = true;

    /// <summary>Those alerts play a sound.</summary>
    public bool DeadlineSounds { get; set; } = true;

    /// <summary>Set once the Deadlines widget has been put on Home for someone who had their Home arranged before it existed.</summary>
    public bool DeadlinesWidgetOffered { get; set; }

    /// <summary>The widgets on the Home tab, in order. Rearranged from the notch's own edit mode.</summary>
    public List<Widgets.HomeWidget> HomeWidgets { get; set; } = Widgets.HomeLayout.Default();

    /// <summary>iCalendar (.ics) links shown on the Home tab's calendar card.</summary>
    public List<string> CalendarFeeds { get; set; } = [];

    /// <summary>Ids of the plugins the user has switched on. Installed plugins do not run until listed here.</summary>
    public List<string> EnabledPlugins { get; set; } = [];

    /// <summary>
    /// The buttons that start terminal sessions, one per line as <see cref="Terminal.TerminalPresets"/> reads them,
    /// for example <c>Work Claude = CLAUDE_CONFIG_DIR=C:\work claude</c>.
    /// </summary>
    public List<string> TerminalPresets { get; set; } = [.. Terminal.TerminalProfile.DefaultPresets];

    /// <summary>Folders terminal sessions were started in, most recent first.</summary>
    public List<string> RecentFolders { get; set; } = [];

    /// <summary>Accept requests on the local webhook. Off until the user turns it on.</summary>
    public bool WebhookEnabled { get; set; }

    /// <summary>The port the webhook listens on, on this computer only.</summary>
    public int WebhookPort { get; set; } = Automation.WebhookRequest.DefaultPort;

    /// <summary>The secret every webhook request must carry. Made when the webhook is first switched on.</summary>
    public string? WebhookToken { get; set; }

    /// <summary>Keys that open the command palette, read like <see cref="OpenHotkey"/>. Empty for none.</summary>
    public string PaletteHotkey { get; set; } = "Alt+Shift+P";

    /// <summary>Show agents that were not started from Notch's terminal too (found by looking at running programs).</summary>
    public bool DetectAgents { get; set; } = true;

    /// <summary>Ids of agents (see <see cref="Agents.AgentCatalog"/>) the user does not want shown.</summary>
    public List<string> HiddenAgents { get; set; } = [];

    /// <summary>Show the sessions open in the Claude and ChatGPT desktop apps too (read from the files those apps keep).</summary>
    public bool WatchAppSessions { get; set; } = true;

    /// <summary>
    /// Whether Notch has put its hooks into the agents' own settings files so that agents started
    /// anywhere report what they are doing. Switched on and off from the settings window, which
    /// keeps a backup of every file it changes.
    /// </summary>
    public bool GlobalAgentHooks { get; set; }

    /// <summary>
    /// Show agents' permission prompts and questions in the notch, to answer there. The agent asks in its
    /// own window at the same time, and whichever is answered first counts.
    /// </summary>
    public bool AnswerPromptsInNotch { get; set; } = true;

    /// <summary>How long a prompt stays in the notch unanswered before it is left to the agent's own window.</summary>
    public int PromptWaitSeconds { get; set; } = DefaultPromptWaitSeconds;

    public const int DefaultPromptWaitSeconds = 120;

    /// <summary>Claude stops a hook after ten minutes; a prompt must be given back before that.</summary>
    public const int MaxPromptWaitSeconds = 590;

    /// <summary><see cref="PromptWaitSeconds"/>, kept to what works.</summary>
    public TimeSpan PromptWait() => TimeSpan.FromSeconds(PromptWaitSeconds is >= 10 and <= MaxPromptWaitSeconds ? PromptWaitSeconds : DefaultPromptWaitSeconds);

    /// <summary>
    /// Show how much of Claude's plan limits is used, on the usage widget. Reads the sign-in Claude Code keeps
    /// and asks the address Claude Code itself asks, so it is off until the user turns it on.
    /// </summary>
    public bool ClaudeUsage { get; set; }

    /// <summary>Play a sound when an agent finishes or needs the user. Off until the user turns it on.</summary>
    public bool AgentSounds { get; set; }

    /// <summary>A .wav file to play when an agent finishes; null or empty for the one Notch comes with.</summary>
    public string? DoneSound { get; set; }

    /// <summary>A .wav file to play when an agent needs the user; null or empty for the one Notch comes with.</summary>
    public string? NeedsInputSound { get; set; }

    /// <summary>How loud agent sounds play, in percent.</summary>
    public int SoundVolume { get; set; } = 70;

    /// <summary>Keep a history of what was copied, in the Clipboard tab. Off until the user turns it on.</summary>
    public bool ClipboardHistory { get; set; }

    /// <summary>Show Windows notifications in the pill. Off until the user turns it on.</summary>
    public bool MirrorNotifications { get; set; }

    /// <summary>Names of the apps whose notifications are shown. Empty means all of them.</summary>
    public List<string> MirroredApps { get; set; } = [];

    /// <summary>The open notch's pages: which tabs show and in what order; see <see cref="Shell.NotchPages"/>.</summary>
    public List<Shell.NotchPageSetting> Pages { get; set; } = Shell.NotchPages.Defaults();

    /// <summary>How the notch moves as it opens, closes and changes size.</summary>
    public Animation.MotionStyle Motion { get; set; } = Animation.MotionStyle.Smooth;

    /// <summary>How fast it does, as a percentage of the style's own pace, from <see cref="Animation.MotionTuning.MinSpeed"/> to <see cref="Animation.MotionTuning.MaxSpeed"/>.</summary>
    public int AnimationSpeed { get; set; } = Animation.MotionTuning.DefaultSpeed;

    /// <summary>Show the info strip: segments such as the clock and weather beside the pill's activity, between dividers.</summary>
    public bool PillInfoStrip { get; set; } = true;

    /// <summary>The info strip's segments, in the order they are given room; see <see cref="Shell.PillInfo.Normalize"/>.</summary>
    public List<Shell.PillSegmentSetting> PillSegments { get; set; } = Shell.PillInfo.Defaults();

    /// <summary>What may take the middle of the closed pill, the first of them that has something to show.</summary>
    public List<Shell.PillCentreSetting> PillCentre { get; set; } = Shell.PillCentre.Defaults();

    /// <summary>How the info strip's segments are set out: split by lines, by gaps, or stacked against the left.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<Shell.PillSeparators>))]
    public Shell.PillSeparators PillSeparators { get; set; } = Shell.PillSeparators.Lines;

    /// <summary>How wide the closed pill may grow to fit its segments, in DIPs.</summary>
    public int PillMaxWidth { get; set; } = Shell.PillInfo.DefaultMaxWidth;

    /// <summary>The city for the pill's weather. Empty takes the city of the first Weather widget on Home.</summary>
    public string PillWeatherCity { get; set; } = "";

    /// <summary>The pill's weather in °F rather than °C.</summary>
    public bool PillWeatherFahrenheit { get; set; }

    /// <summary>The activity ids the user has switched off.</summary>
    public IEnumerable<string> SuppressedActivityIds()
    {
        if (!ShowMedia)
        {
            yield return MediaActivityPublisher.ActivityId;
        }

        if (!ShowVolume)
        {
            yield return HudActivities.VolumeId;
            yield return HudActivities.AudioOutputId;
        }

        if (!ShowBrightness)
        {
            yield return HudActivities.BrightnessId;
        }

        if (!ShowPower)
        {
            yield return HudActivities.PowerId;
        }

        if (!ShowBluetooth)
        {
            yield return HudActivities.BluetoothId;
        }

        if (!ShowCapsLock)
        {
            yield return HudActivities.CapsLockId;
        }

        if (!DeadlinesInPill)
        {
            yield return Deadlines.DeadlineActivities.PillId;
        }

        if (!DeadlineAlerts)
        {
            yield return Deadlines.DeadlineActivities.AlertId;
        }
    }

    public void RememberFolder(string folder)
    {
        RecentFolders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        RecentFolders.Insert(0, folder);
        if (RecentFolders.Count > MaxRecentFolders)
        {
            RecentFolders.RemoveRange(MaxRecentFolders, RecentFolders.Count - MaxRecentFolders);
        }
    }
}

/// <summary>Loads and saves <see cref="AppSettings"/> as JSON. A missing or corrupt file yields defaults.</summary>
public sealed class SettingsStore(string filePath)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, TypeInfoResolver = StoreJsonContext.Resolver };

    public string FilePath { get; } = filePath;

    public AppSettings Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings()
                : new AppSettings();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

            // Write to a temporary file first so a crash cannot leave a half-written settings file.
            string temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, Options));
            File.Move(temporary, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience; failing to persist them must not take the app down.
        }
    }
}
