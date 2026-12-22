using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Notch.Core.Plugins;
using Notch.Core.Settings;

namespace Notch.App.Shell;

// How the open notch's pages are switched between, which the user chooses in Settings. The same tabs are a row along the
// top, a floating dock along the bottom, a rail down the left side, or a dot per page. Left to Notch, a notch in the
// taskbar, which opens upwards, has the dock, next to where the pointer comes from, and one at the top has the row, for
// the same reason. The edit and settings buttons always follow the tabs.
public partial class NotchWindow
{
    /// <summary>A tab in the row along the top.</summary>
    private const double RowTabSize = 24;

    /// <summary>A tab in the dock or the rail: a little larger than in the row, to be easy to hit.</summary>
    private const double DockTabSize = 30;

    /// <summary>How much taller the dock (with its padding and the gap above it) is than the row of tabs.</summary>
    private const double DockExtraHeight = 22;

    /// <summary>How much taller the row of dots (with the gap above it) is than the row of tabs.</summary>
    private const double PagesExtraHeight = 8;

    /// <summary>The room the rail takes from the pages: the rail and the gap beside it.</summary>
    private const double RailWidth = DockTabSize + 10 + 14;

    private NotchNavigation? _navigationOverride;

    private NotchNavigation Navigation => NotchNavigations.Resolve(_navigationOverride ?? _settings.Navigation, _placement.AtBottom);

    /// <summary>The room the navigation takes beside the pages.</summary>
    private double NavigationWidth => Navigation == NotchNavigation.Rail ? RailWidth : 0;

    /// <summary>Each of Notch's own tabs' icon, as the XAML gives it.</summary>
    private readonly Dictionary<RadioButton, object> _tabGlyphs = [];

    /// <summary>Shows a navigation other than the chosen one, for this run only (<c>--navigation=</c>, for development).</summary>
    public void UseNavigation(NotchNavigation? navigation)
    {
        _navigationOverride = navigation;
        if (_hwnd != 0)
        {
            Reposition();
        }
    }

    /// <summary>What a tab's own height for its page, made for the row of tabs, becomes under the navigation in use.</summary>
    private double WithNavigation(double height) => Navigation switch
    {
        NotchNavigation.Dock => height + DockExtraHeight,
        NotchNavigation.Pages => height + PagesExtraHeight,
        NotchNavigation.Rail => Math.Max(height, RailHeight()),
        _ => height,
    };

    /// <summary>The island's height that the whole rail fits in, with the margins above and below it.</summary>
    private double RailHeight()
    {
        NavBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(14 + NavBar.DesiredSize.Height + 18);
    }

