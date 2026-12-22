using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using H.NotifyIcon;
using Notch.App.Agents;
using Notch.App.Automation;
using Notch.App.Notifications;
using Notch.App.Plugins;
using Notch.App.Settings;
using Notch.App.Shell;
using Notch.App.Terminal;
using Notch.App.Updates;
using Notch.Core.Activities;
using Notch.Core.Agents;
using Notch.Core.Automation;
using Notch.Core.Media;
using Notch.Core.Plugins;
using Notch.Core.Plugins.Checks;
using Notch.Core.Settings;
using Notch.Core.Shelf;
using Notch.Core.Terminal;
using Notch.Platform.Hud;
using Notch.Platform.Media;

namespace Notch.App;

public partial class App : Application
{
    private static readonly HttpClient PluginHttp = new() { Timeout = TimeSpan.FromMinutes(2) };

    /// <summary>What is on the shelf under <c>--demo</c>. None of it exists, so each tile shows a plain glyph.</summary>
    private static readonly string[] DemoShelf =
    [
        @"C:\Demo\Quarterly report.pdf",
        @"C:\Demo\Holiday photos",
        @"C:\Demo\budget.xlsx",
        @"C:\Demo\notes.txt",
        @"C:\Demo\logo.png",
    ];

    private Mutex? _singleInstance;
    private ActivityManager? _activities;
    private GsmtcMediaService? _media;
    private MediaActivityPublisher? _mediaPublisher;
    private TerminalController? _terminal;
    private volatile SystemHudSources? _huds;
    private PluginManager? _plugins;
    private string? _pluginStartMarker;
    private PluginInstaller? _pluginInstaller;
    private TaskbarIcon? _tray;
    private SettingsWindow? _settingsWindow;
    private UpdateService? _updates;
    private DemoDriver? _demo;
    private PluginInstallFlow? _installFlow;
    private CommandDispatcher? _commands;
    private CommandPipe? _commandPipe;
    private WebhookService? _webhook;
    private AgentBoard? _agentBoard;
    private AgentPublisher? _agentPublisher;
    private AgentTracker? _agentTracker;
    private AgentSoundPlayer? _agentSounds;
    private ApprovalService? _approvals;
    private UsageService? _usage;
    private NotificationService? _notifications;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // A restarted copy starts while the old one is still shutting down. Its plugin files must
        // be free before pending plugin updates are put in place, so wait for it to exit first.
        WaitForPreviousInstance(e);

        // A background utility should survive a bug in one feature; record it and carry on.
        DispatcherUnhandledException += (_, args) =>
        {
            LogError(args.Exception);
            args.Handled = true;
        };

        // Debug builds use their own name so they can run next to an installed copy.
#if DEBUG
        const string instanceName = @"Local\Notch.SingleInstance.Debug";
#else
        const string instanceName = @"Local\Notch.SingleInstance";
#endif
        _singleInstance = new Mutex(initiallyOwned: true, instanceName, out bool isFirstInstance);
        // A screenshot run is a separate short-lived process and works beside a running notch.
        if (!isFirstInstance && Option(e, "--screenshots=") is null)
        {
            // Hand a notch:// link (or just "show yourself") to the copy that is running, then leave.
            // Off the UI thread: waiting for the answer must not block this thread's own message loop.
            string[] forwarded = [.. e.Args.Where(a => !a.StartsWith(WaitForFlag, StringComparison.OrdinalIgnoreCase))];
            Task.Run(() => CommandPipe.SendAsync(forwarded, TimeSpan.FromSeconds(3))).GetAwaiter().GetResult();
            Shutdown();
            return;
        }

        bool demo = HasFlag(e, "--demo");
        if (HasFlag(e, "--trace-hover"))
        {
            HoverTrace.Enable();
        }

