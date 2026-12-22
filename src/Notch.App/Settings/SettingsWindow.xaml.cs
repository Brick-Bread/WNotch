using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Notch.App.Agents;
using Notch.App.Plugins;
using Notch.App.Shell;
using Notch.Core.Activities;
using Notch.Core.Agents;
using Notch.Core.Automation;
using Notch.Core.Plugins;
using Notch.Core.Plugins.Checks;
using Notch.Core.Settings;
using Notch.Core.Shell;
using Notch.Core.Widgets;
using Notch.Platform.Display;
using Notch.Platform.Startup;

namespace Notch.App.Settings;

/// <summary>Edits <see cref="AppSettings"/> in place. <see cref="Window.DialogResult"/> is not used; listen to <see cref="Saved"/>.</summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly PluginManager _plugins;
    private readonly PluginInstaller _installer;
    private readonly PluginInstallFlow _installFlow;
    private string? _webhookToken;
    private readonly Func<Func<bool>, Task<string>> _forceNotchUpdate;
    private readonly Func<bool> _hasOpenTerminals;
    private readonly Action _restart;
    /// <summary>
    /// Plugin updates found, kept while the app runs: Settings does not ask GitHub every time it opens, so the ones a
    /// recent check found still show beside their plugins. Only touched on the UI thread.
    /// </summary>
    private static readonly Dictionary<string, PluginUpdate> _pluginUpdates = [];
    private readonly Dictionary<string, OptionEditors> _options = [];
    private bool _checkingUpdates;
    private NotchTheme _shownTheme;
    private string? _shownPluginTheme;
    private string? _chosenPluginTheme;
    private bool _listingThemes;

    /// <param name="forceNotchUpdate">Updates Notch now, whatever the automatic-update setting says; given a question to ask before restarting. Returns what to tell the user.</param>
    /// <param name="hasOpenTerminals">Whether restarting would close terminal sessions.</param>
    /// <param name="restart">Restarts Notch, so plugins run their new versions.</param>
    public SettingsWindow(
        AppSettings settings,
        SettingsStore store,
        PluginManager plugins,
        PluginInstaller installer,
        PluginInstallFlow installFlow,
        Func<Func<bool>, Task<string>> forceNotchUpdate,
        Func<bool> hasOpenTerminals,
        Action restart,
        Action clearClipboard)
    {
        InitializeComponent();
        _settings = settings;
        _store = store;
        _plugins = plugins;
        _installer = installer;
        _installFlow = installFlow;
        _forceNotchUpdate = forceNotchUpdate;
        _hasOpenTerminals = hasOpenTerminals;
        _restart = restart;
        MaxHeight = SystemParameters.WorkArea.Height;
        InitializeSections();

        // The theme can also change from the tray menu while this window is open.
        _chosenPluginTheme = settings.PluginTheme;
        PluginTheme.SelectionChanged += (_, _) =>
        {
            if (!_listingThemes)
            {
                _chosenPluginTheme = (PluginTheme.SelectedItem as ComboBoxItem)?.Tag as string;
            }
        };
        ShowTheme();
        ThemeManager.Changed += OnThemeChanged;
        Closed += (_, _) =>
        {
            ThemeManager.Changed -= OnThemeChanged;
            ThemeManager.EndPreview();
        };
        _installFlow.EnabledChanged += OnPluginSwitchedElsewhere;
        Closed += (_, _) => _installFlow.EnabledChanged -= OnPluginSwitchedElsewhere;

        Position.SelectedIndex = (int)settings.Position;
        Navigation.SelectedValue = settings.Navigation.ToString();
        IslandStyle.SelectedIndex = (int)settings.Style;
        ShowLooks(settings.Look);
        BlurBehindGlass.IsChecked = settings.BlurBehindGlass;
        ListAccents(settings.AccentColor);
        StartWithWindows.IsChecked = StartupRegistration.IsEnabled;
        ExpandOnHover.IsChecked = settings.ExpandOnHover;
        ShelfOpensOnDrag.IsChecked = settings.ShelfOpensOnDrag;
        OpenHotkey.Text = settings.OpenHotkey;
        PaletteHotkey.Text = settings.PaletteHotkey;
        StepAsideForWindows.IsChecked = settings.StepAsideForWindows;
        HideInFullscreen.IsChecked = settings.HideInFullscreen;
        NotifyOfUpdates.IsChecked = settings.NotifyOfUpdates;
        GlowEffects.IsChecked = settings.GlowEffects;
        GlowIntensity.Minimum = GlowOutput.MinPercent;
        GlowIntensity.Maximum = GlowOutput.MaxPercent;
        GlowIntensity.ValueChanged += (_, _) => GlowIntensityText.Text = $"{GlowIntensity.Value:0}%";
        GlowIntensity.Value = Math.Clamp(settings.GlowIntensity, GlowOutput.MinPercent, GlowOutput.MaxPercent);
        TerminalPresets.Text = string.Join(Environment.NewLine, Notch.Core.Terminal.TerminalPresets.FromLines(settings.TerminalPresets).Select(Notch.Core.Terminal.TerminalPresets.ToLine));
        TimerPresets.Text = string.Join(Environment.NewLine, settings.Timers().Select(preset => preset.ToLine()));
        PomodoroFocus.Text = settings.PomodoroFocusMinutes.ToString();
        PomodoroShortBreak.Text = settings.PomodoroShortBreakMinutes.ToString();
        PomodoroLongBreak.Text = settings.PomodoroLongBreakMinutes.ToString();
        ShowMedia.IsChecked = settings.ShowMedia;
        ShowVolume.IsChecked = settings.ShowVolume;
        ShowBrightness.IsChecked = settings.ShowBrightness;
        ShowPower.IsChecked = settings.ShowPower;
        ShowBluetooth.IsChecked = settings.ShowBluetooth;
        ShowCapsLock.IsChecked = settings.ShowCapsLock;
        Motion.SelectedIndex = (int)settings.Motion;
        AnimationSpeed.Minimum = Notch.Core.Animation.MotionTuning.MinSpeed;
        AnimationSpeed.Maximum = Notch.Core.Animation.MotionTuning.MaxSpeed;
        AnimationSpeed.ValueChanged += (_, _) => AnimationSpeedText.Text = $"{AnimationSpeed.Value:0}%";
        AnimationSpeed.Value = Math.Clamp(settings.AnimationSpeed, Notch.Core.Animation.MotionTuning.MinSpeed, Notch.Core.Animation.MotionTuning.MaxSpeed);
        _pages = Notch.Core.Shell.NotchPages.Normalize(settings.Pages);
        ShowPages();
        PillInfoStrip.IsChecked = settings.PillInfoStrip;
        PillSeparators.SelectedIndex = (int)settings.PillSeparators;
        _pillSegments = Notch.Core.Shell.PillInfo.Normalize(settings.PillSegments);
        _pillCentre = Notch.Core.Shell.PillCentre.Normalize(settings.PillCentre);
        InitializePillEditor();
        PillMaxWidth.Minimum = Notch.Core.Shell.PillInfo.MinMaxWidth;
        PillMaxWidth.Maximum = Notch.Core.Shell.PillInfo.MaxMaxWidth;
        PillMaxWidth.ValueChanged += (_, _) => PillMaxWidthText.Text = $"{PillMaxWidth.Value:0} px";
        PillMaxWidth.Value = Notch.Core.Shell.PillInfo.ClampMaxWidth(settings.PillMaxWidth);
        PillWeatherCity.Text = settings.PillWeatherCity;
        PillWeatherFahrenheit.IsChecked = settings.PillWeatherFahrenheit;
        CalendarFeeds.Text = string.Join(Environment.NewLine, settings.CalendarFeeds);
        DeadlinesInPill.IsChecked = settings.DeadlinesInPill;
        DeadlineNearHours.Text = settings.DeadlineNearHours.ToString();
        DeadlineAlerts.IsChecked = settings.DeadlineAlerts;
        DeadlineSounds.IsChecked = settings.DeadlineSounds;

        // First entry follows whichever display Windows treats as primary.
        IReadOnlyList<DisplayInfo> displays = Displays.GetAll();
        Display.Items.Add("Primary display");
        for (int i = 0; i < displays.Count; i++)
        {
            DisplayInfo display = displays[i];
            Display.Items.Add($"Display {i + 1} ({display.Bounds.Width} × {display.Bounds.Height}{(display.IsPrimary ? ", primary" : "")})");
        }

        Display.SelectedIndex = settings.DisplayIndex is { } index && index < displays.Count ? index + 1 : 0;

        Version? version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version is null ? "" : $"Version {version.ToString(3)}";
        SidebarVersion.Text = version is null ? "" : version.ToString(3);

        ListPlugins([.. settings.EnabledPlugins]);
        InstallPlugin.Click += (_, _) => OnInstallPlugin();
        PluginSource.KeyDown += (_, e) =>
        {
            // Enter in this box installs; without this it would press Save and close the window.
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                OnInstallPlugin();
            }
        };
        OpenPluginsFolder.Click += (_, _) => OnOpenPluginsFolder();
        CheckPluginUpdates.Click += (_, _) => _ = CheckPluginUpdatesAsync(userInitiated: true);
        UpdateNotch.Click += (_, _) => OnUpdateNotch();
        BrowsePlugins.Click += (_, _) => OnBrowsePlugins();
        StopPlugins.Click += (_, _) => OnStopPlugins();

        MirrorNotifications.IsChecked = settings.MirrorNotifications;
        MirroredApps.Text = string.Join(Environment.NewLine, settings.MirroredApps);
        ClipboardHistory.IsChecked = settings.ClipboardHistory;
        ClearClipboard.Click += (_, _) =>
        {
            clearClipboard();
            ClearClipboard.Content = "Cleared";
        };

        DetectAgents.IsChecked = settings.DetectAgents;
        WatchAppSessions.IsChecked = settings.WatchAppSessions;
        foreach (AgentDefinition agent in AgentCatalog.All)
        {
            AgentToggles.Children.Add(new CheckBox
            {
                Content = agent.DisplayName,
                Tag = agent.Id,
                IsChecked = !settings.HiddenAgents.Contains(agent.Id),
            });
        }

        // What the files say now, not what the setting remembers: the user may have edited them.
        GlobalAgentHooks.IsChecked = AgentHookFiles.IsInstalled();

        AnswerPromptsInNotch.IsChecked = settings.AnswerPromptsInNotch;
        PromptWaitSeconds.Text = ((int)settings.PromptWait().TotalSeconds).ToString();
        ClaudeUsage.IsChecked = settings.ClaudeUsage;
        AgentSounds.IsChecked = settings.AgentSounds;
        DoneSound.Text = settings.DoneSound ?? "";
        NeedsInputSound.Text = settings.NeedsInputSound ?? "";
        SoundVolume.ValueChanged += (_, _) => SoundVolumeText.Text = $"{SoundVolume.Value:0}%";
        SoundVolume.Value = Math.Clamp(settings.SoundVolume, 0, 100);
        ChooseDoneSound.Click += (_, _) => ChooseSound(DoneSound);
        ChooseNeedsInputSound.Click += (_, _) => ChooseSound(NeedsInputSound);
        PlayDoneSound.Click += (_, _) => AgentSoundPlayer.Play(AgentChime.Done, DoneSound.Text.Trim(), (int)SoundVolume.Value);
        PlayNeedsInputSound.Click += (_, _) => AgentSoundPlayer.Play(AgentChime.NeedsInput, NeedsInputSound.Text.Trim(), (int)SoundVolume.Value);

        _webhookToken = settings.WebhookToken;
        WebhookEnabled.IsChecked = settings.WebhookEnabled;
        WebhookPort.Text = settings.WebhookPort.ToString();
        ShowWebhookToken();
        WebhookPort.TextChanged += (_, _) => ShowWebhookToken();
        CopyWebhookToken.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_webhookToken))
            {
                try
                {
                    Clipboard.SetText(_webhookToken);
                }
                catch (System.Runtime.InteropServices.COMException)
                {
                    // Another program has the clipboard open; the user can try again.
                }
            }
        };
        NewWebhookToken.Click += (_, _) =>
        {
            _webhookToken = WebhookRequest.NewToken();
            ShowWebhookToken();
        };
        WebhookEnabled.Checked += (_, _) =>
        {
            _webhookToken ??= WebhookRequest.NewToken();
            ShowWebhookToken();
        };

        // Quietly, so an update shows up beside its plugin without the user asking.
        // Opening Settings looks for plugin updates now and then, not every time: GitHub limits how often a PC asks.
        if (DateTime.UtcNow - _lastAutomaticPluginCheck > AutomaticPluginCheckEvery)
        {
            _lastAutomaticPluginCheck = DateTime.UtcNow;
            _ = CheckPluginUpdatesAsync(userInitiated: false);
        }

        Save.Click += (_, _) => OnSave();
        Cancel.Click += (_, _) => Close();
    }

    /// <summary>Raised after the settings object was updated and written to disk.</summary>
    public event EventHandler? Saved;

    /// <summary>Lists the plugins again, e.g. after one was installed from a link while this window was open. Ticks are kept.</summary>
    public void ShowAllPluginsOff() => ListPlugins([]);

    /// <summary>The kill switch: ends every plugin at once and leaves them all switched off.</summary>
    private void OnStopPlugins()
    {
        IReadOnlyList<string> stopped = _plugins.KillAll("stopped by the user in Settings");
        _settings.EnabledPlugins = [];
        _store.Save(_settings);
        ListPlugins([]);
        ShowPluginUpdateStatus(stopped.Count == 0
            ? "No plugin was running. All plugins are switched off."
            : $"Stopped {stopped.Count} plugin{(stopped.Count == 1 ? "" : "s")} and switched all plugins off. Tick the ones you want and save to use them again.");
    }

    /// <summary>Asks about a plugin that is being switched on, unless the user already approved these exact files.</summary>
    private bool ApprovePlugin(string pluginId)
    {
        PluginReview? review = _plugins.Review(pluginId);
        if (review is null || review.Approved)
        {
            return true;
        }

        if (!PluginReviewPrompt.Ask(this, review, "Switch on"))
        {
            return false;
        }

        return _plugins.Approve(pluginId);
    }

    public void RefreshPlugins()
    {
        HashSet<string> ticked = TickedPlugins();
        ticked.UnionWith(_settings.EnabledPlugins);
        ListPlugins(ticked);
    }

    private void ShowWebhookToken()
    {
        WebhookToken.Text = _webhookToken ?? "(made when you switch the webhook on)";
        WebhookExample.Text = $"curl -H \"Authorization: Bearer <token>\" -d \"{{\\\"id\\\":\\\"build\\\",\\\"title\\\":\\\"Build done\\\"}}\" http://127.0.0.1:{WebhookPort.Text.Trim()}/v1/activity";
    }

    private async void OnBrowsePlugins()
    {
        BrowsePlugins.IsEnabled = false;
        try
        {
            PluginRegistry registry = await _installFlow.GetRegistryAsync(forceReload: true);
            new PluginBrowserWindow(registry, _installFlow, _plugins) { Owner = this }.ShowDialog();
        }
        catch (PluginLoadException e)
        {
            MessageBox.Show(this, e.Message, "Notch", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            BrowsePlugins.IsEnabled = true;
        }
    }

    private void OnThemeChanged()
    {
        // Plugins start after this window may have opened, so the list of their themes can change under it.
        if (_settings.Theme != _shownTheme || _settings.PluginTheme != _shownPluginTheme)
        {
            _chosenPluginTheme = _settings.PluginTheme;
            ShowTheme();
        }
        else
        {
            ListPluginThemes();
        }
    }

    /// <summary>Shows the saved theme in the list and puts this window in it.</summary>
    private void ShowTheme()
    {
        _shownTheme = _settings.Theme;
        _shownPluginTheme = _settings.PluginTheme;
        Theme.SelectedIndex = (int)_shownTheme;
        ListPluginThemes();
    }

    /// <summary>Saves a picture of every section as settings-&lt;section&gt;.png (<c>--screenshots= --with-settings</c>).</summary>
    internal async Task SavePicturesAsync(string folder)
    {
        foreach (RadioButton section in Sections.Children.OfType<RadioButton>())
        {
            section.IsChecked = true;
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            await Task.Delay(300);
            UpdateLayout();
            string name = ((string)section.Content).ToLowerInvariant();
            SavePicture(Path.Combine(folder, $"settings-{name}.png"));

            // The rest of a page longer than the window, as far as one more picture shows it.
            if (PageScroller.ScrollableHeight > 0)
            {
                PageScroller.ScrollToBottom();
                await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                UpdateLayout();
                SavePicture(Path.Combine(folder, $"settings-{name}-more.png"));
            }
        }

        void SavePicture(string path)
        {
            var root = (FrameworkElement)Content;
            var picture = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)(root.ActualWidth * 1.5), (int)(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            var backing = new DrawingVisual();
            using (DrawingContext context = backing.RenderOpen())
            {
                context.DrawRectangle(Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            }

            picture.Render(backing);
            picture.Render(root);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
            using FileStream file = File.Create(path);
            png.Save(file);
        }

        Close();
    }

    /// <summary>
    /// The sidebar shows one section at a time; the title bar names it. The window's own title bar is drawn here,
    /// so minimise and close are too.
    /// </summary>
    private void InitializeSections()
    {
        foreach (RadioButton section in Sections.Children.OfType<RadioButton>())
        {
            section.Checked += (_, _) =>
            {
                string name = (string)section.Content;
                SectionTitle.Text = name;
                foreach (FrameworkElement page in Pages.Children.OfType<FrameworkElement>())
                {
                    page.Visibility = (string)page.Tag == name ? Visibility.Visible : Visibility.Collapsed;
                }

                PageScroller.ScrollToTop();
            };
        }

        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        CloseButton.Click += (_, _) => Close();
    }

    /// <summary>Lists the themes running plugins offer, keeping the choice even when its plugin is not running right now.</summary>
    private void ListPluginThemes()
    {
        _listingThemes = true;
        try
        {
            PluginTheme.Items.Clear();
            PluginTheme.Items.Add(new ComboBoxItem { Content = "None" });
            ComboBoxItem? chosen = null;
            IReadOnlyList<PluginInfo> plugins = _plugins.Plugins;
            foreach (PluginThemeEntry theme in _plugins.Themes.Snapshot())
            {
                string plugin = plugins.FirstOrDefault(p => p.Id == theme.PluginId)?.Name ?? theme.PluginId;
                var item = new ComboBoxItem { Content = $"{theme.Name} ({plugin})", Tag = theme.Key, ToolTip = theme.Description };
                PluginTheme.Items.Add(item);
                if (theme.Key == _chosenPluginTheme)
                {
                    chosen = item;
                }
            }

            if (chosen is null && _chosenPluginTheme is not null)
            {
                chosen = new ComboBoxItem { Content = $"{_chosenPluginTheme} (its plugin is not running)", Tag = _chosenPluginTheme };
                PluginTheme.Items.Add(chosen);
            }

            PluginTheme.SelectedItem = chosen ?? PluginTheme.Items[0];
        }
        finally
        {
            _listingThemes = false;
        }

        PluginThemeProblem.Text = ThemeManager.Problem;
        PluginThemeProblem.Visibility = ThemeManager.Problem is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <param name="chosen">Name of the accent to show as picked; an unknown name picks the style's own.</param>
    private void ListAccents(string chosen)
    {
        var style = (Style)AccentSwatches.FindResource("Swatch");
        bool known = GlowColor.FromName(chosen) is not null;

        foreach ((string name, GlowColor color) in GlowColor.Named)
        {
            AccentSwatches.Children.Add(new RadioButton
            {
                Style = style,
                Tag = name,
                ToolTip = name,
                Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B)),
                IsChecked = string.Equals(name, chosen, StringComparison.OrdinalIgnoreCase),
            });
        }

        // The last swatch leaves the accent to the style, and is drawn in the one it has.
        _ownAccent = new RadioButton { Style = style, Tag = AppSettings.NoAccent, ToolTip = "The style's own colour", IsChecked = !known };
        AccentSwatches.Children.Add(_ownAccent);
        ShowOwnAccent();
    }

    /// <summary>Lets the user pick a .wav file for an agent sound and puts its path in <paramref name="box"/>.</summary>
    private void ChooseSound(TextBox box)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a sound",
            Filter = "Sounds (*.wav)|*.wav",
            FileName = box.Text.Trim(),
        };

        if (dialog.ShowDialog(this) == true)
        {
            box.Text = dialog.FileName;
        }
    }

    private void OnSave()
    {
        if (!TryReadTerminalPresets(out List<string> terminalPresets) || !TryReadTimerPresets(out List<TimerPreset> presets) || !TryReadHotkey(OpenHotkey, out string hotkey) || !TryReadHotkey(PaletteHotkey, out string paletteHotkey))
        {
            return;
        }

        if (!int.TryParse(WebhookPort.Text.Trim(), out int webhookPort) || webhookPort is < 1024 or > 65535)
        {
            MessageBox.Show(this, "The webhook port is a number from 1024 to 65535.", "Notch", MessageBoxButton.OK, MessageBoxImage.Warning);
            WebhookPort.Focus();
            return;
        }

        if (!int.TryParse(PromptWaitSeconds.Text.Trim(), out int promptWait) || promptWait is < 10 or > AppSettings.MaxPromptWaitSeconds)
        {
            MessageBox.Show(this, $"How long a prompt stays in the notch is a number of seconds from 10 to {AppSettings.MaxPromptWaitSeconds}.", "Notch", MessageBoxButton.OK, MessageBoxImage.Warning);
            PromptWaitSeconds.Focus();
            return;
        }

        _settings.DetectAgents = DetectAgents.IsChecked == true;
        _settings.WatchAppSessions = WatchAppSessions.IsChecked == true;
        _settings.ClipboardHistory = ClipboardHistory.IsChecked == true;
        _settings.MirrorNotifications = MirrorNotifications.IsChecked == true;
        _settings.MirroredApps = [.. MirroredApps.Text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
        _settings.HiddenAgents = [.. AgentToggles.Children.OfType<CheckBox>().Where(c => c.IsChecked != true).Select(c => (string)c.Tag)];
        _settings.AnswerPromptsInNotch = AnswerPromptsInNotch.IsChecked == true;
        _settings.PromptWaitSeconds = promptWait;
        _settings.ClaudeUsage = ClaudeUsage.IsChecked == true;
        _settings.AgentSounds = AgentSounds.IsChecked == true;
        _settings.DoneSound = DoneSound.Text.Trim() is { Length: > 0 } done ? done : null;
        _settings.NeedsInputSound = NeedsInputSound.Text.Trim() is { Length: > 0 } needsInput ? needsInput : null;
        _settings.SoundVolume = (int)Math.Round(SoundVolume.Value);
        if (!TryApplyAgentHooks())
        {
            return;
        }

        _settings.WebhookEnabled = WebhookEnabled.IsChecked == true;
        _settings.WebhookPort = webhookPort;
        _settings.WebhookToken = _webhookToken;
        _settings.TerminalPresets = terminalPresets;
        _settings.TimerPresets = presets;
        _settings.OpenHotkey = hotkey;
        _settings.PaletteHotkey = paletteHotkey;
        _settings.ExpandOnHover = ExpandOnHover.IsChecked == true;
        _settings.ShelfOpensOnDrag = ShelfOpensOnDrag.IsChecked == true;
        _settings.Theme = (NotchTheme)Math.Max(0, Theme.SelectedIndex);
        _settings.PluginTheme = _chosenPluginTheme;
        _settings.Look = _chosenLook;
        _settings.BlurBehindGlass = BlurBehindGlass.IsChecked == true;
        _settings.Position = (NotchPosition)Math.Max(0, Position.SelectedIndex);
        _settings.Navigation = Enum.TryParse(Navigation.SelectedValue as string, out NotchNavigation navigation) ? navigation : NotchNavigation.Automatic;
        _settings.Style = (NotchStyle)Math.Max(0, IslandStyle.SelectedIndex);
        _settings.AccentColor = AccentSwatches.Children.OfType<RadioButton>()
            .FirstOrDefault(swatch => swatch.IsChecked == true)?.Tag as string ?? _settings.AccentColor;
        _settings.StepAsideForWindows = StepAsideForWindows.IsChecked == true;
        _settings.HideInFullscreen = HideInFullscreen.IsChecked == true;
        _settings.NotifyOfUpdates = NotifyOfUpdates.IsChecked == true;
        _settings.GlowEffects = GlowEffects.IsChecked == true;
        _settings.GlowIntensity = (int)Math.Round(GlowIntensity.Value);
        _settings.PomodoroFocusMinutes = ReadMinutes(PomodoroFocus.Text, _settings.PomodoroFocusMinutes);
        _settings.PomodoroShortBreakMinutes = ReadMinutes(PomodoroShortBreak.Text, _settings.PomodoroShortBreakMinutes);
        _settings.PomodoroLongBreakMinutes = ReadMinutes(PomodoroLongBreak.Text, _settings.PomodoroLongBreakMinutes);
        _settings.ShowMedia = ShowMedia.IsChecked == true;
        _settings.ShowVolume = ShowVolume.IsChecked == true;
        _settings.ShowBrightness = ShowBrightness.IsChecked == true;
        _settings.ShowPower = ShowPower.IsChecked == true;
        _settings.ShowBluetooth = ShowBluetooth.IsChecked == true;
        _settings.ShowCapsLock = ShowCapsLock.IsChecked == true;
        _settings.Motion = (Notch.Core.Animation.MotionStyle)Math.Max(0, Motion.SelectedIndex);
        _settings.AnimationSpeed = (int)Math.Round(AnimationSpeed.Value);
        _settings.Pages = Notch.Core.Shell.NotchPages.Normalize(_pages);
        _settings.PillInfoStrip = PillInfoStrip.IsChecked == true;
        _settings.PillSeparators = (Notch.Core.Shell.PillSeparators)Math.Max(0, PillSeparators.SelectedIndex);
        _settings.PillSegments = Notch.Core.Shell.PillInfo.Normalize(_pillSegments);
        _settings.PillCentre = Notch.Core.Shell.PillCentre.Normalize(_pillCentre);
        _settings.PillMaxWidth = Notch.Core.Shell.PillInfo.ClampMaxWidth((int)Math.Round(PillMaxWidth.Value));
        _settings.PillWeatherCity = PillWeatherCity.Text.Trim();
        _settings.PillWeatherFahrenheit = PillWeatherFahrenheit.IsChecked == true;
        _settings.DeadlinesInPill = DeadlinesInPill.IsChecked == true;
        _settings.DeadlineNearHours = int.TryParse(DeadlineNearHours.Text.Trim(), out int nearHours)
            && nearHours is >= Notch.Core.Deadlines.DeadlineTiming.MinNearHours and <= Notch.Core.Deadlines.DeadlineTiming.MaxNearHours
            ? nearHours
            : _settings.DeadlineNearHours;
        _settings.DeadlineAlerts = DeadlineAlerts.IsChecked == true;
        _settings.DeadlineSounds = DeadlineSounds.IsChecked == true;
        _settings.DisplayIndex = Display.SelectedIndex > 0 ? Display.SelectedIndex - 1 : null;
        _settings.CalendarFeeds = [.. CalendarFeeds.Text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
        // A plugin being switched on for the first time, or one left on whose files changed since, is asked about;
        // if the user says no it is switched off.
        HashSet<string> wanted = TickedPlugins();
        List<string> heldBack = [];
        foreach (string pluginId in wanted.Where(id => !_settings.EnabledPlugins.Contains(id) || _plugins.Review(id) is { Approved: false }).ToList())
        {
            bool wasOn = _settings.EnabledPlugins.Contains(pluginId);
            if (!ApprovePlugin(pluginId))
            {
                wanted.Remove(pluginId);
            }
            else if (wasOn)
            {
                heldBack.Add(pluginId);
            }
        }

        _settings.EnabledPlugins = [.. wanted];
        _store.Save(_settings);

        // Those were on already, so switching plugins on does not start them; now that they are approved, they start.
        if (heldBack.Count > 0)
        {
            PluginManager manager = _plugins;
            _ = Task.Run(() => heldBack.ForEach(manager.Retry));
        }

        // Plugin options go to each plugin's own settings file. A running plugin is told, or restarted,
        // which runs its code, so not on this thread.
        var optionChanges = _options.ToDictionary(o => o.Key, o => o.Value.Changes()).Where(o => o.Value.Count > 0).ToList();
        if (optionChanges.Count > 0)
        {
            PluginManager plugins = _plugins;
            _ = Task.Run(() =>
            {
                foreach ((string pluginId, Dictionary<string, System.Text.Json.JsonElement> changes) in optionChanges)
                {
                    plugins.ApplySettings(pluginId, changes);
                }
            });
        }

        try
        {
            StartupRegistration.SetEnabled(StartWithWindows.IsChecked == true);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            MessageBox.Show(this, "Could not change the start-with-Windows setting: " + e.Message, "Notch", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        Saved?.Invoke(this, EventArgs.Empty);
        Close();
    }

    /// <summary>
    /// Puts Notch's hooks into the agents' settings files, or takes them out, when the box changed.
    /// Says exactly which files first. Returns false when saving should stop (the user changed their mind).
    /// </summary>
    private bool TryApplyAgentHooks()
    {
        const string NL = "\n";
        const string NL2 = "\n\n";

        bool want = GlobalAgentHooks.IsChecked == true;
        if (want == AgentHookFiles.IsInstalled())
        {
            _settings.GlobalAgentHooks = want;
            return true;
        }

        AgentHookFiles.Plan plan = AgentHookFiles.PlanFor(want);
        string problems = plan.Problems.Count == 0 ? "" : NL2 + string.Join(NL, plan.Problems);
        if (!plan.Changes)
        {
            if (problems.Length > 0)
            {
                MessageBox.Show(this, problems.Trim(), "Notch", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            GlobalAgentHooks.IsChecked = AgentHookFiles.IsInstalled();
            _settings.GlobalAgentHooks = GlobalAgentHooks.IsChecked == true;
            return true;
        }

        string list = string.Join(NL, plan.Files.Select(f => $"•  {f.Path}: {f.What}"));
        string question = want
            ? $"Notch will change:{NL2}{list}{NL2}A backup of each settings file that already exists is saved next to it (ending in {AgentHookFiles.BackupSuffix}). Untick the box later to remove Notch's changes again.{problems}{NL2}Continue?"
            : $"Notch will change:{NL2}{list}{problems}{NL2}Continue?";
        if (MessageBox.Show(this, question, "Notch", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            GlobalAgentHooks.IsChecked = !want;
            return false;
        }

        try
        {
            AgentHookFiles.Apply(want);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "The agents' settings could not be changed: " + e.Message, "Notch", MessageBoxButton.OK, MessageBoxImage.Warning);
            GlobalAgentHooks.IsChecked = AgentHookFiles.IsInstalled();
            return false;
        }

        _settings.GlobalAgentHooks = want;
        return true;
    }

    /// <summary>Reads the terminal buttons box. Says which line is wrong, and returns false, when one cannot be read.</summary>
    private bool TryReadTerminalPresets(out List<string> lines)
    {
        lines = [];
        var ids = new List<string>();
        foreach (string line in TerminalPresets.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Notch.Core.Terminal.TerminalPresets.TryParse(line, ids, out Notch.Core.Terminal.TerminalProfile profile))
            {
                MessageBox.Show(
                    this,
                    $"This terminal button could not be read:\n\n{line}\n\nUse a name, an equals sign and a command, for example \"Codex fork = my-codex --model o3\". Put arguments that contain spaces in double quotes.",
                    "Notch",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                TerminalPresets.Focus();
                return false;
            }

            ids.Add(profile.Id);
            lines.Add(line);
        }

        if (lines.Count > Notch.Core.Terminal.TerminalPresets.MaxPresets)
        {
            lines.RemoveRange(Notch.Core.Terminal.TerminalPresets.MaxPresets, lines.Count - Notch.Core.Terminal.TerminalPresets.MaxPresets);
        }

        return true;
    }

    /// <summary>Reads the presets box. Says which line is wrong, and returns false, when one cannot be read.</summary>
    private bool TryReadTimerPresets(out List<TimerPreset> presets)
    {
        presets = [];
        string[] lines = TimerPresets.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string line in lines.Take(AppSettings.MaxTimerPresets))
        {
            if (!TimerPreset.TryParse(line, out TimerPreset preset))
            {
                MessageBox.Show(
                    this,
                    $"This timer preset could not be read:\n\n{line}\n\nUse a length such as 5m, 1:30 or 1h20m, with a name in front if you like, for example \"Tea 3m\".",
                    "Notch",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                TimerPresets.Focus();
                return false;
            }

            presets.Add(preset);
        }

        return true;
    }

    /// <summary>Reads the hotkey box, tidied; empty means none. Says what is wrong, and returns false, when it cannot be read.</summary>
    private bool TryReadHotkey(TextBox box, out string hotkey)
    {
        hotkey = box.Text.Trim();
        if (hotkey.Length == 0)
        {
            return true;
        }

        if (Hotkey.TryParse(hotkey, out Hotkey parsed))
        {
            hotkey = parsed.ToString();
            return true;
        }

        MessageBox.Show(
            this,
            $"This hotkey could not be read:\n\n{hotkey}\n\nUse Ctrl, Alt or Win (and Shift if you like) with a letter, a digit, F1 to F24 or Space, for example Alt+Shift+N or Ctrl+Alt+F12. Leave the box empty for no hotkey.",
            "Notch",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        box.Focus();
        return false;
    }

    /// <summary>The ids ticked in the list right now, which may differ from the saved settings.</summary>
    private HashSet<string> TickedPlugins() => [.. PluginList.Children.OfType<CheckBox>()
        .Where(box => box.IsChecked == true)
        .Select(box => (string)box.Tag)];

    /// <param name="ticked">Ids of the plugins to show as switched on.</param>
    private void ListPlugins(HashSet<string> ticked)
    {
        // Pick up plugins that were added to the folder since the app started.
        _plugins.Discover();
        IReadOnlyList<PluginInfo> plugins = _plugins.Plugins;
        PluginList.Children.Clear();
        if (plugins.Count == 0)
        {
            PluginList.Children.Add(new TextBlock { Text = "No plugins installed.", Opacity = 0.7 });
            return;
        }

        foreach (PluginInfo plugin in plugins)
        {
            string title = plugin.Version is null ? plugin.Name : $"{plugin.Name} {plugin.Version}";
            string? about = string.Join(Environment.NewLine, new[] { plugin.Description, plugin.Author, plugin.Directory }
                .Where(line => line is not null));

            if (plugin.Id is null)
            {
                // No usable manifest, so there is nothing to switch on; the reason follows below.
                PluginList.Children.Add(new CheckBox { Content = title, ToolTip = about, IsEnabled = false });
            }
            else if (plugin.AlwaysEnabled)
            {
                // Built into Notch, or loaded with --plugin= for this run only; the saved choice (the tag) is left as it was.
                bool saved = ticked.Contains(plugin.Id);
                PluginList.Children.Add(new TextBlock { Text = title + (plugin.BuiltIn ? " (comes with Notch)" : " (development)"), ToolTip = about, Margin = new Thickness(0, 4, 0, 4) });
                PluginList.Children.Add(new CheckBox { Tag = plugin.Id, IsChecked = saved, Visibility = Visibility.Collapsed });
            }
            else
            {
                PluginList.Children.Add(new CheckBox
                {
                    Content = title,
                    ToolTip = about,
                    Tag = plugin.Id,
                    IsChecked = ticked.Contains(plugin.Id),
                });
            }

            if (plugin is { Status: PluginStatus.Failed, Id: { } heldId, AlwaysEnabled: false } && _plugins.Review(heldId) is { Approved: false, FilesChanged: true } review)
            {
                PluginList.Children.Add(ReviewRow(review));
            }
            else if (plugin is { Status: PluginStatus.Failed or PluginStatus.Invalid, Error: { } error })
            {
                PluginList.Children.Add(new TextBlock
                {
                    Text = (plugin.Status == PluginStatus.Failed ? "Failed to start: " : "Cannot be used: ") + error,
                    TextWrapping = TextWrapping.Wrap,
                    Opacity = 0.7,
                    Margin = new Thickness(28, 0, 0, 6),
                });
            }

            if (plugin.Id is { } hotkeysOf && _plugins.Hotkeys.ChordsOf(hotkeysOf) is { Count: > 0 } chords)
            {
                PluginList.Children.Add(new TextBlock
                {
                    Text = (chords.Count == 1 ? "Hotkey: " : "Hotkeys: ") + string.Join(", ", chords),
                    Opacity = 0.7,
                    Margin = new Thickness(28, 0, 0, 6),
                });
            }

            if (plugin is { Id: { } optionsId, Settings.Count: > 0 })
            {
                // Made once, so what the user typed survives the list being drawn again.
                if (!_options.TryGetValue(optionsId, out OptionEditors? editors))
                {
                    _options[optionsId] = editors = new OptionEditors(plugin, _plugins.SettingValues(optionsId));
                }

                PluginList.Children.Add(editors.Element);
            }

            // An update found earlier no longer counts once the plugin has been brought up to it some other way.
            if (plugin.Id is { } id && _pluginUpdates.TryGetValue(id, out PluginUpdate? update)
                && PluginOrigin.IsNewer(update.LatestTag, plugin.InstalledTag, plugin.Version))
            {
                PluginList.Children.Add(UpdateRow(update));
            }
        }
    }

    /// <summary>"Changed since you approved it" and a button that shows the review, then starts the plugin when approved.</summary>
    private UIElement ReviewRow(PluginReview review)
    {
        string id = review.Info.Id!;
        var button = new Button { Content = "Review…", Padding = new Thickness(10, 3, 10, 3) };
        button.Click += async (_, _) =>
        {
            if (!PluginReviewPrompt.Ask(this, review, "Run"))
            {
                return;
            }

            _plugins.Approve(id, "approved in Settings after its files changed");
            button.IsEnabled = false;
            PluginManager plugins = _plugins;
            await Task.Run(() => plugins.Retry(id));
            ListPlugins(TickedPlugins());
        };

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(28, 0, 0, 8),
            Children =
            {
                new TextBlock
                {
                    Text = "Changed since you approved it, so it is not running.",
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = 0.7,
                    Margin = new Thickness(0, 0, 10, 0),
                },
                button,
            },
        };
    }

    /// <summary>A plugin was switched on or off by a command or the palette while this window is open: show it, so saving keeps it.</summary>
    private void OnPluginSwitchedElsewhere(string pluginId, bool on)
    {
        HashSet<string> ticked = TickedPlugins();
        if (on)
        {
            ticked.Add(pluginId);
        }
        else
        {
            ticked.Remove(pluginId);
        }

        ListPlugins(ticked);
    }

    /// <summary>"Update available" and a button that installs it and restarts Notch.</summary>
    private UIElement UpdateRow(PluginUpdate update)
    {
        var button = new Button { Content = "Update and restart", Tag = update, Padding = new Thickness(10, 3, 10, 3) };
        button.Click += (_, _) => OnUpdatePlugin(update, button);
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(28, 0, 0, 8),
            Children =
            {
                new TextBlock
                {
                    Text = $"{update.LatestTag} is available" + (update.InstalledVersion is null ? "" : $" (you have {update.InstalledVersion})"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0),
                },
                button,
            },
        };
    }

    private static readonly TimeSpan AutomaticPluginCheckEvery = TimeSpan.FromMinutes(30);

    /// <summary>When opening Settings last looked for plugin updates by itself; kept while the app runs.</summary>
    private static DateTime _lastAutomaticPluginCheck = DateTime.MinValue;

    /// <summary>Asks each plugin's repository for its latest release and shows the ones that are newer.</summary>
    private async Task CheckPluginUpdatesAsync(bool userInitiated)
    {
        if (_checkingUpdates)
        {
            return;
        }

        PluginInfo[] checkable = [.. _plugins.Plugins.Where(p => p is { Id: not null, Repository: not null, AlwaysEnabled: false })];
        if (checkable.Length == 0)
        {
            if (userInitiated)
            {
                ShowPluginUpdateStatus("None of the installed plugins say where they come from, so there is nothing to check. Plugins installed from GitHub here are checked.");
            }

            return;
        }

        _checkingUpdates = true;
        CheckPluginUpdates.IsEnabled = false;
        if (userInitiated)
        {
            ShowPluginUpdateStatus("Checking GitHub for plugin updates…");
        }

        try
        {
            var results = await Task.WhenAll(checkable.Select(async plugin =>
            {
                try
                {
                    return (plugin, update: await Task.Run(() => _installer.CheckForUpdateAsync(plugin)), error: (string?)null);
                }
                catch (PluginLoadException e)
                {
                    return (plugin, update: (PluginUpdate?)null, error: e.Message);
                }
            }));

            _pluginUpdates.Clear();
            foreach (var (plugin, update, _) in results.Where(r => r.update is not null))
            {
                _pluginUpdates[plugin.Id!] = update!;
            }

            ListPlugins(TickedPlugins());

            string[] failures = [.. results.Where(r => r.error is not null).Select(r => $"{r.plugin.Name}: {r.error}")];
            if (_pluginUpdates.Count > 0)
            {
                ShowPluginUpdateStatus(_pluginUpdates.Count == 1 ? "1 plugin update is available." : $"{_pluginUpdates.Count} plugin updates are available.");
            }
            else if (userInitiated)
            {
                ShowPluginUpdateStatus(failures.Length > 0 ? string.Join(Environment.NewLine, failures) : "All plugins are up to date.");
            }
        }
        finally
        {
            _checkingUpdates = false;
            CheckPluginUpdates.IsEnabled = true;
        }
    }

    private async void OnUpdatePlugin(PluginUpdate update, Button button)
    {
        button.IsEnabled = CheckPluginUpdates.IsEnabled = InstallPlugin.IsEnabled = false;
        ShowPluginUpdateStatus($"Downloading {update.Name} {update.LatestTag}…");
        try
        {
            bool wasApproved = _plugins.Review(update.PluginId)?.Approved == true;
            PluginInstallResult result = await Task.Run(() => _installer.InstallAsync(update.Source.ToString()));
            _pluginUpdates.Remove(update.PluginId);

            // Pressing Update on a plugin the user had approved carries that approval over to the new files.
            if (wasApproved && result.Directory is not null)
            {
                _plugins.ApproveFiles(update.PluginId, result.Directory, "approved when updated from Settings");
            }

            if (!result.Pending)
            {
                // Not running, so its files were replaced on the spot and nothing needs restarting.
                ListPlugins(TickedPlugins());
                ShowPluginUpdateStatus($"Updated {update.Name} to {result.Tag}.");
                return;
            }

            if (_hasOpenTerminals()
                && MessageBox.Show(
                    this,
                    $"{update.Name} {result.Tag} is downloaded. Notch has to restart to switch to it, which closes the open terminal sessions. Restart now?",
                    "Notch",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                ListPlugins(TickedPlugins());
                ShowPluginUpdateStatus($"Downloaded {update.Name} {result.Tag}. It takes over the next time Notch starts.");
                return;
            }

            // The ticks are what the user sees; keep them across the restart.
            _settings.EnabledPlugins = [.. TickedPlugins()];
            _store.Save(_settings);
            ShowPluginUpdateStatus($"Updated {update.Name} to {result.Tag}. Restarting Notch…");
            _restart();
        }
        catch (PluginLoadException e)
        {
            ShowPluginUpdateStatus(e.Message);
        }
        finally
        {
            CheckPluginUpdates.IsEnabled = InstallPlugin.IsEnabled = true;
            button.IsEnabled = true;
        }
    }

    private void ShowPluginUpdateStatus(string text)
    {
        PluginUpdateStatus.Text = text;
        PluginUpdateStatus.Visibility = Visibility.Visible;
    }

    private async void OnUpdateNotch()
    {
        UpdateNotch.IsEnabled = false;
        ShowNotchUpdateStatus("Checking GitHub for a newer Notch…");
        try
        {
            ShowNotchUpdateStatus(await _forceNotchUpdate(() => !_hasOpenTerminals() || MessageBox.Show(
                this,
                "Notch has to restart to finish updating, which closes the open terminal sessions. Update now?",
                "Notch",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) == MessageBoxResult.Yes));
        }
        finally
        {
            UpdateNotch.IsEnabled = true;
        }
    }

    private void ShowNotchUpdateStatus(string text)
    {
        NotchUpdateStatus.Text = text;
        NotchUpdateStatus.Visibility = Visibility.Visible;
    }

    private async void OnInstallPlugin()
    {
        string source = PluginSource.Text.Trim();
        if (source.Length == 0 || !InstallPlugin.IsEnabled)
        {
            return;
        }

        InstallPlugin.IsEnabled = PluginSource.IsEnabled = false;
        ShowInstallStatus("Getting the plugin from GitHub…");
        try
        {
            // Off the UI thread: unpacking is ordinary blocking file work.
            PluginInstallResult result = await Task.Run(() => _installer.InstallAsync(source));
            string title = $"{result.Manifest.Name} {result.Manifest.Version}".TrimEnd();

            HashSet<string> ticked = TickedPlugins();
            ticked.Add(result.Manifest.Id);
            ListPlugins(ticked);
            PluginSource.Clear();
            ShowInstallStatus(result.Pending
                ? $"Downloaded {title}. It replaces the version in use the next time Notch starts."
                : $"Installed {title} and ticked it above. Save to switch it on.");
        }
        catch (PluginLoadException e)
        {
            ShowInstallStatus(e.Message);
        }
        finally
        {
            InstallPlugin.IsEnabled = PluginSource.IsEnabled = true;
        }
    }

    private void ShowInstallStatus(string text)
    {
        InstallStatus.Text = text;
        InstallStatus.Visibility = Visibility.Visible;
    }

    private void OnOpenPluginsFolder()
    {
        try
        {
            Directory.CreateDirectory(_plugins.PluginsDirectory);
            Process.Start(new ProcessStartInfo(_plugins.PluginsDirectory) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, "Could not open the plugins folder: " + e.Message, "Notch", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Keeps the previous value when the box does not hold a sensible number of minutes.</summary>
    private static int ReadMinutes(string text, int previous) =>
        int.TryParse(text.Trim(), out int minutes) && minutes is >= 1 and <= 600 ? minutes : previous;
}