    /// <summary>Puts the tabs where the navigation has them, and draws them for it.</summary>
    private void ApplyNavigation()
    {
        NotchNavigation navigation = Navigation;
        bool dock = navigation == NotchNavigation.Dock;
        bool rail = navigation == NotchNavigation.Rail;
        bool dots = navigation == NotchNavigation.Pages;
        bool raised = dock || rail;

        Grid.SetRow(NavBar, dock || dots ? 2 : 0);
        Grid.SetRowSpan(NavBar, rail ? 3 : 1);
        Grid.SetColumnSpan(NavBar, rail ? 1 : 2);
        NavBar.HorizontalAlignment = dots ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        NavBar.VerticalAlignment = rail ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        NavBar.Margin = rail ? new Thickness(0, 0, 14, 0) : dock || dots ? new Thickness(0, 10, 0, 0) : new Thickness(0);
        if (dots)
        {
            NavBar.Margin = new Thickness(0, 8, 0, 0);
        }

        // Round, or as square as the look has the island.
        double radius = ((DockTabSize / 2) + 4) * Math.Min(1, ThemeManager.IslandRadiusScale);
        NavBar.Padding = dock ? new Thickness(6, 4, 6, 4) : rail ? new Thickness(4, 6, 4, 6) : new Thickness(0);
        NavBar.CornerRadius = new CornerRadius(raised ? radius : 0);
        NavBar.BorderThickness = new Thickness(raised ? 1 : 0);
        if (raised)
        {
            NavBar.SetResourceReference(Border.BackgroundProperty, "ControlBrush");
            NavBar.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        }
        else
        {
            NavBar.ClearValue(Border.BackgroundProperty);
            NavBar.ClearValue(Border.BorderBrushProperty);
        }

        // Everything follows the tabs, left to right or top to bottom: docked to the far side of a panel that is only as
        // large as it. The dots sit in the middle of what the page's name and the buttons leave.
        Dock far = rail ? Dock.Bottom : Dock.Right;
        DockPanel.SetDock(OpenSettingsButton, far);
        DockPanel.SetDock(HomeEditButton, far);
        DockPanel.SetDock(NavDivider, far);
        DockPanel.SetDock(TabStrip, far);
        NavRow.LastChildFill = dots;
        TabStrip.Orientation = rail ? Orientation.Vertical : Orientation.Horizontal;
        TabStrip.HorizontalAlignment = HorizontalAlignment.Center;
        NavTitle.Visibility = dots ? Visibility.Visible : Visibility.Collapsed;
        NavDivider.Visibility = dots ? Visibility.Collapsed : Visibility.Visible;
        NavDivider.Width = rail ? 16 : 1;
        NavDivider.Height = rail ? 1 : 16;
        NavDivider.Margin = rail ? new Thickness(0, 6, 0, 6) : new Thickness(6, 0, 8, 0);
        NavDivider.HorizontalAlignment = HorizontalAlignment.Center;
        HomeEditButton.Margin = rail ? new Thickness(0, 0, 0, 2) : new Thickness(0, 0, 4, 0);
        UpdateHomeEditButton();

        foreach (Button button in new[] { HomeEditButton, OpenSettingsButton })
        {
            button.Width = button.Height = raised ? DockTabSize : RowTabSize;
        }

        // Names rather than icons along the top, in a look that writes them (Ultra minimal), if they fit.
        bool names = navigation == NotchNavigation.Top && TryFindResource("TabNames") is true;
        DrawTabs(navigation, names);
        if (names)
        {
            TabStrip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (TabStrip.DesiredSize.Width > MinOpenWidth - 36 - 80)
            {
                DrawTabs(navigation, names: false);
            }
        }

        SetPanelMargins(navigation);
        UpdateNavigationTitle();
        InvalidateHomeHeight();
    }

    private void DrawTabs(NotchNavigation navigation, bool names)
    {
        foreach (RadioButton tab in TabStrip.Children.OfType<RadioButton>())
        {
            DrawTab(tab, navigation, names);
        }
    }

    /// <summary>
    /// Draws a tab for the navigation: a dot; its name; or its icon, which for a plugin page in the row along the top is
    /// its name too, and elsewhere its glyph or else its name's first letter. The name is the tooltip.
    /// </summary>
    private void DrawTab(RadioButton tab, NotchNavigation navigation, bool names)
    {
        PluginPage? page = _pageTabPages.GetValueOrDefault(tab);
        if (page is not null)
        {
            tab.ToolTip = page.Title;
        }
        else
        {
            _tabGlyphs.TryAdd(tab, tab.Content);
        }

        bool raised = navigation is NotchNavigation.Dock or NotchNavigation.Rail;
        bool dot = navigation == NotchNavigation.Pages;
        tab.SetResourceReference(StyleProperty, dot ? "PageDot" : "TabButton");
        tab.Margin = navigation == NotchNavigation.Rail ? new Thickness(0, 0, 0, 2) : new Thickness(0, 0, dot ? 0 : 2, 0);

        bool text = dot || names || (page is not null && !raised);
        if (text)
        {
            tab.Content = TabName(tab);
            tab.ClearValue(FontFamilyProperty);
            tab.ClearValue(FontWeightProperty);
            tab.ClearValue(FontSizeProperty);
            tab.ClearValue(WidthProperty);
            tab.ClearValue(HeightProperty);
            tab.ClearValue(PaddingProperty);
            return;
        }

        bool glyph = page is null || !string.IsNullOrWhiteSpace(page.Glyph);
        tab.Content = page is null ? _tabGlyphs[tab]
            : glyph ? page.Glyph
            : page.Title.Trim() is { Length: > 0 } title ? char.ToUpperInvariant(title[0]).ToString() : "?";
        if (glyph)
        {
            tab.SetResourceReference(FontFamilyProperty, "IconFont");
        }
        else
        {
            tab.ClearValue(FontFamilyProperty);
        }

        tab.FontSize = 13;
        tab.Padding = new Thickness(0);
        tab.Width = tab.Height = raised ? DockTabSize : RowTabSize;
    }

