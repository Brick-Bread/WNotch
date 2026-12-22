using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Notch.Core.Activities;
using Notch.Core.Animation;
using Notch.Core.Agents;
using Notch.App.Terminal;
using Notch.Core.Media;
using Notch.Core.Plugins;
using Notch.Core.Settings;
using Notch.Core.Shelf;
using Notch.Core.Shell;
using Notch.Core.Widgets;
using Notch.Platform.Clipboard;
using Notch.Platform.Display;
using Keyboard = Notch.Platform.Input.Keyboard;

namespace Notch.App.Shell;

public partial class NotchWindow : Window
{
    private const int WM_SETTINGCHANGE = 0x001A;
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int WM_DPICHANGED = 0x02E0;

    private static readonly TimeSpan OpenDelay = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan CloseDelay = TimeSpan.FromMilliseconds(350);
    private static readonly Duration FadeDuration = TimeSpan.FromMilliseconds(220);

    // Content comes in once the island has mostly reached its new size, so it is never squeezed by it.
    private static readonly TimeSpan FadeInDelay = TimeSpan.FromMilliseconds(130);
    private static readonly TimeSpan ExpandFadeInDelay = TimeSpan.FromMilliseconds(170);

    // A game takes the foreground a moment before its window fills the screen.
    private static readonly TimeSpan FullscreenRecheckDelay = TimeSpan.FromMilliseconds(400);

    // How far outside the island, in DIPs, the pointer still counts as on it.
    private const double HoverMargin = 2;

    // A click this soon after the pointer opened the notch was aimed at the pill, before Home had faded in.
    private static readonly TimeSpan PillClickGrace = TimeSpan.FromMilliseconds(600);

    // In DIPs. Large fits the biggest expanded tab; small fits the pill plus room for its glow.
    // Both are the same width: a resize that moved the left edge would show the previous frame
    // in the wrong place until the next one is drawn, leaving nothing under the pointer.
    private static readonly Size LargeWindowSize = new(980, 700);
    private static readonly Size SmallWindowSize = new(980, 96);

    private readonly ActivityManager _activities;
    private readonly IMediaService _media;
    private readonly TerminalController _terminal;
    private readonly PluginCardBoard _pluginCards;
    private readonly PluginPageBoard _pluginPages;
    private readonly PluginShellState _shellState;
    private readonly PluginGlowBoard _pluginGlow;
    private readonly PluginWidgetBoard _pluginWidgets;
    private readonly PluginPillBoard _pluginPill;
    private bool _pluginGlowAllowed;
    private readonly FileShelf _shelf;
    private readonly SettingsStore _settingsStore;
    private readonly AppSettings _settings;
    private readonly NotchAnimator _animator;
    private readonly GlowController _glow;
    /// <summary>The corner radius the island was last drawn with, for the glass blur under it.</summary>
    private double _islandRadius;
    private readonly IslandBackdrop _backdrop = new();
    private readonly DispatcherTimer _hoverTimer = new();
    private readonly DispatcherTimer _pointerWatch = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _housekeepingTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _fullscreenRecheck = new() { Interval = FullscreenRecheckDelay };
    private ForegroundWatcher? _foregroundWatcher;

    private nint _hwnd;
    private DisplayInfo? _display;
    private bool _expanded;
    private bool _hoverWantsExpanded;
    private bool _mouseWasDown;
    private bool _pinnedOpen;
    private int? _displayOverride;
    private NotchStyle? _styleOverride;
    private NotchPosition? _positionOverride;
    private IslandPlacement _placement;
    private byte[]? _compactArtBytes;
    private GlowColor? _artAccent;
    private bool _largeWindow;
    private bool _hiddenForFullscreen;

    /// <summary>The displays as last listed; listing them asks Windows about every monitor, so it waits for a display change.</summary>
    private IReadOnlyList<DisplayInfo>? _displays;

    /// <summary>Where the window was last put on screen, in physical pixels, so the glass blur need not ask Windows each frame.</summary>
    private PixelRect _windowBounds;

    /// <summary>A Refresh has been asked for and not yet run; see <see cref="Refresh"/>.</summary>
    private bool _refreshPending;

    /// <summary>The shape the island was last sent towards, so asking for the same one again does not start the animator.</summary>
    private Shape? _shapeTarget;

    /// <summary>The glow layers were not sized to the island while it was open; they are on the next frame after it closes.</summary>
    private bool _glowStale = true;

    /// <summary>The look's rim width (IslandBorderThickness), read once per theme rather than on every frame.</summary>
    private double _rimThickness;

    /// <summary>What the island's outline was last built for, so the same shape is not built again.</summary>
    private (double Width, double Height, double Radius, bool RoundTop, bool RoundBottom, double Rim, bool Floating, bool Bottom) _outlineDrawn;

    /// <summary>Counts the housekeeping timer's ticks; the fullscreen check runs on every other one.</summary>
    private int _housekeepingTicks;

    /// <summary>A housekeeping tick came while the island was moving; it runs once it comes to rest.</summary>
    private bool _housekeepingDeferred;

    /// <summary>Work put off until the island comes to rest, so it does not take frames from the animation.</summary>
    private readonly List<Action> _afterSettle = [];

    /// <summary>What the pill showed when the notch last opened, and when that was, for a click aimed at the pill.</summary>
    private Activity? _pillAtExpand;
    private DateTime _expandedAt;

    internal NotchWindow(
        ActivityManager activities,
        IMediaService media,
        TerminalController terminal,
        PluginCardBoard pluginCards,
        PluginPageBoard pluginPages,
        PluginShellState shellState,
        PluginGlowBoard pluginGlow,
        PluginWidgetBoard pluginWidgets,
        FileShelf shelf,
        SettingsStore settingsStore,
        AppSettings settings,
        AgentBoard agents,
        Func<AgentEntry, bool> focusDetectedAgent,
        Notch.Core.Deadlines.DeadlineBoard deadlines,
        PluginPillBoard pluginPill)
    {
        InitializeComponent();
        _pluginPill = pluginPill;
        _pluginPill.Changed += OnPluginPillChanged;
        _agents = agents;
        _focusDetectedAgent = focusDetectedAgent;

        _activities = activities;
        _activities.Changed += OnActivitiesChanged;
        _media = media;
        _terminal = terminal;
        _pluginCards = pluginCards;
        _pluginPages = pluginPages;
        _shellState = shellState;
        _pluginGlow = pluginGlow;
        _pluginWidgets = pluginWidgets;
        _shelf = shelf;
        _settingsStore = settingsStore;
        _settings = settings;
        _glow = new GlowController(GlowLayer, GlowCore, GlowSpectrum) { Gain = GlowOutput.Gain(settings.GlowIntensity) };
        InitializeMedia();
        InitializeTerminal();
        InitializeWidgets();
        InitializePlugins();
        _pluginGlow.ActiveChanged += OnPluginGlowActiveChanged;
        InitializePages();
        InitializeShelf();
        InitializeKeyboard();
        InitializeAgents();
        RefreshLibrary();
        InitializeClipboard();
        InitializePalette();
        InitializeDeadlines(deadlines);
        InitializePillMotion();
        InitializeStepAside();
        _settings.PillSegments = PillInfo.Normalize(_settings.PillSegments);
        _settings.PillCentre = PillCentre.Normalize(_settings.PillCentre);
        _settings.Pages = NotchPages.Normalize(_settings.Pages);
        UpdateTabs();

        Shape idle = ShapeFor(NotchMode.Idle);
        _animator = new NotchAnimator(idle.Width, idle.Height, idle.Radius);
        _animator.Tuning = MotionTuning.For(settings.Motion, settings.AnimationSpeed);
        _animator.Frame += ApplyShape;
        _animator.Settled += OnShapeSettled;
        ApplyShape();

        // The bridge is the strip between a floating island and the screen edge; it counts as the island.
        foreach (FrameworkElement surface in new FrameworkElement[] { Island, EdgeBridge })
        {
            surface.MouseEnter += (_, _) => OnPointerEntered();
            surface.MouseLeave += (_, _) => OnPointerLeft();
            surface.MouseLeftButtonDown += OnIslandClicked;
        }

        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            if (!_hoverWantsExpanded && _expanded && PointerOverIsland())
            {
                return;
            }

            // The notch may have the keyboard (terminal, clipboard search, timer box); it goes back to
            // the window that had it, as when the hotkey closes the notch.
            bool handBack = !_hoverWantsExpanded && _expanded && IsActive && _lastOtherWindow != 0;
            SetExpanded(_hoverWantsExpanded);
            if (handBack)
            {
                OverlayWindow.SetForeground(_lastOtherWindow);
            }
        };
        _pointerWatch.Tick += (_, _) => WatchPointer();
        _housekeepingTimer.Tick += (_, _) => Housekeeping(periodic: true);
        _fullscreenRecheck.Tick += (_, _) =>
        {
            _fullscreenRecheck.Stop();
            Housekeeping(periodic: false);
        };