        // --software-render draws without the GPU, which makes timing problems easier to reproduce.
        if (HasFlag(e, "--software-render"))
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        }


        // A debug build has folders of its own, so it cannot overwrite the installed copy's settings (--shared-data
        // uses the installed copy's). Its first run starts from a copy of the installed copy's settings.
        DataFolders.SeedSettings();
        var settingsStore = new SettingsStore(Path.Combine(DataFolders.Roaming, "settings.json"));
        AppSettings settings = settingsStore.Load();

        _activities = new ActivityManager();
        IMediaService media;
        if (demo)
        {
            media = new DemoMediaService();
        }
        else
        {
            GsmtcMediaService gsmtc = new();
            media = _media = gsmtc;

            // Once the notch is on screen: connecting to Windows' media sessions loads WinRT and need not hold up the first frame.
            Dispatcher.BeginInvoke(() => _ = StartMediaAsync(gsmtc), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        _mediaPublisher = new MediaActivityPublisher(media, _activities);
        _agentBoard = new AgentBoard();
        _agentPublisher = new AgentPublisher(_activities, _agentBoard);
        _terminal = new TerminalController(_agentBoard, Dispatcher);

        var pluginCards = new PluginCardBoard();
        string appData = Path.GetDirectoryName(settingsStore.FilePath)!;

        // Plugins are looked over before they start: what the user approved, what the registry withdrew,
        // and what is inside them. See "Plugin checks" in docs/plugins.md.
        string localData = DataFolders.Local;
        string registryCache = Path.Combine(appData, "registry.json");
        string trustFile = Path.Combine(appData, "plugin-trust.json");
        bool firstCheckedRun = !File.Exists(trustFile);
        var checks = new PluginChecks
        {
            Audit = new FilePluginAudit(Path.Combine(localData, "plugin-audit.log")),
            Trust = new PluginTrustStore(trustFile),
            Revocations = () => PluginRevocations.Read(registryCache),
        };
        _plugins = new PluginManager(
            Path.Combine(appData, "plugins"),
            Path.Combine(appData, "plugin-data"),
            _activities,
            pluginCards,
            new PluginLog(Path.Combine(localData, "plugins.log")),
            checks: checks)
        {
            // The plugins that ship with Notch (the New Age theme), copied there by Notch.App.csproj.
            BuiltInDirectory = Path.Combine(AppContext.BaseDirectory, "plugins"),

            // The user's own deadlines are kept beside the settings; the demo's are made up and never saved.
            Deadlines = new Notch.Core.Deadlines.DeadlineBoard(demo ? null : Path.Combine(appData, "deadlines.json")),
        };
        _plugins.Audio.Starter = publish => new SpectrumAnalyzer(publish);
        _pluginStartMarker = Path.Combine(appData, "plugins-starting");

        // Before anything is loaded, so plugin updates downloaded during the last run can replace their files.
        PluginInstaller.ApplyPendingUpdates(_plugins.PluginsDirectory);
        _pluginInstaller = new PluginInstaller(PluginHttp, _plugins.PluginsDirectory, _plugins.IsLoaded);
        _installFlow = new PluginInstallFlow(
            PluginHttp, _pluginInstaller, _plugins, settings, settingsStore, _activities, registryCache);
        _installFlow.Installed += _ => _settingsWindow?.RefreshPlugins();

        // Only reads manifests, so it is cheap enough to do before the window shows.
        // --plugin=<folder> runs a plugin straight from its build output, enabled or not.
        _plugins.Discover(Options(e, "--plugin="));

        // Plugins switched on before approvals existed keep running, as they did; later ones are asked about.
        if (firstCheckedRun)
        {
            _plugins.ApproveExisting(settings.EnabledPlugins);
        }

        // --no-plugins starts without any plugin. So does the start after Notch stopped while plugins
        // were starting, so a plugin that breaks startup cannot lock the user out.
        bool stoppedWhileStarting = File.Exists(_pluginStartMarker);
        _plugins.SafeMode = HasFlag(e, "--no-plugins") || stoppedWhileStarting;
        if (stoppedWhileStarting)
        {
            DeleteQuietly(_pluginStartMarker);
            _activities.Publish(new Notch.Core.Activities.Activity
            {
                Id = "notice.plugins-safe-mode",
                Tier = ActivityTier.Transient,
                Title = "Plugins are off",
                Detail = "Notch stopped while plugins were starting. Restart Notch to turn them back on.",
                Glyph = "\uE7BA",
                Glow = new Glow(GlowColor.Orange, GlowPattern.Flash),
                Lifetime = TimeSpan.FromSeconds(8),
            });
        }

        ThemeManager.Attach(_plugins.Themes);

        // --plugin-theme=<plugin id>/<theme id> shows that plugin theme for this run only.
        ThemeManager.PluginThemeOverride = Option(e, "--plugin-theme=");

        // --theme=dark|light|system shows that theme for this run only.
        if (Enum.TryParse(Option(e, "--theme="), ignoreCase: true, out NotchTheme theme))
        {
            ThemeManager.Override = theme;
        }

        // --look=glassy|techy|playful|minimal shows that look for this run only.
        if (Enum.TryParse(Option(e, "--look="), ignoreCase: true, out NotchLook look))
        {
            ThemeManager.LookOverride = look;
        }

        // The demo's shelf is made up and never saved, so it cannot touch the real one.
        FileShelf shelf;
        if (demo)
        {
            shelf = new FileShelf(DemoShelf);
        }
        else
        {
            var shelfStore = new ShelfStore(Path.Combine(appData, "shelf.json"));
            shelf = new FileShelf(shelfStore.Load());

            // One save at a time: the shelf reports changes on whichever thread made them.
            shelf.Changed += (_, _) => Dispatcher.BeginInvoke(() => shelfStore.Save(shelf.Snapshot()));
        }

        // Before any window exists, so nothing is ever drawn without its colours.
        ThemeManager.Apply(settings);
        var window = new NotchWindow(_activities, media, _terminal, pluginCards, _plugins.Pages, _plugins.ShellState, _plugins.Glow, _plugins.Widgets, shelf, settingsStore, settings, _agentBoard, entry => _agentTracker?.Focus(entry) ?? false, _plugins.Deadlines, _plugins.Pill)
        {
            ShelfKeepsMissingFiles = demo,
        };

        // --display=2 uses the display the settings window lists as "Display 2", for this run only.
        if (int.TryParse(Option(e, "--display="), out int display))
        {
            window.UseDisplay(display - 1);
        }

        // --navigation=top|dock|rail|pages shows the tabs that way for this run only.
        if (Enum.TryParse(Option(e, "--navigation="), ignoreCase: true, out NotchNavigation navigation))
        {
            window.UseNavigation(navigation);
        }

        // --style=notch|island and --position=topcenter|taskbarleft show that look for this run only.
        window.UseAppearance(
            Enum.TryParse(Option(e, "--style="), ignoreCase: true, out NotchStyle style) ? style : null,
            Enum.TryParse(Option(e, "--position="), ignoreCase: true, out NotchPosition position) ? position : null);

        // Not under --demo: the screenshots must not show whatever the developer happens to be running.
        if (!demo)
        {
            _agentTracker = new AgentTracker(Dispatcher, _agentBoard, settings, _terminal.HookServer, _terminal.TryRouteOpenCode);
            _agentSounds = new AgentSoundPlayer(_agentBoard, settings, Dispatcher, () => window.IsHiddenForFullscreen);
            _approvals = new ApprovalService(_terminal.HookServer, settings, Dispatcher);
            window.AttachApprovals(_approvals);
            _usage = new UsageService(_terminal.HookServer, settings, Path.Combine(localData, "opencode-usage.json"));
            window.AttachUsage(_usage);
            _notifications = new NotificationService(settings, _activities);
            Dispatcher.BeginInvoke(() => _ = ApplyNotificationsAsync(showProblem: false), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if (settings.GlobalAgentHooks)
            {
                // The hooks must name this copy of the hook program, wherever Notch is installed now.
                // A few seconds in, so its disk work does not compete with the notch's first frames.
                After(TimeSpan.FromSeconds(3), () => Task.Run(AgentHookFiles.RefreshPaths));
            }
        }

        if (demo && Option(e, "--screenshots=") is not null)
        {
            window.KeepInPlace();
        }

        window.Show();

        // --dev-reload (or NOTCH_DEV_RELOAD) watches the app's own XAML and restyles the notch the moment
        // a look file changes, so it can be edited live. Development only: it needs the source on disk, so
        // an installed copy without --reload-from=<source folder> simply finds nothing and does nothing.
        if (HasFlag(e, "--dev-reload") || Environment.GetEnvironmentVariable("NOTCH_DEV_RELOAD") is { Length: > 0 })
        {
            LiveXamlReload.Start(Option(e, "--reload-from="), _activities);
        }

        if (HasFlag(e, "--pin-open"))
        {
            window.PinOpen();
        }

        if (HasFlag(e, "--settings"))
        {
            OpenSettings(window, settings, settingsStore);
        }

        if (Option(e, "--tab=") is { } tab)
        {
            window.ShowTab(tab);
        }

        // --open=claude|codex|shell starts a terminal session straight away.
        string? open = Option(e, "--open=");
        if (window.TerminalProfiles.FirstOrDefault(p => p.Id.Equals(open, StringComparison.OrdinalIgnoreCase)) is { } profile)
        {
            window.OpenTerminal(profile);
        }

        _activities.SetSuppressed(settings.SuppressedActivityIds());
        window.SettingsRequested += () => OpenSettings(window, settings, settingsStore);
        _plugins.ShellState.OpenSettings = () => Dispatcher.Invoke(() => OpenSettings(window, settings, settingsStore));

        // WPF draws the first frame only once this method has returned, so everything the notch does not need
        // for it waits until the dispatcher is idle, and the rest is spread over the next few seconds.
        bool screenshots = demo && Option(e, "--screenshots=") is not null;
        string[] startupArguments = e.Args;
        bool updated = HasFlag(e, UpdateService.UpdatedFlag);
        Dispatcher.BeginInvoke(
            () => StartAfterFirstFrame(window, settings, settingsStore, appData, startupArguments, screenshots, demo),
            DispatcherPriority.ApplicationIdle);

        // --screenshots=<folder> (with --demo) saves pictures of the notch for the website, then quits.
        if (demo && Option(e, "--screenshots=") is { } shots)
        {
            // --with-settings adds pictures of each section of the settings window, for checking its look.
            Func<SettingsWindow>? openSettings = HasFlag(e, "--with-settings")
                ? () =>
                {
                    OpenSettings(window, settings, settingsStore);
                    return _settingsWindow!;
                }
                : null;
            _ = TakeScreenshotsAsync(window, shots, openSettings);
            return;
        }

        if (updated)
        {
            UpdateService.AnnounceUpdated(_activities);
        }
        else
        {
            UpdateService.AnnounceFailedUpdateIfAny(_activities);
        }

        if (demo)
        {
            _demo = new DemoDriver(_activities);
        }
    }

    /// <summary>
    /// What starts once the notch is on screen: first the tray icon, plugins and the pipe a second copy talks to
    /// (which waits a few seconds for it), then the volume and brightness pop-ups, then the update checks.
    /// </summary>
    private void StartAfterFirstFrame(NotchWindow window, AppSettings settings, SettingsStore settingsStore, string appData, string[] startupArguments, bool screenshots, bool demo)
    {
        ActivityManager activities = _activities!;
        _tray = TrayIcon.Create(
            () => OpenSettings(window, settings, settingsStore),
            () => settings.Theme,
            chosen =>
            {
                settings.Theme = chosen;
                settings.PluginTheme = null;
                settingsStore.Save(settings);
                ThemeManager.Apply(settings);
            },
            Shutdown);

        StartPlugins(settings, demo);
        After(TimeSpan.FromSeconds(0.5), () => Task.Run(() => _huds = SystemHudSources.Start(activities)));

        // A screenshot run quits once its pictures are taken and talks to nothing.
        if (screenshots)
        {
            return;
        }

        StartAutomation(window, settings, settingsStore, appData, startupArguments);

        After(TimeSpan.FromSeconds(3), () =>
        {
            _updates = new UpdateService(settings, settingsStore, activities, Shutdown);
            UpdateService updates = _updates;
            Task.Run(updates.CleanUpDownloads);
        });
    }

    /// <summary>Off the UI thread: loading assemblies and starting plugins must not delay the notch.</summary>
    private void StartPlugins(AppSettings settings, bool demo)
    {
        ActivityManager activities = _activities!;
        PluginManager plugins = _plugins!;
        string[] enabledPlugins = [.. settings.EnabledPlugins];
        string? startMarker = plugins.SafeMode ? null : _pluginStartMarker;
        Task.Run(async () =>
        {
            // The marker is there only while plugins are starting; finding it at the next start means they broke it.
            if (startMarker is not null)
            {
                WriteQuietly(startMarker);
            }

            try
            {
                plugins.SetEnabled(enabledPlugins);
            }
            finally
            {
                DeleteQuietly(startMarker);
            }

            // A plugin updated by hand is held back until the user looks at its new files; say where.
            if (plugins.HeldBack() is { Count: > 0 } held)
            {
                activities.Publish(new Notch.Core.Activities.Activity
                {
                    Id = "notice.plugins-changed",
                    Tier = ActivityTier.Transient,
                    Title = held.Count == 1 ? $"{held[0].Name} changed" : $"{held.Count} plugins changed",
                    Detail = "Review it in Settings > Plugins to run it again.",
                    Glyph = "\uE7BA",
                    Glow = new Glow(GlowColor.Orange, GlowPattern.Flash),
                    Lifetime = TimeSpan.FromSeconds(8),
                });
            }

            // The plugin list also names plugins withdrawn for being harmful; one already running is stopped.
            if (!demo && settings.NotifyOfUpdates && _installFlow is { } flow)
            {
                try
                {
                    await flow.GetRegistryAsync(forceReload: true);
                    plugins.EnforceRevocations();
                }
                catch (Exception ex) when (ex is PluginLoadException or HttpRequestException or TaskCanceledException)
                {
                    // Offline; the copy from the last time is used for the checks.
                }
            }
        });
    }

    /// <summary>Runs <paramref name="action"/> on the UI thread once, after <paramref name="delay"/>.</summary>
    private void After(TimeSpan delay, Action action)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }

    /// <summary>
    /// Starts what lets other programs talk to the notch: the pipe a second copy, a notch:// link and
    /// notchctl use, the plugin installer they can trigger, and the webhook when it is switched on.
    /// </summary>
    private void StartAutomation(NotchWindow window, AppSettings settings, SettingsStore settingsStore, string appData, string[] startupArguments)
    {
        _commands = new CommandDispatcher(
            Dispatcher,
            window,
            _plugins!,
            _installFlow!,
            () => OpenSettings(window, settings, settingsStore),
            window.TogglePalette);
        window.PaletteExtras = () => PluginPaletteEntries(settings, settingsStore);
        window.PluginPalette = _plugins!.Palette;
        window.PluginHotkeys = _plugins.Hotkeys;
        PluginManager pluginsForEvents = _plugins;
        window.PublishToPlugins = (topic, payload) => pluginsForEvents.PublishFromNotch(topic, payload);
        _commandPipe = new CommandPipe(_commands.HandleArgumentsAsync);

        _webhook = new WebhookService(settings, settingsStore, _activities!, _commands);
        _webhook.Apply();
        if (_webhook.Problem is { } problem)
        {
            LogError(new InvalidOperationException(problem));
        }

        // A notch:// link that started this copy; it is handled once the window is up.
        string? link = startupArguments.FirstOrDefault(a => a.StartsWith(CommandParser.Scheme + ":", StringComparison.OrdinalIgnoreCase));
        if (link is not null)
        {
            Dispatcher.BeginInvoke(() => _ = _commands.HandleArgumentsAsync([link]), DispatcherPriority.ApplicationIdle);
        }
    }

    /// <summary>Starts or stops showing Windows notifications; says why when Windows will not allow it and the user just asked.</summary>
    private async Task ApplyNotificationsAsync(bool showProblem)
    {
        if (_notifications is null)
        {
            return;
        }

        string? problem = await _notifications.ApplyAsync();
        if (problem is not null && showProblem)
        {
            MessageBox.Show(problem, "Notch", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    /// <summary>The palette's entries for plugins: switch each installed one on or off.</summary>
    private IEnumerable<PaletteEntry> PluginPaletteEntries(AppSettings settings, SettingsStore store)
    {
        foreach (PluginInfo plugin in _plugins!.Plugins.Where(p => p is { Id: not null, AlwaysEnabled: false }))
        {
            string id = plugin.Id!;
            bool on = settings.EnabledPlugins.Contains(id);
            yield return new PaletteEntry(
                (on ? "Switch off " : "Switch on ") + plugin.Name,
                "Plugin",
                "plugins enable disable",
                () => _ = _commands!.RunAsync(new SetPluginEnabledCommand(id, !on)));
        }

        yield return new PaletteEntry(
            "Stop all plugins",
            "Plugin",
            "plugins kill stop emergency off",
            () => StopAllPlugins(settings, store));
    }

    /// <summary>The kill switch: ends every plugin at once and switches them all off until the user turns each one on again.</summary>
    private void StopAllPlugins(AppSettings settings, SettingsStore store)
    {
        IReadOnlyList<string> stopped = _plugins!.KillAll("stopped by the user");
        settings.EnabledPlugins = [];
        store.Save(settings);
        _settingsWindow?.ShowAllPluginsOff();
        _activities!.Publish(new Notch.Core.Activities.Activity
        {
            Id = "notice.plugins-stopped",
            Tier = ActivityTier.Transient,
            Title = "Plugins stopped",
            Detail = stopped.Count == 0 ? "None were running. All are switched off." : $"{stopped.Count} stopped and switched off.",
            Glyph = "\uE7BA",
            Glow = new Glow(GlowColor.Orange, GlowPattern.Flash),
            Lifetime = TimeSpan.FromSeconds(5),
        });
    }

    private static void WriteQuietly(string path)
    {
        try
        {
            File.WriteAllText(path, "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Without the marker a crash during startup is not detected; nothing else changes.
        }
    }

    private static void DeleteQuietly(string? path)
    {
        try
        {
            if (path is not null)
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left in place, it only makes the next start a safe-mode one.
        }
    }

    private async Task TakeScreenshotsAsync(NotchWindow window, string folder, Func<SettingsWindow>? openSettings)
    {
        int exitCode = 0;
        try
        {
            await ScreenshotRunner.RunAsync(window, _activities!, folder);
            if (openSettings is not null)
            {
                await openSettings().SavePicturesAsync(folder);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            exitCode = 1;
        }

        Shutdown(exitCode);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Leaving normally while plugins are still starting is not a crash.
        DeleteQuietly(_pluginStartMarker);

        _demo?.Dispose();
        _webhook?.Dispose();
        _agentTracker?.Dispose();
        _agentSounds?.Dispose();
        _approvals?.Dispose();
        _usage?.Dispose();
        _notifications?.Dispose();
        _agentPublisher?.Dispose();
        _commandPipe?.Dispose();
        _plugins?.Dispose();
        _updates?.Dispose();
        _terminal?.Dispose();
        _huds?.Dispose();
        _tray?.Dispose();
        _mediaPublisher?.Dispose();
        _media?.Dispose();
        _activities?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void OpenSettings(NotchWindow notch, AppSettings settings, SettingsStore store)
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            settings,
            store,
            _plugins!,
            _pluginInstaller!,
            _installFlow!,
            confirm => _updates?.ForceUpdateAsync(confirm) ?? Task.FromResult("Updates are not available yet."),
            () => notch.HasTerminalSessions,
            Restart,
            notch.ClearClipboardHistory);
        _settingsWindow.Saved += (_, _) =>
        {
            _activities?.SetSuppressed(settings.SuppressedActivityIds());
            notch.ApplySettings();
            _updates?.CheckSoon();

            _webhook?.Apply();
            _agentTracker?.ScanSoon();
            _usage?.RefreshSoon();
            _ = ApplyNotificationsAsync(showProblem: true);
            if (_webhook?.Problem is { } webhookProblem)
            {
                MessageBox.Show(webhookProblem, "Notch", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            // Only now is it known whether Windows lets Notch have the hotkeys.
            if ((notch.HotkeyProblem ?? notch.PaletteHotkeyProblem) is { } problem)
            {
                MessageBox.Show(problem + " Choose another one in Settings.", "Notch", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            string[] enabledPlugins = [.. settings.EnabledPlugins];
            Task.Run(() => _plugins?.SetEnabled(enabledPlugins));
        };
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private const string WaitForFlag = "--wait-for=";

    /// <summary>
    /// Starts a new copy of the app that waits for this one to exit, then closes this one. Used
    /// after a plugin update, which only takes over when the plugin's files are no longer loaded.
    /// </summary>
    private void Restart()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (exe is null)
            {
                return;
            }

            var start = new ProcessStartInfo(exe) { UseShellExecute = false };

            // Same switches as this run (--plugin=, --display=, ...), minus the ones that only mean "just restarted".
            foreach (string arg in Environment.GetCommandLineArgs().Skip(1)
                .Where(a => !a.StartsWith(WaitForFlag, StringComparison.OrdinalIgnoreCase)
                    && !a.Equals(UpdateService.UpdatedFlag, StringComparison.OrdinalIgnoreCase)))
            {
                start.ArgumentList.Add(arg);
            }

            start.ArgumentList.Add(WaitForFlag + Environment.ProcessId);
            Process.Start(start)?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            LogError(e);
            return;
        }

        Shutdown();
    }

    private static void WaitForPreviousInstance(StartupEventArgs e)
    {
        if (!int.TryParse(Option(e, WaitForFlag), out int pid))
        {
            return;
        }

        try
        {
            using Process previous = Process.GetProcessById(pid);
            previous.WaitForExit(TimeSpan.FromSeconds(20));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // It has already exited, which is what was being waited for.
        }
    }

    private static void LogError(Exception exception)
    {
        try
        {
            string folder = DataFolders.Local;
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "errors.log"), $"{DateTimeOffset.Now:u} {exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // Nowhere left to report to.
        }
    }

    private static bool HasFlag(StartupEventArgs e, string flag) =>
        e.Args.Contains(flag, StringComparer.OrdinalIgnoreCase);

    /// <summary>The value of a <c>--name=value</c> argument, or null when it was not given.</summary>
    private static string? Option(StartupEventArgs e, string prefix) => Options(e, prefix).FirstOrDefault();

    /// <summary>The values of every <c>--name=value</c> argument with this name.</summary>
    private static IEnumerable<string> Options(StartupEventArgs e, string prefix) =>
        e.Args.Where(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(a => a[prefix.Length..]);

    private static async Task StartMediaAsync(GsmtcMediaService media)
    {
        try
        {
            await media.StartAsync();
        }
        catch (Exception)
        {
            // Media sessions are unavailable (e.g. stripped-down Windows editions); the rest of the notch still works.
        }
    }
}