    private void UpdateNavigationTitle() =>
        NavTitle.Text = _tab == NotchTab.Palette ? "" : TabStrip.Children.OfType<RadioButton>().FirstOrDefault(t => t.IsChecked == true) is { } tab ? TabName(tab) : "";

    /// <summary>A tab's name: its tooltip, without what Notch's own tabs put after a comma ("Shelf, 5 items").</summary>
    private string TabName(RadioButton tab)
    {
        string name = tab.ToolTip as string ?? "";
        int comma = _pageTabPages.ContainsKey(tab) ? -1 : name.IndexOf(',');
        return comma > 0 ? name[..comma] : name;
    }

    /// <summary>Each page's margin as the XAML gives it, made for a row of tabs above.</summary>
    private readonly Dictionary<FrameworkElement, Thickness> _panelMargins = [];

    /// <summary>With no tabs above the page, the gap under them goes: the page starts at the island's own margin.</summary>
    private void SetPanelMargins(NotchNavigation navigation)
    {
        foreach (FrameworkElement panel in new FrameworkElement[] { HomePanel, TerminalPanel, StatsPanel, ShelfPanel, PalettePanel, ClipboardPanel, PluginsPanel, PagePanel })
        {
            if (!_panelMargins.TryGetValue(panel, out Thickness margin))
            {
                margin = _panelMargins[panel] = panel.Margin;
            }

            if (navigation != NotchNavigation.Top)
            {
                // A panel of tiles with margins of their own sticks out by them at the sides, and so at the top too.
                margin.Top = Math.Min(0, margin.Left) + (navigation == NotchNavigation.Rail ? 0 : 4);
            }

            panel.Margin = margin;
        }
    }

    /// <summary>Goes to the next page the user can see (1) or the one before (-1); it stops at either end.</summary>
    private void StepPage(int step)
    {
        RadioButton[] tabs = [.. TabStrip.Children.OfType<RadioButton>().Where(t => t.Visibility == Visibility.Visible && t.IsEnabled)];
        int current = Array.FindIndex(tabs, t => t.IsChecked == true);
        int next = current + step;
        if (current >= 0 && next >= 0 && next < tabs.Length)
        {
            tabs[next].IsChecked = true;
        }
    }

    private const int WM_MOUSEHWHEEL = 0x020E;

    private int _swipe;
    private long _swipeAt;
    private bool _swiped;

    /// <summary>
    /// A sideways swipe on a touchpad (or a mouse's tilting wheel): one page per swipe, however long. Touchpads keep
    /// sending steps as the swipe runs out, so the next one starts only after a short pause.
    /// </summary>
    private bool OnHorizontalWheel(int delta)
    {
        if (!_expanded || Navigation != NotchNavigation.Pages || _tab == NotchTab.Palette || _homeEditing)
        {
            return false;
        }

        long now = Environment.TickCount64;
        if (now - _swipeAt > 180 || (_swipe != 0 && Math.Sign(delta) != Math.Sign(_swipe)))
        {
            _swipe = 0;
            _swiped = false;
        }

        _swipeAt = now;
        _swipe += delta;
        if (!_swiped && Math.Abs(_swipe) >= 90)
        {
            _swiped = true;
            StepPage(Math.Sign(_swipe));
        }

        return true;
    }

    /// <summary>The page before this one, to slide the new one in from its side.</summary>
    private RadioButton? _tabBefore;

    /// <summary>With dots, a page slides in from the side it is on; every other navigation only fades it in.</summary>
    private void SlideIn(UIElement page)
    {
        RadioButton[] tabs = [.. TabStrip.Children.OfType<RadioButton>()];
        RadioButton? now = tabs.FirstOrDefault(t => t.IsChecked == true);
        int from = Array.IndexOf(tabs, _tabBefore);
        int to = Array.IndexOf(tabs, now);
        _tabBefore = now;
        if (Navigation != NotchNavigation.Pages || from < 0 || to < 0 || from == to)
        {
            return;
        }

        var shift = new TranslateTransform();
        page.RenderTransform = shift;
        var slide = new DoubleAnimation(to > from ? 36 : -36, 0, TimeSpan.FromMilliseconds(240))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        slide.Completed += (_, _) =>
        {
            if (ReferenceEquals(page.RenderTransform, shift))
            {
                page.ClearValue(RenderTransformProperty);
            }
        };
        shift.BeginAnimation(TranslateTransform.XProperty, slide);
    }
}