        // After the animator: laying out Home refreshes the island.
        InitializeHome();

        // Colours everything that is coloured in code, and does the first Refresh.
        ThemeManager.Changed += OnThemeChanged;
        OnThemeChanged();
        UpdateMediaCard();
    }

    private readonly record struct Shape(double Width, double Height, double Radius);

    /// <summary>The expanded notch's corner radius. Its corners are continuous, which look smaller than an arc of the same radius.</summary>
    private const double ExpandedRadius = 36;

    /// <summary>The narrowest the open notch may be, so its tabs and widgets fit; and the widest, the window's width less the glow.</summary>
    private const double MinOpenWidth = 600;
    private const double MaxOpenWidth = 920;

    /// <summary>The closed pill's width when the notch opened, which the open notch keeps; see <see cref="OpenWidth"/>.</summary>
    private double _openWidth = MinOpenWidth;

    /// <summary>
    /// How wide the open notch is, on every tab: as wide as the closed pill was when it opened, so opening only grows
    /// it downwards, never sideways. A narrower pill (the slim resting bar) opens to the narrowest width tabs fit in.
    /// </summary>
    private double OpenWidth => _openWidth;

    /// <summary>Takes the closed pill's resting width (not swollen under the pointer) as the open notch's width.</summary>
    private void TakeOpenWidth()
    {
        IReadOnlyList<Activity> activities = PillActivities();
        NotchMode closed = NotchModeResolver.Resolve(false, activities);
        double width = _aside && _infoWidth > 0 ? _infoWidth : RestingShapeFor(closed is NotchMode.Peek ? NotchMode.Compact : closed).Width;
        _openWidth = Math.Clamp(Math.Round(width), MinOpenWidth + NavigationWidth, MaxOpenWidth);
    }

    /// <summary>
    /// The Stats tab's height: two rows of cards, taller when the look's figures and padding are larger than the
    /// default ones (Design.xaml), so the charts under them keep their room.
    /// </summary>
    private double StatsTabHeight
    {
        get
        {
            double value = TryFindResource("CardValueFontSize") is double size ? size : 22;
            double padding = TryFindResource("CardPadding") is Thickness pad ? pad.Top + pad.Bottom : 22;
            double extra = Math.Max(0, ((value - 22) * 1.35) + (padding - 22));
            return Math.Ceiling(290 + (2 * extra));
        }
    }

    private Shape ShapeFor(NotchMode mode)
    {
        Shape shape = BaseShapeFor(mode);

        // The tabs' fixed heights were made for the row of tabs; other navigations take more room. Home measures its own.
        if (mode == NotchMode.Expanded && _tab != NotchTab.Home)
        {
            shape = shape with { Height = WithNavigation(shape.Height) };
        }

        return shape with { Radius = shape.Radius * ThemeManager.IslandRadiusScale };
    }

    /// <summary>The pointer is on the closed notch, which swells a little under it, the way a button answers a touch.</summary>
    private bool _lifted;

    private Shape BaseShapeFor(NotchMode mode)
    {
        Shape shape = RestingShapeFor(mode);
        if (_lifted && !_expanded && mode is NotchMode.Idle or NotchMode.Compact)
        {
            // In the taskbar the height is what the taskbar is laid out for; only the width gives.
            shape = shape with { Width = shape.Width + 10, Height = shape.Height + (_placement.AtBottom ? 0 : 2) };
        }

        return shape;
    }

    private Shape RestingShapeFor(NotchMode mode) => mode switch
    {
        NotchMode.Compact when _infoWidth > 0 && !_aside => new Shape(_infoWidth, CompactHeight, CompactHeight / 2),
        NotchMode.Compact => new Shape(CentreWidth(NotchMode.Compact, _pillActivity), CompactHeight, CompactHeight / 2),

        // With the info strip the resting notch is the strip itself, as tall as a live activity.
        NotchMode.Idle when IdleShowsStrip => new Shape(_infoWidth, CompactHeight, CompactHeight / 2),
        NotchMode.Peek => new Shape(380, PeekHeight, PeekHeight / 2),
        NotchMode.Expanded when _tab == NotchTab.Terminal => new Shape(OpenWidth, 540, ExpandedRadius),
        NotchMode.Expanded when _tab == NotchTab.Stats => new Shape(OpenWidth, StatsTabHeight, ExpandedRadius),
        NotchMode.Expanded when _tab == NotchTab.Shelf => new Shape(OpenWidth, ShelfTabHeight, ExpandedRadius),
        NotchMode.Expanded when _tab == NotchTab.Plugins => new Shape(OpenWidth, PluginsTabHeight, ExpandedRadius),
        NotchMode.Expanded when _tab == NotchTab.Clipboard => new Shape(OpenWidth, ClipboardTabHeight, ExpandedRadius),
        NotchMode.Expanded when _tab == NotchTab.Palette => new Shape(OpenWidth, PaletteTabHeight, ExpandedRadius),
        NotchMode.Expanded when _tab == NotchTab.Page => PageShape(),

        // Home is as tall as the widgets on it.
        NotchMode.Expanded => new Shape(OpenWidth, HomeHeight(), ExpandedRadius),
        _ => new Shape(_aside ? AsideWidth : 180, IdleHeight, IdleHeight / 2),
    };

    /// <summary>
    /// The room between a floating island and its edge. The slim bar over a window sits on the edge, clear of the tabs;
    /// it moves off it as it grows.
    /// </summary>
    private double EdgeGap => _placement.AtBottom
        ? _placement.EdgeGap
        : _placement.EdgeGap * Math.Clamp((Math.Max(IdleHeight, _animator.Height) - AsideHeight) / (10 - AsideHeight), 0, 1);

    // At the top of the screen the resting notch is a slim bar and a live activity a low pill, so they cover as
    // little as they can of what is there, such as a browser's tabs. In the taskbar they keep the height the
    // taskbar is laid out for (IslandPlacement.PillHeight).
    private double IdleHeight => _placement.AtBottom ? IslandPlacement.PillHeight : _aside ? AsideHeight : 10;

    private double CompactHeight => _placement.AtBottom ? IslandPlacement.PillHeight : 28;

    // A HUD (volume, Caps Lock, a toast) is a little taller than a live activity at the top; in the taskbar it
    // must not jump out of the height the taskbar is laid out for either.
    private double PeekHeight => _placement.AtBottom ? IslandPlacement.PillHeight : 38;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        OverlayWindow.ApplyOverlayStyles(_hwnd);
        HwndSource.FromHwnd(_hwnd).AddHook(WndProc);
        ApplyClipboardSetting();

        Reposition();
        RegisterOpenHotkey();
        RegisterPaletteHotkey();
        SyncPluginHotkeys();
        _housekeepingTimer.Start();

        // The periodic check alone would leave the notch over a game for up to a second after it starts.
        _foregroundWatcher = new ForegroundWatcher(() => Dispatcher.BeginInvoke(OnForegroundChanged));
    }

    private void OnForegroundChanged()
    {
        Housekeeping(periodic: false);
        _fullscreenRecheck.Stop();
        _fullscreenRecheck.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _activities.Changed -= OnActivitiesChanged;
        _media.Changed -= OnMediaChanged;
        _pluginCards.Changed -= OnPluginCardsChanged;
        _pluginPages.Changed -= OnPluginPagesChanged;
        _pluginGlow.ActiveChanged -= OnPluginGlowActiveChanged;
        _pluginWidgets.Changed -= OnPluginWidgetsChanged;
        _pluginPill.Changed -= OnPluginPillChanged;
        _shelf.Changed -= OnShelfChanged;
        ThemeManager.Changed -= OnThemeChanged;
        _mediaTimer.Stop();
        _glow.Dispose();
        _backdrop.Dispose();
        _hoverTimer.Stop();
        _pointerWatch.Stop();
        _housekeepingTimer.Stop();
        _fullscreenRecheck.Stop();
        _edgeWatch.Stop();
        _popUpEnd.Stop();
        _capsLockTimer.Stop();
        if (_hotkeyRegistered)
        {
            Keyboard.UnregisterHotkey(_hwnd, OpenHotkeyId);
        }

        if (_paletteHotkeyRegistered)
        {
            Keyboard.UnregisterHotkey(_hwnd, PaletteHotkeyId);
        }

        UnregisterPluginHotkeys();

        if (_clipboardRegistered)
        {
            ClipboardListener.Unregister(_hwnd);
        }

        _foregroundWatcher?.Dispose();
        base.OnClosed(e);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Keyboard.HotkeyMessage && wParam == OpenHotkeyId)
        {
            OnOpenHotkey();
            handled = true;
        }
        else if (msg == Keyboard.HotkeyMessage && wParam == PaletteHotkeyId)
        {
            TogglePalette();
            handled = true;
        }
        else if (msg == Keyboard.HotkeyMessage && OnPluginHotkey(wParam))
        {
            handled = true;
        }
        else if (msg == WM_MOUSEHWHEEL)
        {
            // The step is the signed high word; positive is to the right.
            handled = OnHorizontalWheel(unchecked((short)((long)wParam >> 16)));
        }
        else if (msg == ClipboardListener.UpdateMessage)
        {
            OnClipboardUpdate();
            handled = true;
        }
        else if (msg is WM_DISPLAYCHANGE or WM_DPICHANGED)
        {
            // Let WPF finish its own DPI handling before measuring against the new layout.
            _displays = null;
            Dispatcher.BeginInvoke(Reposition, DispatcherPriority.Background);
        }
        else if (msg == WM_SETTINGCHANGE)
        {
            // The work area, and with it the taskbar's height, may have changed.
            _displays = null;

            // Windows sends this for many settings, the app theme and the taskbar's size among them.
            if (_settings.Theme == NotchTheme.System)
            {
                Dispatcher.BeginInvoke(() => ThemeManager.Apply(_settings), DispatcherPriority.Background);
            }

            if (_placement.AtBottom)
            {
                Dispatcher.BeginInvoke(Reposition, DispatcherPriority.Background);
            }
        }

        return 0;
    }

    /// <summary>Recolours what the theme brushes do not reach.</summary>
    private void OnThemeChanged()
    {
        (System.Text.Json.Nodes.JsonObject Palette, System.Drawing.Color? Background)? look = ThemeManager.TerminalPalette();
        _terminal.Bridge.SetTheme(ThemeManager.IsLight, look?.Palette, look?.Background);
        ApplyWidgetColors();
        UpdatePluginCards();
        RefreshHomeViews();
        ShowPageFigures();
        BakeMediaWash();
        InvalidateHomeHeight();

        // The rim is read once per look; draw the outline again with the new one.
        _rimThickness = TryFindResource("IslandBorderThickness") is Thickness thickness ? thickness.Left : 0;
        _outlineDrawn = default;
        ApplyShape();

        // The look may draw the tabs another way, lay Home out another way, or colour its tiles.
        ApplyNavigation();
        LayoutHome();
    }

    /// <summary>True while restarting the app would interrupt something: the notch is open, a terminal session exists, or a timer is counting.</summary>
    /// <summary>Whether restarting would close terminal sessions.</summary>
    public bool HasTerminalSessions => _terminal.Sessions.Count > 0;

    public bool IsBusy =>
        _expanded
        || _terminal.Sessions.Count > 0
        || _countdown.State is CountdownState.Running or CountdownState.Paused;

    /// <summary>True while a game or other fullscreen app has the notch taken off the screen.</summary>
    public bool IsHiddenForFullscreen => _hiddenForFullscreen;

    /// <summary>Re-reads the settings object after the user saved changes.</summary>
    public void ApplySettings()
    {
        ThemeManager.Apply(_settings);
        _displays = null;
        Reposition();
        RegisterOpenHotkey();
        RegisterPaletteHotkey();
        ApplyClipboardSetting();
        Housekeeping(periodic: false);
        RefreshCalendar();
        ShowTimerPresets();
        ShowTerminalLaunchers();

        ResetInfoStrip();
        _settings.Pages = NotchPages.Normalize(_settings.Pages);
        UpdateTabs();
        _animator.Tuning = MotionTuning.For(_settings.Motion, _settings.AnimationSpeed);

        // Switching the pill's deadline back on, or a new threshold, publishes it afresh.
        _deadlineShown = null;
        UpdateDeadlines();
        RefreshHomeViews();
        HomeContentChanged();
        _glow.Gain = GlowOutput.Gain(_settings.GlowIntensity);
        ApplyShape();
        Refresh();
    }

    /// <summary>
    /// Every repaint of a transparent window copies the whole window, so it stays only as big
    /// as the pill needs and grows just before the notch expands. This keeps glow animations cheap.
    /// </summary>
    private void SetLargeWindow(bool large)
    {
        if (_largeWindow != large)
        {
            _largeWindow = large;
            HoverTrace.Write($"window large={large}");
            if (_hwnd != 0)
            {
                Reposition();
            }
        }
    }

    /// <summary>
    /// Pins the window to the chosen display, in physical pixels: centred on the top edge, or in
    /// the bottom-left corner when the island lives in the taskbar.
    /// </summary>
    private void Reposition()
    {
        // The saved display may have been unplugged since; fall back to the primary one.
        IReadOnlyList<DisplayInfo> displays = _displays ??= Displays.GetAll();
        DisplayInfo display = (_displayOverride ?? _settings.DisplayIndex) is { } index && index >= 0 && index < displays.Count
            ? displays[index]
            : displays.FirstOrDefault(d => d.IsPrimary) ?? displays.FirstOrDefault() ?? Displays.GetPrimary();
        if (display != _display)
        {
            // Home's tallest height depends on the display's.
            InvalidateHomeHeight();
        }

        _display = display;

        // An auto-hiding taskbar takes no room from the work area; assume the usual height then.
        double taskbar = (display.Bounds.Bottom - display.WorkArea.Bottom) / display.Scale;
        var placement = new IslandPlacement(
            _positionOverride ?? _settings.Position,
            _styleOverride ?? _settings.Style,
            taskbar > 0 ? taskbar : IslandPlacement.DefaultTaskbarHeight);
        if (placement != _placement)
        {
            _placement = placement;
            ApplyPlacement();

            // The resting and compact heights depend on where the notch sits.
            Refresh();
        }

        // At the bottom the window would have to grow upwards, moving its top edge, and the
        // frame drawn before the resize would show in the wrong place. It stays large there.
        Size size = _largeWindow || placement.AtBottom ? LargeWindowSize : SmallWindowSize;
        int width = (int)Math.Round(size.Width * display.Scale);
        int height = (int)Math.Round(size.Height * display.Scale);
        PixelRect target;
        if (placement.AtBottom)
        {
            target = new PixelRect(display.Bounds.Left, display.Bounds.Bottom - height, display.Bounds.Left + width, display.Bounds.Bottom);
        }
        else
        {
            int left = display.Bounds.Left + ((display.Bounds.Width - width) / 2);
            target = new PixelRect(left, display.Bounds.Top, left + width, display.Bounds.Top + height);
        }

        if (OverlayWindow.GetBounds(_hwnd) != target)
        {
            OverlayWindow.SetBounds(_hwnd, target);
        }

        _windowBounds = target;
        SyncBackdrop();
    }

    /// <summary>Anchors the island, its glow and its content to the edge the placement puts them on.</summary>
    private void ApplyPlacement()
    {
        bool bottom = _placement.AtBottom;
        HorizontalAlignment horizontal = bottom ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        VerticalAlignment vertical = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        foreach (FrameworkElement element in new FrameworkElement[] { Island, EdgeBridge, GlowSpectrum, GlowLayer, GlowCore })
        {
            element.HorizontalAlignment = horizontal;
            element.VerticalAlignment = vertical;
        }

        double gap = _placement.EdgeGap;
        double inset = bottom ? IslandPlacement.SideInset : 0;
        Island.Margin = bottom ? new Thickness(inset, 0, 0, gap) : new Thickness(0, EdgeGap, 0, 0);
        EdgeBridge.Margin = new Thickness(inset, 0, 0, 0);
        EdgeBridge.Height = gap;
        EdgeBridge.Visibility = gap > 0 ? Visibility.Visible : Visibility.Collapsed;

        // The content keeps its place while the island grows away from its edge: downwards and
        // to both sides at the top, upwards and to the right in the taskbar.
        ExpandedLayer.HorizontalAlignment = horizontal;
        ExpandedLayer.VerticalAlignment = vertical;
        ExpandedLayer.Margin = bottom ? new Thickness(18, 0, 0, 18) : new Thickness(0, 14, 0, 0);
        ApplyNavigation();

        ApplyShape();
    }

    /// <param name="periodic">
    /// The once-a-second tick, rather than a change of foreground window or of settings, which need an answer now.
    /// </param>
    private void Housekeeping(bool periodic)
    {
        if (_display is null)
        {
            return;
        }

        // The tick waits for the island to come to rest, so it takes no frames from the animation.
        // Not while a fullscreen app has it hidden: a hidden window may get no frames, so the animation would never end,
        // and this tick is what brings the notch back.
        if (periodic && _animator.IsRunning && !_hiddenForFullscreen)
        {
            _housekeepingDeferred = true;
            return;
        }

        _housekeepingDeferred = false;
        NoteForegroundWindow();
        TickPluginClocks();
        TickInfoStrip();

        // A game coming up is caught at once by the foreground watcher (OnForegroundChanged); the tick only has to
        // catch one that went fullscreen later, so every other second is enough.
        if (!periodic || _housekeepingTicks++ % 2 == 0)
        {
            // Not while the user is typing into the notch: then it is the foreground window, by their choice.
            // Nor in the middle of a drag out of it, which may well end on a fullscreen app.
            bool fullscreen = _settings.HideInFullscreen && !KeyboardInUse && !_dragOutActive && FullscreenDetector.IsFullscreenAppOn(_display, _hwnd);
            SetHiddenForFullscreen(fullscreen);
        }

        if (!_hiddenForFullscreen)
        {
            CheckWindowsUnder();
        }

        if (!_hiddenForFullscreen && SomethingAbove())
        {
            OverlayWindow.BringToTop(_hwnd);
            _backdrop.Restack(_hwnd);
        }

        // Catches a shrink that was put off because the pointer was resting on the pill.
        if (!_animator.IsRunning)
        {
            ShrinkWindowWhenClear();
        }
    }

    /// <summary>
    /// Whether a visible window has come above the notch's: another always-on-top window, or the taskbar after a
    /// click on it. Moving the window to the top when nothing is above it would only cost Windows a z-order change.
    /// </summary>
    private bool SomethingAbove()
    {
        nint above = GetWindow(_hwnd, GW_HWNDPREV);

        // A window shown above can sit behind many hidden ones (menus, tooltips); a bounded walk is enough.
        for (int i = 0; above != 0 && i < 256; i++)
        {
            if (IsWindowVisible(above))
            {
                return true;
            }

            above = GetWindow(above, GW_HWNDPREV);
        }

        // The walk ended before the top was reached, so nobody knows: going to the top again is the safe answer.
        return above != 0;
    }

    private const uint GW_HWNDPREV = 3;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd, uint command);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);

    /// <summary>The island has come to rest: what was put off while it moved runs now.</summary>
    private void OnShapeSettled()
    {
        ShrinkWindowWhenClear();
        if (_housekeepingDeferred)
        {
            Housekeeping(periodic: true);
        }

        if (_homeContentPending)
        {
            _homeContentPending = false;
            HomeContentChanged();
        }

        if (_afterSettle.Count > 0)
        {
            Action[] work = [.. _afterSettle];
            _afterSettle.Clear();
            foreach (Action action in work)
            {
                action();
            }
        }
    }

    /// <summary>Runs <paramref name="action"/> once the island is at rest: now, after this frame, or when the animation ends.</summary>
    private void WhenShapeSettled(Action action)
    {
        if (_animator.IsRunning)
        {
            _afterSettle.Add(action);
        }
        else
        {
            // Asked again then: this may be called just before the island is sent on its way.
            Dispatcher.BeginInvoke(() =>
            {
                if (_animator.IsRunning)
                {
                    _afterSettle.Add(action);
                }
                else
                {
                    action();
                }
            }, DispatcherPriority.ContextIdle);
        }
    }

    /// <summary>
    /// Takes the whole window off the screen while a fullscreen app shows on this display, so
    /// nothing of the notch, not even a HUD or its glow, is drawn over a game, and no
    /// always-on-top window sits above it.
    /// </summary>
    private void SetHiddenForFullscreen(bool hidden)
    {
        if (_hiddenForFullscreen == hidden)
        {
            return;
        }

        _hiddenForFullscreen = hidden;
        HoverTrace.Write($"hidden for fullscreen={hidden}");
        if (hidden)
        {
            _hoverTimer.Stop();
            SetExpanded(false);
            Hide();
            SyncBackdrop();

            // A hidden window draws nothing, but the glow's timer and the pill's endless animations would keep
            // running for it. Refresh starts them again when the notch comes back.
            _glow.HideNow();
            StopPillAnimations();
            RunPillEffect(null);
        }
        else
        {
            // ShowActivated is off, so coming back does not take the keyboard.
            Show();
            Reposition();

            // First, so what came in meanwhile is shown over the window under the notch and not taken as seen.
            CheckWindowsUnder();
            RefreshNow();
        }
    }

    /// <summary>Returns the window to its small size once the notch is closed and the pointer is off it.</summary>
    private void ShrinkWindowWhenClear()
    {
        if (!_expanded && _largeWindow && !PointerOverIsland())
        {
            SetLargeWindow(false);
        }
    }

    /// <summary>
    /// Whether the pointer is on the island, judged by where both are on screen. Mouse events
    /// alone are not reliable here: resizing the window, or the terminal's own child window,
    /// makes WPF report a leave while the pointer is still on the notch.
    /// </summary>
    private bool PointerOverIsland()
    {
        if (_display is not { } display || OverlayWindow.GetCursorPosition() is not { } cursor)
        {
            return Island.IsMouseOver;
        }

        return _placement.Contains(
            display.Bounds.Left,
            display.Bounds.Top,
            display.Bounds.Right,
            display.Bounds.Bottom,
            display.Scale,
            _animator.Width,
            _animator.Height,
            cursor.X,
            cursor.Y,
            HoverMargin);
    }

    /// <summary>
    /// Runs while the notch is open. Closes it once the pointer has really left, including when
    /// WPF never reported that, and calls off a close when the pointer is back.
    /// </summary>
    private void WatchPointer()
    {
        // A press, not a held button, so a button already down when the notch opened does not count.
        bool buttonDown = OverlayWindow.IsAnyMouseButtonDown();
        bool pressed = buttonDown && !_mouseWasDown;
        _mouseWasDown = buttonDown;

        bool closePending = _hoverTimer.IsEnabled && !_hoverWantsExpanded;
        bool over = PointerOverIsland();
        if (!over && pressed && !_pinnedOpen && (_hotkeyHold || KeyboardInUse || HomeSheetOpen))
        {
            // The notch never saw this click, so no Deactivated either: it was opened without the
            // keyboard, or the window clicked does not take focus.
            HoverTrace.Write("watch: clicked elsewhere");
            CloseForClickAway();
            return;
        }

        if (over)
        {
            // From here on the pointer is in charge again: leaving closes the notch as usual.
            _hotkeyHold = false;
            if (closePending)
            {
                HoverTrace.Write("watch: close cancelled");
                _hoverTimer.Stop();
            }
        }
        else if (!closePending && !_pinnedOpen && !HoldOpen)
        {
            HoverTrace.Write("watch: pointer left");
            ScheduleExpanded(false, CloseDelay);
        }
    }

    private void OnActivitiesChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(Refresh);

    private void OnPointerEntered()
    {
        HoverTrace.Write("enter");

        // Over a window the slim bar opens by resting on it (WatchEdge); it only hears the pointer while files may be dragged to it.
        if (_clickThrough)
        {
            return;
        }

        if (!_lifted)
        {
            _lifted = true;
            Refresh();
        }

        // Entering also cancels a pending close, which matters even when hover-to-open is off.
        if (_settings.ExpandOnHover || _expanded)
        {
            // The window grows now, during the open delay, rather than in the first frame of opening.
            if (_settings.ExpandOnHover && !_expanded)
            {
                SetLargeWindow(true);
            }

            // What came up over a window goes away by itself, so passing over it to a tab must not open it.
            ScheduleExpanded(true, _aside && !_expanded ? EdgeDwell.Rest : OpenDelay);
        }
    }

    private void OnPointerLeft()
    {
        // WPF also reports a leave when the window is resized under a pointer that has not
        // moved, so the pointer's real position decides.
        bool over = PointerOverIsland();
        HoverTrace.Write($"leave over={over}");
        if (!over)
        {
            if (_lifted)
            {
                _lifted = false;
                Refresh();
            }

            ScheduleExpanded(false, CloseDelay);
        }
    }

    private void OnIslandClicked(object sender, MouseButtonEventArgs e)
    {
        _hoverTimer.Stop();

        // A plugin's activity may say which of its pages a click on the pill opens.
        Activity? clicked = !_expanded ? _pillActivity : DateTime.UtcNow - _expandedAt < PillClickGrace ? _pillAtExpand : null;
        if (clicked?.Tier == ActivityTier.Glance)
        {
            // Each glance item is its own plugin's: the one clicked decides.
            clicked = GlanceItemAt(e);
        }

        if (clicked?.OpensPage is { } page && OpenPluginPage(page))
        {
            _pillAtExpand = null;
        }

        SetExpanded(true);
    }

    /// <summary>
    /// Something keeps the notch open although the pointer is not on it: a file is being dragged
    /// out of it, a menu of its own is showing, a hotkey opened it, or a Home widget is being moved
    /// or set up. Having the keyboard does not: the notch closes when the pointer leaves, and gives
    /// the keyboard back.
    /// </summary>
    private bool HoldOpen => _dragOutActive || _shelfMenuOpen || _folderMenuOpen || _hotkeyHold || _homeDrag is not null || HomeSheetOpen;

    /// <summary>Closes the notch because the user clicked another window, unless a menu or drag of its own is what they are using.</summary>
    private void CloseForClickAway()
    {
        if (PointerOverIsland() || _dragOutActive || _shelfMenuOpen || _folderMenuOpen)
        {
            return;
        }

        // A pending open from a pass over the island must not bring it back.
        _hoverTimer.Stop();
        _hotkeyHold = false;
        SetExpanded(false);
    }

    private void ScheduleExpanded(bool expanded, TimeSpan delay)
    {
        if (!expanded && HoldOpen)
        {
            return;
        }

        _hoverWantsExpanded = expanded;
        _hoverTimer.Stop();
        _hoverTimer.Interval = delay;
        _hoverTimer.Start();
    }

    /// <summary>
    /// Puts the notch on a display of this run's choosing without changing the saved setting
    /// (<c>--display=</c>, for development: keeps a debug build off an installed copy's screen).
    /// </summary>
    /// <param name="index">An index into the system's display list, like <see cref="AppSettings.DisplayIndex"/>.</param>
    public void UseDisplay(int index)
    {
        _displayOverride = index;
        if (_hwnd != 0)
        {
            Reposition();
        }
    }

    /// <summary>Shows a style and position for this run without changing the saved settings (<c>--style=</c> and <c>--position=</c>, for development).</summary>
    public void UseAppearance(NotchStyle? style, NotchPosition? position)
    {
        _styleOverride = style ?? _styleOverride;
        _positionOverride = position ?? _positionOverride;
        if (_hwnd != 0)
        {
            Reposition();
        }
    }

    /// <summary>Keeps the notch expanded regardless of the pointer (<c>--pin-open</c>, for development).</summary>
    public void PinOpen()
    {
        _pinnedOpen = true;
        SetExpanded(true);
    }

    private void SetExpanded(bool expanded)
    {
        expanded |= _pinnedOpen;
        if (_expanded != expanded)
        {
            _expanded = expanded;
            HoverTrace.Write($"expanded={expanded}");
            if (expanded)
            {
                // Before _expanded is set: the closed shape is worked out as the pill rests now.
                _expanded = false;
                TakeOpenWidth();
                _expanded = true;

                // Home's widgets may have changed while it was closed, without measuring themselves again.
                InvalidateHomeHeight();
                _pillAtExpand = _pillActivity;
                _expandedAt = DateTime.UtcNow;
                UpdateCalendar();
                PruneShelf();
                _mouseWasDown = OverlayWindow.IsAnyMouseButtonDown();
                _pointerWatch.Start();
                ShowNewApprovals();
            }
            else
            {
                _pointerWatch.Stop();
                _hotkeyHold = false;
                _pageViewKeyboard = false;
                SetTimerEntryOpen(false);
                LeaveHomeEditing();
            }

            // At once rather than with the next batch: what follows works with the layers as they now show.
            RefreshNow();
            UpdateKeyboardInteraction();
            UpdateStatsTimer();
        }
    }

    /// <summary>Tells plugins what the notch is showing, which they read through IPluginShell.</summary>
    private void PublishShellState() => _shellState.Update(
        _expanded,
        _tab == NotchTab.Page ? _pageKey : null,
        _tab == NotchTab.Plugins,
        !ThemeManager.IsLight,
        GlowColor.FromName(_settings.AccentColor),
        _tab == NotchTab.Home ? HomePluginCards() : null);

    /// <summary>The plugin cards placed on Home, by plugin and card id.</summary>
    private List<(string PluginId, string CardId)> HomePluginCards() =>
    [
        .. HomeWidgets
            .Where(w => w.Kind == WidgetKinds.Plugin)
            .Select(w => w.Option("card"))
            .Where(key => key.IndexOf('/') > 0)
            .Select(key => (key[..key.IndexOf('/')], key[(key.IndexOf('/') + 1)..])),
    ];

    /// <summary>
    /// Brings the island up to date with the activities, the mode and the tab, after this piece of work is done.
    /// Several changes often come together (settings applied, a burst of activity events, a widget and the layout it
    /// belongs to); they are drawn with one refresh rather than one each, which matters as one refresh may measure
    /// Home. It runs before the next frame is drawn, so nothing is seen in between. <see cref="RefreshNow"/> is for
    /// a caller that goes on to use what it sets up.
    /// </summary>
    private void Refresh()
    {
        if (_refreshPending)
        {
            return;
        }

        _refreshPending = true;
        Dispatcher.BeginInvoke(() =>
        {
            if (_refreshPending)
            {
                RefreshNow();
            }
        }, DispatcherPriority.Normal);
    }

    private void RefreshNow()
    {
        _refreshPending = false;
        PublishShellState();
        IReadOnlyList<Activity> activities = PillActivities();
        NotchMode mode = NotchModeResolver.Resolve(_expanded, activities);

        if (mode == NotchMode.Expanded)
        {
            SetLargeWindow(true);
        }

        _pillActivity = activities.Count > 0 ? activities[0] : null;
        ApplyStepAside(mode);

        // Before the shape: a row of glance items is as wide as what it holds.
        if (activities.Count > 0)
        {
            FillPill(activities[0], activities);
        }

        // Then the info strip, around what the pill shows, and with it the pill's width.
        ArrangeInfoStrip(mode, _pillActivity, CentreWidth(mode, _pillActivity));

        // A compact page that changed is measured first, so the island is sent to its new height once, not re-aimed.
        if (mode == NotchMode.Expanded)
        {
            FitCompactPageNow();
        }

        Shape shape = ShapeFor(mode);

        // Asking for the shape it is already going to would only start the animator for nothing.
        if (shape != _shapeTarget)
        {
            _shapeTarget = shape;
            _animator.AnimateTo(shape.Width, shape.Height, shape.Radius);
        }

        // The glow layers were left alone while the notch was open; bring them back to the island.
        if (mode != NotchMode.Expanded && _glowStale)
        {
            ApplyShape();
        }

        // The content keeps a fixed size per tab; the island grows or shrinks around it. Measuring Home is a
        // layout pass, so it is only done while expanded, not for every activity change in the pill.
        if (mode == NotchMode.Expanded)
        {
            ExpandedLayer.Width = shape.Width - 36;
            ExpandedLayer.Height = shape.Height - 32;
        }
        UpdateMediaTimer();

        // No glow while expanded: the halo around the large panel would swallow clicks meant
        // for the windows next to it, including the click that closes the notch.
        bool glowing = mode is NotchMode.Compact or NotchMode.Peek && _settings.GlowEffects;
        Activity? lit = glowing && activities.Count > 0 && activities[0].Tier != ActivityTier.Glance ? activities[0] : null;

        // The slim bar over a window keeps the glow of what still needs the user.
        if (_aside && mode == NotchMode.Idle && _settings.GlowEffects)
        {
            lit = _stepAside.Waiting;
        }

        // A plugin may also light the plain pill, which no activity does.
        _pluginGlowAllowed = !_aside && mode is not NotchMode.Expanded && _settings.GlowEffects;
        _glow.Allow(_pluginGlowAllowed ? _pluginGlow : null);
        // Music with album art glows in the art's colours: its overall accent, drifting into the accent of its right half.
        bool artGlow = lit?.Id == MediaActivityPublisher.ActivityId && lit.Image is not null && _artAccent is not null;
        Glow? shown = artGlow && lit!.Glow is { } media
            ? media with { Accent = _artSecondAccent ?? _artAccent, Motion = GlowMotion.Drift, Period = 8 }
            : lit?.Glow;
        if (mode == NotchMode.Expanded || _hiddenForFullscreen)
        {
            // Out at once: a fade would keep redrawing the glow's blurs on every frame of the island's growth,
            // and the panel covers it within a few of them anyway.
            _glow.HideNow();
        }
        else
        {
            _glow.Show(shown, artGlow ? _artAccent : null);
        }

        bool pill = mode is NotchMode.Compact or NotchMode.Peek || (mode is NotchMode.Idle && IdleShowsStrip);
        // The glance row changes as its items do, but it is one thing in the pill: it does not fade out and in for each.
        string pillKey = !pill ? "" : activities.Count == 0 ? "strip" : activities[0].Tier == ActivityTier.Glance ? "glance" : activities[0].Id;
        // With the info strip showing before and after, only the activity in the middle changes: the strip stays put
        // and the new activity makes its own entrance, rather than the whole pill blinking out and back.
        bool hasStrip = pill && InfoLeft.Visibility == Visibility.Visible;
        bool stripStays = hasStrip && _pillHadStrip;
        _pillHadStrip = hasStrip;
        Fade(CompactLayer, CompactScale, pill, pillKey != _pillKey && !stripStays, FadeInDelay);
        if (pill && pillKey != _pillKey)
        {
            PlayPillEntrance(activities.Count > 0 ? activities[0] : null);
        }

        RunPillEffect(pill && !_hiddenForFullscreen && activities.Count > 0 ? activities[0] : null);
        bool opening = mode is NotchMode.Expanded && ExpandedLayer.Visibility != Visibility.Visible;
        Fade(ExpandedLayer, ExpandedScale, mode is NotchMode.Expanded, false, ExpandFadeInDelay);
        if (opening)
        {
            RevealExpandedContent();
        }

        _pillKey = pillKey;
        if (!pill || _hiddenForFullscreen)
        {
            StopPillAnimations();
        }
        ExpandedLayer.IsHitTestVisible = mode is NotchMode.Expanded;
    }

    // A plugin started or stopped drawing the glow; the controller only looks for its frames while it runs.
    private void OnPluginGlowActiveChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => _glow.Allow(_pluginGlowAllowed ? _pluginGlow : null));

    private string _pillKey = "";

    /// <summary>The info strip showed in the pill last time; see Refresh.</summary>
    private bool _pillHadStrip;

    /// <summary>The layers last asked to show, so a fade-out that finishes late does not hide one that came back.</summary>
    private static readonly HashSet<UIElement> FadingIn = [];

    /// <summary>
    /// Hides or shows a layer. Content leaves at once, shrinking a touch and going soft, and comes in, from slightly
    /// smaller and out of focus, once the island has mostly reached its new size, so it is never squeezed by it.
    /// The open panel only fades and scales: blurring the whole large layer took the processor, frame after frame,
    /// in a layered window, while the pill is small enough to keep its focus pull.
    /// <paramref name="again"/> fades content that is already showing out and back in, for a new activity taking the pill.
    /// The motion style (Settings > Appearance) sets how long, how soft and how far.
    /// </summary>
    private void Fade(UIElement element, ScaleTransform scale, bool visible, bool again, TimeSpan delay)
    {
        MotionTuning tuning = _animator.Tuning;
        TimeSpan Scaled(TimeSpan t) => TimeSpan.FromMilliseconds(t.TotalMilliseconds * tuning.FadeScale);
        delay = Scaled(delay);
        TimeSpan fade = Scaled(FadeDuration.TimeSpan);
        double blur = ReferenceEquals(element, ExpandedLayer) ? 0 : tuning.ContentBlur;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (!visible)
        {
            if (element.Visibility != Visibility.Visible)
            {
                return;
            }

            // Once faded out the layer is hidden: at opacity 0 it would still be drawn, and what is in it
            // (a scrolling title, the terminal's browser) would keep running. Hidden keeps its layout.
            TimeSpan out_ = Scaled(TimeSpan.FromMilliseconds(130));
            var leave = new DoubleAnimation(0, out_) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
            leave.Completed += (_, _) =>
            {
                if (!FadingIn.Contains(element))
                {
                    element.Visibility = Visibility.Hidden;
                    element.Effect = null;
                }
            };
            FadingIn.Remove(element);
            element.BeginAnimation(OpacityProperty, leave);
            var shrink = new DoubleAnimation(0.96, out_) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
            Soften(element, blur, 0, out_, TimeSpan.Zero, clearAfter: false);
            return;
        }

        // Already asked to show and not since asked to hide: it is fading in, or in. Starting the fade again
        // would pull a layer half way in back to nothing, as a refresh during the fade used to.
        bool shown = !FadingIn.Add(element) && element.Visibility == Visibility.Visible;
        if (element.Visibility != Visibility.Visible)
        {
            element.Opacity = 0;
            element.Visibility = Visibility.Visible;
            again = true;
        }

        if (shown && !again)
        {
            return;
        }

        var opacity = new DoubleAnimationUsingKeyFrames { Duration = delay + fade };
        opacity.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(Math.Min(60, delay.TotalMilliseconds)))));
        opacity.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(delay)));
        opacity.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(delay + fade), ease));
        element.BeginAnimation(OpacityProperty, opacity);

        var grow = new DoubleAnimation(0.92, 1, fade) { BeginTime = delay, EasingFunction = ease };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        Soften(element, blur, blur, fade, delay, clearAfter: true);
    }

    /// <summary>
    /// Blurs a layer for the length of a fade: from <paramref name="from"/> to nothing as it comes in, or from nothing
    /// to <paramref name="to"/> as it leaves. The effect is taken off afterwards; a layered window draws effects on
    /// the processor, so it must not stay on.
    /// </summary>
    private static void Soften(UIElement element, double from, double to, TimeSpan duration, TimeSpan delay, bool clearAfter)
    {
        if (from <= 0 && to <= 0)
        {
            element.Effect = null;
            return;
        }

        // One blur per layer, used again for every fade rather than made anew each time.
        if (!SoftBlurs.TryGetValue(element, out SoftBlur? soft))
        {
            soft = new SoftBlur();
            SoftBlurs.Add(element, soft);
        }

        System.Windows.Media.Effects.BlurEffect blur = soft.Effect;
        int fade = ++soft.Fade;
        blur.BeginAnimation(System.Windows.Media.Effects.BlurEffect.RadiusProperty, null);
        blur.Radius = clearAfter ? from : 0;
        element.Effect = blur;
        var animation = clearAfter
            ? new DoubleAnimation(from, 0, duration) { BeginTime = delay, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }
            : new DoubleAnimation(0, to, duration);
        if (clearAfter)
        {
            animation.Completed += (_, _) =>
            {
                // Only the latest fade takes the blur off; an earlier one replaced by it has no say.
                if (fade == soft.Fade && ReferenceEquals(element.Effect, blur))
                {
                    element.Effect = null;
                }
            };
        }

        blur.BeginAnimation(System.Windows.Media.Effects.BlurEffect.RadiusProperty, animation);
    }

    private sealed class SoftBlur
    {
        public System.Windows.Media.Effects.BlurEffect Effect { get; } = new() { RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };

        /// <summary>Counts the fades that used the blur, so only the last one clears it.</summary>
        public int Fade { get; set; }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, SoftBlur> SoftBlurs = new();

    /// <summary>
    /// As the notch opens, its tab row comes in with the island and what is under it follows a beat later, rising
    /// into place, so the content reads as unfolding rather than appearing.
    /// </summary>
    private void RevealExpandedContent()
    {
        MotionTuning tuning = _animator.Tuning;
        if (tuning.ContentRise <= 0)
        {
            return;
        }

        TimeSpan delay = TimeSpan.FromMilliseconds((ExpandFadeInDelay.TotalMilliseconds + 70) * tuning.FadeScale);
        TimeSpan length = TimeSpan.FromMilliseconds(300 * tuning.FadeScale);
        foreach (UIElement child in ExpandedLayer.Children)
        {
            if (System.Windows.Controls.Grid.GetRow(child) != 1 || child.Visibility != Visibility.Visible)
            {
                continue;
            }

            if (child.RenderTransform is not TranslateTransform rise || rise.IsFrozen)
            {
                rise = new TranslateTransform();
                child.RenderTransform = rise;
            }

            var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
            rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(tuning.ContentRise, 0, length) { BeginTime = delay, EasingFunction = ease, FillBehavior = FillBehavior.Stop });
            var opacity = new DoubleAnimationUsingKeyFrames { Duration = delay + length, FillBehavior = FillBehavior.Stop };
            opacity.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            opacity.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(delay)));
            opacity.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(delay + length), ease));
            child.BeginAnimation(OpacityProperty, opacity);
        }
    }

    /// <summary>
    /// Puts the blur of a glass look under the island where it is on screen, or takes it away when the look is
    /// not glass, the blur is switched off or the notch is hidden.
    /// </summary>
    private void SyncBackdrop()
    {
        if (_hwnd == 0 || _display is null || _hiddenForFullscreen || !IsVisible || !ThemeManager.IsGlass || !_settings.BlurBehindGlass)
        {
            _backdrop.Hide();
            return;
        }

        // Where the island sits in the window, as ApplyPlacement lays it out: centred on the top edge, or
        // in the bottom-left corner in the taskbar, the edge gap away from the screen edge.
        double scale = _display.Scale;
        PixelRect window = _windowBounds;
        int width = (int)Math.Round(Island.Width * scale);
        int height = (int)Math.Round(Island.Height * scale);

        // Too thin for a blur to be seen, and it sits over a window's tabs.
        if (_aside && Island.Height <= AsideHeight + 1)
        {
            _backdrop.Hide();
            return;
        }

        int gap = (int)Math.Round(EdgeGap * scale);
        int left = _placement.AtBottom
            ? window.Left + (int)Math.Round(IslandPlacement.SideInset * scale)
            : window.Left + ((window.Width - width) / 2);
        int top = _placement.AtBottom ? window.Bottom - gap - height : window.Top + gap;
        FlushEdge edge = _placement.Floating ? FlushEdge.None : _placement.AtBottom ? FlushEdge.Bottom : FlushEdge.Top;
        _backdrop.Show(_hwnd, new PixelRect(left, top, left + width, top + height), (int)Math.Round(_islandRadius * scale), edge);
    }

    private void ApplyShape()
    {
        double width = Math.Max(0, _animator.Width);
        // The springs overshoot, which reads well when the island grows but would sink it below its resting
        // height (and under the notch's shoulders) as it shrinks back; it stops at the resting height instead.
        double height = Math.Max(IdleHeight, _animator.Height);

        // Never rounder than a capsule: the corners can lag the height a little as the island shrinks.
        double radius = Math.Clamp(_animator.Radius, 0, Math.Min(width, height) / 2);

        Island.Width = width;
        Island.Height = height;
        if (_placement is { Floating: true, AtBottom: false } && Math.Abs(Island.Margin.Top - EdgeGap) > 0.01)
        {
            Island.Margin = new Thickness(0, EdgeGap, 0, 0);
        }

        EdgeBridge.Width = width;

        bool bottom = _placement.AtBottom;
        bool floating = _placement.Floating;

        // No glow shows while the notch is open (Refresh puts it out), so its layers, each with a blur, are not
        // resized with every frame of the island; they catch up once it closes.
        if (_expanded)
        {
            _glowStale = true;
        }
        else
        {
            _glowStale = false;
            ApplyGlowShape(width, height, radius, bottom, floating);
        }

        // Continuous corners, square on the side a notch has against the screen edge.
        bool roundTop = floating || bottom;
        bool roundBottom = floating || !bottom;
        _islandRadius = radius;

        // The outline is built again only when the shape changed: Refresh and placement changes call this as well.
        double rim = _rimThickness;
        var outlineKey = (width, height, radius, roundTop, roundBottom, rim, floating, bottom);
        if (outlineKey != _outlineDrawn)
        {
            _outlineDrawn = outlineKey;
            Island.Clip = IslandOutline.Build(new Rect(0, 0, width, height), radius, roundTop, roundBottom);

            // The rim follows the same outline. Against the screen edge it reaches past it, so a notch has no line there.
            IslandRim.Visibility = rim > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (rim > 0)
            {
                double past = (2 * rim) + 1;
                Rect outline = floating ? new Rect(0, 0, width, height)
                    : bottom ? new Rect(0, 0, width, height + past)
                    : new Rect(0, -past, width, height + past);
                IslandRim.StrokeThickness = 2 * rim;
                IslandRim.Data = IslandOutline.Build(outline, radius, roundTop, roundBottom);
            }
        }

        SyncBackdrop();

        // The shoulders are moved, not laid out again: a transform does not ask the window for a layout pass.
        // The slim bar over a window is thinner than they are.
        Visibility shoulders = floating || bottom || height < 9.5 ? Visibility.Collapsed : Visibility.Visible;
        ShoulderLeft.Visibility = ShoulderRight.Visibility = shoulders;
        ShoulderLeftShift.X = -(width + 10) / 2;
        ShoulderRightShift.X = (width + 10) / 2;
    }

    /// <summary>
    /// The glow layers follow the island's outline, a little outside it: on every side of a floating island, and on
    /// all but the side a notch has against the screen edge.
    /// </summary>
    private void ApplyGlowShape(double width, double height, double radius, bool bottom, bool floating)
    {
        double spread = _glow.Spread;
        double outer = radius + spread;
        double away = floating ? outer : 0;
        GlowLayer.Width = GlowCore.Width = width + (2 * spread);
        GlowLayer.Height = GlowCore.Height = height + (floating ? 2 * spread : spread);
        GlowLayer.CornerRadius = GlowCore.CornerRadius = bottom
            ? new CornerRadius(outer, outer, away, away)
            : new CornerRadius(away, away, outer, outer);

        // A plugin's segmented glow is a blurred layer, which unlike a shadow does not bleed past its own
        // edge: the layer itself reaches out as far as the light should.
        double pad = _glow.SpectrumReach;
        double padOuter = radius + pad;
        double padAway = floating ? padOuter : 0;
        GlowSpectrum.Width = width + (2 * pad);
        GlowSpectrum.Height = height + (floating ? 2 * pad : pad);
        GlowSpectrum.CornerRadius = bottom
            ? new CornerRadius(padOuter, padOuter, padAway, padAway)
            : new CornerRadius(padAway, padAway, padOuter, padOuter);

        double edge = EdgeGap - (floating ? spread : 0);
        double side = bottom ? IslandPlacement.SideInset - spread : 0;
        GlowLayer.Margin = GlowCore.Margin = bottom ? new Thickness(side, 0, 0, edge) : new Thickness(0, edge, 0, 0);

        double padEdge = EdgeGap - (floating ? pad : 0);
        double padSide = bottom ? IslandPlacement.SideInset - pad : 0;
        GlowSpectrum.Margin = bottom ? new Thickness(padSide, 0, 0, padEdge) : new Thickness(0, padEdge, 0, 0);
    }
}
