using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Notch.Core.Plugins;
using Notch.Core.Settings;
using Notch.Core.Widgets;
using Notch.Platform.Display;

namespace Notch.App.Shell;

// The Home tab: the user's widgets in rows of one or two, and the edit mode that moves, sizes, sets up, adds and removes them.
public partial class NotchWindow
{
    private const string HomeEditGlyph = "";
    private const string HomeDoneGlyph = "";

    /// <summary>The room between tiles, which a look sets.</summary>
    private double HomeRowGap => TryFindResource("HomeGap") is double gap ? gap : 14;

    // Twice the height Home had before it could be changed, about; past this it scrolls.
    private const double MaxHomeHeight = 660;

    // How far the media card's colour wash reaches past the card; Home's scroller must not cut it off.
    private const double WashSpill = 66;

    private readonly Dictionary<string, HomeView> _homeViews = [];
    private readonly DispatcherTimer _homeTick = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Which widgets the rows were last laid out with, so a change in what has content can tell whether they need laying out again.</summary>
    private string _homeShown = "";

    private bool _homeEditing;

    /// <summary>The widget a form is open for, and whether it was just added (and so goes again on Cancel).</summary>
    private (HomeWidget Widget, bool IsNew)? _homeForm;

    /// <summary>Reads each editor of the open form back into an option value.</summary>
    private readonly List<(string Key, Func<string> Read)> _homeFormFields = [];

    private bool _homePickerOpen;

    /// <summary>Set while a widget shows more of itself in Home's place, such as the weather's forecast.</summary>
    private bool _homeDetailOpen;

    /// <summary>The widget being dragged to a new place, and where the press was.</summary>
    private (HomeView View, Point Start, bool Moving)? _homeDrag;

    /// <summary>Set while something on Home takes typing (a widget's form, a note); the notch then accepts the keyboard.</summary>
    private bool _homeKeyboard;

    private DateTime _resetArmedUntil;

    private List<HomeWidget> HomeWidgets => _settings.HomeWidgets;

    private bool HomeSheetOpen => _homeForm is not null || _homePickerOpen || _homeDetailOpen;

    private void InitializeHome()
    {
        _settings.HomeWidgets = HomeLayout.Normalize(_settings.HomeWidgets);

        HomeEditButton.Click += (_, _) => SetHomeEditing(!_homeEditing);
        HomeAdd.Click += (_, _) => OpenHomePicker();
        HomeReset.Click += (_, _) => ResetHome();
        HomeSheetCancel.Click += (_, _) => CloseHomeSheet(save: false);
        HomeSheetDone.Click += (_, _) => CloseHomeSheet(save: true);

        HomeRows.MouseMove += OnHomeDragMoved;
        HomeRows.MouseLeftButtonUp += (_, _) => EndHomeDrag();
        HomeRows.LostMouseCapture += (_, _) => EndHomeDrag();

        _homeTick.Tick += (_, _) => TickHome();
        _pluginWidgets.Changed += OnPluginWidgetsChanged;

        // A widget that grew or shrank on its own (a row added, an item ticked) has Home measured again. Both sit in
        // scrollers, which give them all the height they ask for, so their size is what they need.
        ((FrameworkElement)HomeScroll.Content).SizeChanged += (_, e) => HomeResized(e);
        HomeSheetBody.SizeChanged += (_, e) => HomeResized(e);
        LayoutHome();
    }

    private void HomeResized(SizeChangedEventArgs e)
    {
        if (e.HeightChanged && _expanded && _tab == NotchTab.Home)
        {
            InvalidateHomeHeight();
            Refresh();
        }
    }

    /// <summary>Home's height as last measured; null when something on it changed since.</summary>
    private double? _homeHeight;

    /// <summary>A change on Home came while the island was moving; it is laid out once the island is at rest.</summary>
    private bool _homeContentPending;

    /// <summary>Has Home measured again the next time its height is asked for.</summary>
    private void InvalidateHomeHeight() => _homeHeight = null;

    /// <summary>
    /// The open island's height on the Home tab. Measuring it is a layout pass, so it is kept until something on Home
    /// changes, rather than run for every refresh.
    /// </summary>
    private double HomeHeight() => _homeHeight ??= MeasureHomeHeight();

    /// <summary>The open island's height on the Home tab: its content measured at the width it has, plus the margins, up to the most it may grow to.</summary>
    private double MeasureHomeHeight()
    {
        double width = OpenWidth - 36 - NavigationWidth;
        bool rail = Navigation == NotchNavigation.Rail;

        // A widget that changed (a row added, an item ticked) has only marked itself for measuring; its parents
        // learn of it in the next layout pass. Run that first, or the measure below would give the old height.
        UpdateLayout();
        HomePanel.Measure(new Size(width, double.PositiveInfinity));
        NavBar.Measure(new Size(rail ? double.PositiveInfinity : width, double.PositiveInfinity));
        double tabs = rail ? 0 : Math.Max(24, NavBar.DesiredSize.Height);
        double height = Math.Ceiling(14 + tabs + HomePanel.DesiredSize.Height + 18);
        if (rail)
        {
            height = Math.Max(height, RailHeight());
        }

        double limit = MaxHomeHeight;
        if (_display is { } display)
        {
            limit = Math.Min(limit, (display.Bounds.Height / display.Scale) - _placement.EdgeGap - 40);
        }

        // The scroller reaches out over the tabs so the media card's wash is not cut off at Home's edge. Once it
        // scrolls it must not, or what scrolls up would show over the tabs.
        bool scrolls = height > limit;
        double spill = scrolls ? 0 : WashSpill;
        HomeScroll.Margin = new Thickness(-spill, -spill, -spill, 0);
        ((FrameworkElement)HomeScroll.Content).Margin = new Thickness(spill, spill, spill, 0);
        return Math.Min(height, limit);
    }

    // The media card's wash is baked at a quarter of its size, which its blur loses nothing to, and stretched back up.
    private const int WashBakeScale = 4;
    private const double WashBlur = 40;

    /// <summary>
    /// Bakes the media card's wash from the artwork: blurred, with its soft round edge, as one small picture, made once
    /// per song (and per look, whose wash may be another size). A live blur this large was drawn again on the processor
    /// for every frame the card was on screen.
    /// </summary>
    private void BakeMediaWash()
    {
        // Most looks have no wash; none is baked for them.
        if (MediaArt.Background is not Brush art || TryFindResource("MediaWashOpacity") is 0.0)
        {
            MediaWash.Background = null;
            return;
        }

        double width = TryFindResource("MediaWashWidth") is double w ? w : 340;
        double height = TryFindResource("MediaWashHeight") is double h ? h : 240;
        int pixelWidth = Math.Max(1, (int)Math.Ceiling(width / WashBakeScale));
        int pixelHeight = Math.Max(1, (int)Math.Ceiling(height / WashBakeScale));

        // The same as the wash used to be live, at the smaller scale: the art, faded out towards the edges, blurred.
        var mask = new RadialGradientBrush();
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), 0));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0x66, 0, 0, 0), 0.45));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0, 0, 0), 1));
        var source = new Border
        {
            Width = pixelWidth,
            Height = pixelHeight,
            Background = art,
            OpacityMask = mask,
            Effect = new System.Windows.Media.Effects.BlurEffect { Radius = WashBlur / WashBakeScale },
        };
        source.Measure(new Size(pixelWidth, pixelHeight));
        source.Arrange(new Rect(0, 0, pixelWidth, pixelHeight));

        var baked = new System.Windows.Media.Imaging.RenderTargetBitmap(pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32);
        baked.Render(source);
        baked.Freeze();
        var brush = new ImageBrush(baked) { Stretch = Stretch.Fill };
        brush.Freeze();
        MediaWash.Background = brush;
    }

    /// <summary>Builds the rows again from the widget list: after the list changed, or a widget got or lost something to show.</summary>
    private void LayoutHome()
    {
        foreach (string gone in _homeViews.Keys.Except(HomeWidgets.Select(w => w.Id)).ToList())
        {
            _homeViews[gone].Release();
            _homeViews.Remove(gone);
        }

        foreach (Grid row in HomeRows.Children.OfType<Grid>())
        {
            row.Children.Clear();
        }

        HomeRows.Children.Clear();

        // One grid of tiles, four columns wide, with gaps between them as columns and rows of their own. A row is as tall
        // as what is in it; a tile two rows tall shares its height out between them.
        // In a look that lists them, each widget has a line of its own, whatever its size.
        ApplyHomeLook();
        IReadOnlyList<HomeTile> tiles = HomeLayout.Place(HomeWidgets, w => _homeEditing || IsHomeWidgetShown(ViewFor(w)), asList: _homeAsList);
        double gap = HomeRowGap;
        int colored = 0;
        if (tiles.Count > 0)
        {
            var grid = new Grid();
            for (int c = 0; c < HomeLayout.Columns; c++)
            {
                if (c > 0)
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
                }

                grid.ColumnDefinitions.Add(new ColumnDefinition());
            }

            int rowCount = tiles.Max(t => t.Row + t.Rows);
            for (int r = 0; r < rowCount; r++)
            {
                if (r > 0)
                {
                    grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(gap) });
                }

                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            foreach (HomeTile tile in tiles)
            {
                HomeView view = ViewFor(tile.Widget);
                view.UpdateChrome(_homeEditing);
                view.ApplyLook(_homeAsList, view.TakesTileColor && ThemeManager.HasTileColors ? ThemeManager.TileResources(colored++) : null);
                if (tile.Widget.Kind == WidgetKinds.Media)
                {
                    StackMedia(tile.Rows > 1);
                }

                Grid.SetColumn(view.Host, tile.Column * 2);
                Grid.SetColumnSpan(view.Host, (tile.Columns * 2) - 1);
                Grid.SetRow(view.Host, tile.Row * 2);
                Grid.SetRowSpan(view.Host, (tile.Rows * 2) - 1);
                grid.Children.Add(view.Host);
            }

            HomeRows.Children.Add(grid);
        }

        _homeShown = ShownSignature();
        HomeEmpty.Visibility = tiles.Count == 0 && !_homeEditing ? Visibility.Visible : Visibility.Collapsed;
        HomeEditBar.Visibility = _homeEditing ? Visibility.Visible : Visibility.Collapsed;
        HomeEditBar.Margin = new Thickness(0, tiles.Count == 0 ? 0 : HomeRowGap, 0, 0);
        UpdateStatsTimer();
        InvalidateHomeHeight();
        Refresh();
    }

    /// <summary>On a tile two rows tall the artwork goes above the song's name, rather than beside it.</summary>
    private void StackMedia(bool stacked)
    {
        MediaArtRow.Height = stacked ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        MediaTextRow.Height = stacked ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        MediaArtBox.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Grid.SetRow(MediaText, stacked ? 1 : 0);
        Grid.SetColumn(MediaText, stacked ? 0 : 1);
        Grid.SetColumnSpan(MediaText, stacked ? 2 : 1);
        Grid.SetColumnSpan(MediaArtBox, stacked ? 2 : 1);
        MediaText.Margin = stacked ? new Thickness(0, 14, 0, 0) : new Thickness(18, 0, 0, 0);
    }

    /// <summary>Home is a plain list in the look showing, rather than a grid of tiles.</summary>
    private bool _homeAsList;

    /// <summary>The look showing has a line of system figures on top of Home.</summary>
    private bool _statusStrip;

    private readonly Dictionary<string, TextBlock> _statusValues = [];

    /// <summary>Takes from the look how Home is laid out, and colours the Stats tab's tiles as Home's.</summary>
    private void ApplyHomeLook()
    {
        _homeAsList = TryFindResource("HomeAsList") is true;
        _statusStrip = TryFindResource("HomeStatusStrip") is true;
        HomeStatus.Visibility = _statusStrip ? Visibility.Visible : Visibility.Collapsed;
        HomeStatus.Margin = new Thickness(0, 0, 0, HomeRowGap);
        if (_statusStrip && _statusValues.Count == 0)
        {
            foreach (string name in new[] { "", "CPU", "MEM", "GPU", "DOWN", "UP", "BAT" })
            {
                var name_ = new TextBlock { Text = name, FontSize = 10.5, Margin = new Thickness(_statusValues.Count == 0 ? 0 : 14, 0, 5, 0) };
                var value = new TextBlock { Text = "–", FontSize = 10.5, FontWeight = FontWeights.Medium };
                foreach (TextBlock part in new[] { name_, value })
                {
                    part.SetResourceReference(TextBlock.FontFamilyProperty, "CodeFontFamily");
                }

                name_.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
                name_.Visibility = name.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                HomeStatusFigures.Children.Add(name_);
                HomeStatusFigures.Children.Add(value);
                _statusValues[name] = value;
            }

            TickHomeStatus(DateTime.Now);
        }

        for (int i = 0; i < StatsPanel.Children.Count; i++)
        {
            HomeView.Colour((FrameworkElement)StatsPanel.Children[i], ThemeManager.HasTileColors ? ThemeManager.TileResources(i) : null);
        }
    }

    private void TickHomeStatus(DateTime now)
    {
        if (_statusStrip && _statusValues.TryGetValue("", out TextBlock? clock))
        {
            clock.Text = now.ToString("ddd d MMM  HH:mm").ToUpperInvariant();
        }
    }

    private void ShowHomeStatus(SystemStats stats)
    {
        if (!_statusStrip || _statusValues.Count == 0)
        {
            return;
        }

        _statusValues["CPU"].Text = StatsFormat.Percent(stats.CpuUsage);
        _statusValues["MEM"].Text = StatsFormat.Percent(stats.MemoryUsage);
        _statusValues["GPU"].Text = stats.GpuUsage is { } gpu ? StatsFormat.Percent(gpu) : "n/a";
        _statusValues["DOWN"].Text = StatsFormat.Rate(stats.DownloadBytesPerSecond);
        _statusValues["UP"].Text = StatsFormat.Rate(stats.UploadBytesPerSecond);
        _statusValues["BAT"].Text = stats.BatteryPercent is { } battery ? $"{battery}%" : "AC";
    }

    private HomeView ViewFor(HomeWidget widget)
    {
        if (!_homeViews.TryGetValue(widget.Id, out HomeView? view))
        {
            view = CreateHomeView(widget);
            _homeViews[widget.Id] = view;
            view.Refresh();
        }

        return view;
    }

    private static bool IsHomeWidgetShown(HomeView view) =>
        !view.IsEmpty || !view.Widget.HideWhenEmpty || WidgetCatalog.Find(view.Widget.Kind) is not { CanBeEmpty: true };

    private string ShownSignature() => string.Join(',', HomeWidgets.Where(w => _homeEditing || IsHomeWidgetShown(ViewFor(w))).Select(w => w.Id));

    /// <summary>
    /// Something a widget shows came or went (a song started, the last agent finished). Lays the rows out again if that
    /// hides or shows a widget, and in any case lets the island fit the new height.
    /// </summary>
    private void HomeContentChanged()
    {
        if (_homeViews.Count == 0)
        {
            return;
        }

        // Laying Home out again while the island moves would take frames from it; it is done once it is at rest.
        if (_animator.IsRunning)
        {
            _homeContentPending = true;
            return;
        }

        InvalidateHomeHeight();

        foreach (HomeView view in _homeViews.Values)
        {
            view.UpdateChrome(_homeEditing);
        }

        if (ShownSignature() != _homeShown)
        {
            LayoutHome();
        }
        else
        {
            Refresh();
        }
    }

    private IEnumerable<T> HomeViewsOf<T>() where T : HomeView => _homeViews.Values.OfType<T>();

    private void RefreshHomeViews()
    {
        foreach (HomeView view in _homeViews.Values)
        {
            view.Refresh();
        }
    }

    /// <summary>Clocks tick, and feeds and the weather fetch again when they are due, only while Home is on screen.</summary>
    private void UpdateHomeTick()
    {
        bool run = _expanded && _tab == NotchTab.Home;
        if (run && !_homeTick.IsEnabled)
        {
            _homeTick.Start();

            // Plugins are told Home shows, and the widgets get their first tick (a feed or the weather may fetch,
            // and what they show change), once the island has opened: not in the frames of its growth.
            WhenShapeSettled(() =>
            {
                if (_expanded && _tab == NotchTab.Home)
                {
                    _pluginWidgets.SetVisible(true);
                    TickHome();
                }
            });
        }
        else if (!run)
        {
            // Plugins may stop updating their widgets while Home cannot be seen.
            _pluginWidgets.SetVisible(false);
            _homeTick.Stop();
        }
    }

    private void TickHome()
    {
        DateTime now = DateTime.Now;
        TickHomeStatus(now);
        foreach (HomeView view in _homeViews.Values.ToList())
        {
            view.Tick(now);
        }
    }

    private void SetHomeEditing(bool editing)
    {
        if (!editing)
        {
            CloseHomeSheet(save: false);
            EndHomeDrag();
        }

        if (_homeEditing == editing)
        {
            return;
        }

        _homeEditing = editing;
        HomeEditButton.Content = editing ? HomeDoneGlyph : HomeEditGlyph;
        HomeEditButton.ToolTip = editing ? "Done" : "Edit Home";
        HomeEditButton.SetResourceReference(ForegroundProperty, editing ? "TextBrush" : "SecondaryTextBrush");
        HomeReset.Content = "Reset";
        LayoutHome();
    }

    /// <summary>Leaves edit mode and whatever form is open, as closing the notch or leaving the tab does.</summary>
    private void LeaveHomeEditing()
    {
        SetHomeEditing(false);
        if (_homeKeyboard)
        {
            Keyboard.ClearFocus();
            SetHomeKeyboard(false);
        }
    }

    private void SaveHome() => _settingsStore.Save(_settings);

    /// <summary>The pencil and the settings button only belong to Home; other tabs keep the corner to themselves.</summary>
    private void UpdateHomeEditButton() =>
        HomeEditButton.Visibility = _tab == NotchTab.Home ? Visibility.Visible
            : Navigation == NotchNavigation.Pages ? Visibility.Hidden : Visibility.Collapsed;

    private void ResetHome()
    {
        // Resetting throws away notes and set-up widgets, so it takes a second click.
        if (DateTime.UtcNow > _resetArmedUntil)
        {
            _resetArmedUntil = DateTime.UtcNow.AddSeconds(4);
            HomeReset.Content = "Click again to reset";
            var disarm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            disarm.Tick += (_, _) =>
            {
                disarm.Stop();
                HomeReset.Content = "Reset";
            };
            disarm.Start();
            return;
        }

        _resetArmedUntil = DateTime.MinValue;
        HomeReset.Content = "Reset";
        _settings.HomeWidgets = HomeLayout.Default();
        SaveHome();
        LayoutHome();
    }

    private void RemoveHomeWidget(HomeWidget widget)
    {
        HomeWidgets.Remove(widget);
        SaveHome();
        LayoutHome();
    }

    /// <summary>Steps the widget's tile to the next size: small, medium, large, tall, wide.</summary>
    private void ToggleHomeWidth(HomeWidget widget)
    {
        widget.SetSize(HomeLayout.NextSize(widget.TileSize));
        SaveHome();
        LayoutHome();
    }

    private void OnHomeWidgetPressed(HomeView view, MouseButtonEventArgs e)
    {
        if (!_homeEditing || HomeSheetOpen)
        {
            return;
        }

        e.Handled = true;
        _homeDrag = (view, e.GetPosition(HomeRows), false);
        HomeRows.CaptureMouse();
    }

    private void OnHomeDragMoved(object sender, MouseEventArgs e)
    {
        if (_homeDrag is not null)
        {
            DragHomeWidget(e.GetPosition(HomeRows));
        }
    }

    /// <summary>Follows the pointer, at a point in <see cref="HomeRows"/>, with the widget being dragged.</summary>
    private void DragHomeWidget(Point point)
    {
        if (_homeDrag is not { } drag)
        {
            return;
        }

        if (!drag.Moving)
        {
            Vector moved = point - drag.Start;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            _homeDrag = drag with { Moving = true };
            drag.View.Host.Opacity = 0.5;
        }

        // Over another widget, the dragged one takes its place: before it in the top or left half, after it in the other.
        foreach (HomeView target in _homeViews.Values)
        {
            if (target == drag.View || target.Host.Parent is not Grid row || !HomeRows.Children.Contains(row))
            {
                continue;
            }

            Rect bounds = target.Host.TransformToAncestor(HomeRows).TransformBounds(new Rect(target.Host.RenderSize));
            if (!bounds.Contains(point))
            {
                continue;
            }

            // Beside a narrow tile the dragged one goes before or after it by left and right; beside a wide one, by top and bottom.
            bool sideBySide = bounds.Width < row.ActualWidth * 0.75;
            bool after = sideBySide ? point.X > bounds.Left + (bounds.Width / 2) : point.Y > bounds.Top + (bounds.Height / 2);
            int from = HomeWidgets.IndexOf(drag.View.Widget);
            int to = HomeWidgets.IndexOf(target.Widget) + (after ? 1 : 0);
            if (from < to)
            {
                to--;
            }

            if (HomeLayout.Move(HomeWidgets, drag.View.Widget.Id, to))
            {
                // Laid out at once, so the next move is measured against where the widgets are now.
                LayoutHome();
                HomeRows.UpdateLayout();
            }

            break;
        }
    }

    private void EndHomeDrag()
    {
        if (_homeDrag is not { } drag)
        {
            return;
        }

        _homeDrag = null;
        drag.View.Host.Opacity = 1;
        if (HomeRows.IsMouseCaptured)
        {
            HomeRows.ReleaseMouseCapture();
        }

        if (drag.Moving)
        {
            SaveHome();
        }
    }

    /// <summary>The notch takes the keyboard while something on Home is being typed into, and gives it back after.</summary>
    private void SetHomeKeyboard(bool on)
    {
        if (_homeKeyboard == on)
        {
            return;
        }

        _homeKeyboard = on;
        if (on)
        {
            NoteForegroundWindow();
            UpdateKeyboardInteraction();
            Activate();
        }
        else
        {
            bool handBack = IsActive && _lastOtherWindow != 0;
            UpdateKeyboardInteraction();
            if (handBack)
            {
                OverlayWindow.SetForeground(_lastOtherWindow);
            }
        }
    }

    private void ShowHomeSheet(string title, bool canSave)
    {
        HomeSheetTitle.Text = title;
        HomeSheetDone.Visibility = canSave ? Visibility.Visible : Visibility.Collapsed;
        HomeSheetCancel.Content = canSave ? "Cancel" : "Close";
        HomeSheet.Visibility = Visibility.Visible;
        HomeScroll.Visibility = Visibility.Collapsed;
        InvalidateHomeHeight();
        Refresh();
    }

    private void CloseHomeSheet(bool save)
    {
        if (!HomeSheetOpen)
        {
            return;
        }

        if (_homeForm is { } form)
        {
            if (save)
            {
                foreach ((string key, Func<string> read) in _homeFormFields)
                {
                    if (key == nameof(HomeWidget.HideWhenEmpty))
                    {
                        form.Widget.HideWhenEmpty = read() == WidgetOption.On;
                    }
                    else
                    {
                        form.Widget.Options[key] = read().Trim();
                    }
                }

                ViewFor(form.Widget).OptionsChanged();
            }
            else if (form.IsNew)
            {
                HomeWidgets.Remove(form.Widget);
            }

            if (save || form.IsNew)
            {
                SaveHome();
            }
        }

        _homeForm = null;
        _homePickerOpen = false;
        _homeDetailOpen = false;
        _homeFormFields.Clear();
        HomeSheetBody.Children.Clear();
        HomeSheet.Visibility = Visibility.Collapsed;
        HomeScroll.Visibility = Visibility.Visible;
        Keyboard.ClearFocus();
        SetHomeKeyboard(false);
        LayoutHome();
    }

    /// <summary>Shows more of a widget in Home's place, until Close.</summary>
    private void ShowHomeDetail(string title, UIElement body)
    {
        CloseHomeSheet(save: false);
        _homeDetailOpen = true;
        HomeSheetBody.Children.Clear();
        HomeSheetBody.Children.Add(body);
        ShowHomeSheet(title, canSave: false);
    }

    /// <summary>Every kind of widget that can still be added, three to a row.</summary>
    private void OpenHomePicker()
    {
        CloseHomeSheet(save: false);
        _homePickerOpen = true;
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(-4, -4, -4, 0) };
        foreach (WidgetType type in HomeLayout.Addable(HomeWidgets))
        {
            grid.Children.Add(PickerTile(type, () => AddHomeWidget(type, source: null)));
        }

        // Then the plugins' own kinds, by their own names.
        foreach (PluginWidgetTypeEntry entry in HomeLayout.AddableFromPlugins(HomeWidgets, _pluginWidgets.Types).OrderBy(e => e.Type.Name))
        {
            WidgetType type = WidgetCatalog.ForPlugin(entry.Type);
            grid.Children.Add(PickerTile(type, () => AddHomeWidget(type, entry.Source)));
        }

        HomeSheetBody.Children.Clear();
        HomeSheetBody.Children.Add(grid);
        ShowHomeSheet("Add a widget", canSave: false);
    }

    private static Border PickerTile(WidgetType type, Action add)
    {
        var tile = new Border { Margin = new Thickness(4), Cursor = Cursors.Hand };
        tile.SetResourceReference(StyleProperty, "Card");
        tile.Padding = new Thickness(12, 9, 12, 9);
        tile.MouseEnter += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        tile.MouseLeave += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            add();
        };

        var name = new DockPanel();
        var glyph = new TextBlock { Text = type.Glyph, FontSize = 13, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        glyph.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        DockPanel.SetDock(glyph, Dock.Left);
        name.Children.Add(glyph);
        name.Children.Add(new TextBlock { Text = type.Name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });

        var description = new TextBlock { Text = type.Description, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
        description.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        tile.Child = new StackPanel { Children = { name, description } };
        return tile;
    }

    /// <param name="source">For a plugin's kind of widget, which one (<see cref="HomeWidget.Source"/>).</param>
    private void AddHomeWidget(WidgetType type, string? source)
    {
        HomeWidget widget = HomeWidget.Create(type);
        widget.Source = source;
        HomeWidgets.Add(widget);
        if (type.NeedsSetup || (source is not null && type.Options.Count > 0))
        {
            // The form takes the picker's place.
            OpenHomeForm(widget, isNew: true);
            return;
        }

        // While the picker still counts as open, or closing the sheet would do nothing and leave it showing.
        CloseHomeSheet(save: false);
        SaveHome();
    }

    /// <summary>A form for a widget's options, opened from its gear in edit mode, or straight after adding one that needs setting up.</summary>
    private void OpenHomeForm(HomeWidget widget, bool isNew)
    {
        if (TypeOf(widget) is not { } type)
        {
            return;
        }

        HomeSheetBody.Children.Clear();
        _homeFormFields.Clear();
        _homePickerOpen = false;
        _homeForm = (widget, isNew);

        TextBox? first = null;
        foreach (WidgetOption option in type.Options)
        {
            IReadOnlyList<(string Value, string Label)> choices = option.Choices is { } fixedChoices
                ? [.. fixedChoices.Select(c => (c, c))]
                : PluginCardChoices();
            string value = widget.Options.TryGetValue(option.Key, out string? set) ? set : option.Default;
            FrameworkElement editor = OptionEditor(option.Type, value, choices, out Func<string> read, out TextBox? box);
            first ??= box;
            _homeFormFields.Add((option.Key, read));
            HomeSheetBody.Children.Add(FormRow(option.Label, option.Hint, editor));
        }

        if (type.CanBeEmpty)
        {
            string current = widget.HideWhenEmpty ? WidgetOption.On : WidgetOption.Off;
            FrameworkElement editor = OptionEditor(WidgetOptionType.Toggle, current, [], out Func<string> read, out _);
            _homeFormFields.Add((nameof(HomeWidget.HideWhenEmpty), read));
            HomeSheetBody.Children.Add(FormRow("Hide when there is nothing to show", null, editor));
        }

        if (HomeSheetBody.Children.Count == 0)
        {
            HomeSheetBody.Children.Add(Hint($"{type.Name} has nothing to set up here."));
        }

        ShowHomeSheet(isNew ? $"Add {type.Name.ToLowerInvariant()}" : $"{type.Name} settings", canSave: true);
        if (first is not null)
        {
            SetHomeKeyboard(true);
            first.Focus();
            first.CaretIndex = first.Text.Length;
        }
    }

    /// <summary>What kind of widget this is: its built-in type, or for a plugin's widget the type its plugin registered while it runs.</summary>
    private WidgetType? TypeOf(HomeWidget widget) =>
        widget.Kind == WidgetKinds.PluginWidget && _pluginWidgets.FindType(widget.Source) is { } entry
            ? WidgetCatalog.ForPlugin(entry.Type)
            : WidgetCatalog.Find(widget.Kind);

    /// <summary>The plugin cards there are now, for a plugin card widget to show one of.</summary>
    private IReadOnlyList<(string Value, string Label)> PluginCardChoices() =>
        [.. _pluginCards.Snapshot().Select(entry => ($"{entry.PluginId}/{entry.Card.Id}", entry.Card.Label))];

    private FrameworkElement OptionEditor(
        WidgetOptionType kind,
        string value,
        IReadOnlyList<(string Value, string Label)> choices,
        out Func<string> read,
        out TextBox? box)
    {
        box = null;
        switch (kind)
        {
            case WidgetOptionType.Text:
            case WidgetOptionType.Lines:
            {
                var text = new TextBox { Text = value };
                text.SetResourceReference(StyleProperty, kind == WidgetOptionType.Lines ? "PillTextArea" : "PillTextBox");
                if (kind == WidgetOptionType.Lines)
                {
                    text.Height = 78;
                }
                else
                {
                    text.Padding = new Thickness(10, 5, 10, 5);
                }

                text.PreviewMouseLeftButtonDown += (_, _) => SetHomeKeyboard(true);
                text.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Escape)
                    {
                        e.Handled = true;
                        CloseHomeSheet(save: false);
                    }
                    else if (e.Key == Key.Enter && kind == WidgetOptionType.Text)
                    {
                        e.Handled = true;
                        CloseHomeSheet(save: true);
                    }
                };
                box = text;
                read = () => text.Text;
                return text;
            }

            case WidgetOptionType.Toggle:
            {
                bool on = value == WidgetOption.On;
                var toggle = new Button { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0), MinWidth = 52 };
                toggle.SetResourceReference(StyleProperty, "PillButton");
                void Show()
                {
                    toggle.Content = on ? "On" : "Off";
                    toggle.SetResourceReference(BackgroundProperty, on ? "AccentHoverBrush" : "ControlBrush");
                }

                toggle.Click += (_, _) =>
                {
                    on = !on;
                    Show();
                };
                Show();
                read = () => on ? WidgetOption.On : WidgetOption.Off;
                return toggle;
            }

            default:
            {
                if (choices.Count == 0)
                {
                    read = () => value;
                    return Hint("No plugin has a card to show right now. Switch one on in Settings.");
                }

                string chosen = choices.Any(c => c.Value == value) ? value : choices[0].Value;
                var buttons = new WrapPanel { Margin = new Thickness(-6, -6, 0, 0) };
                foreach ((string choice, string label) in choices)
                {
                    var button = new Button { Content = label, Tag = choice, Margin = new Thickness(6, 6, 0, 0) };
                    button.SetResourceReference(StyleProperty, "PillButton");
                    button.Click += (_, _) =>
                    {
                        chosen = choice;
                        Mark();
                    };
                    buttons.Children.Add(button);
                }

                void Mark()
                {
                    foreach (Button button in buttons.Children.OfType<Button>())
                    {
                        button.SetResourceReference(BackgroundProperty, (string)button.Tag == chosen ? "AccentHoverBrush" : "ControlBrush");
                    }
                }

                Mark();
                read = () => chosen;
                return buttons;
            }
        }
    }

    private static FrameworkElement FormRow(string label, string? hint, FrameworkElement editor)
    {
        var row = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var title = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) };
        title.SetResourceReference(StyleProperty, "CardLabel");
        row.Children.Add(title);
        row.Children.Add(editor);
        if (hint is not null)
        {
            row.Children.Add(Hint(hint));
        }

        return row;
    }

    private static TextBlock Hint(string text)
    {
        var hint = new TextBlock { Text = text, FontSize = 11, Margin = new Thickness(2, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        return hint;
    }

    /// <summary>
    /// What a widget on Home is: its card, wrapped in a host that adds the empty state and, in edit mode, the
    /// handles for moving, sizing, setting up and removing it.
    /// </summary>
    private abstract class HomeView
    {
        private readonly Grid _host = new();
        private readonly Border _empty = new();
        private readonly TextBlock _emptyText = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly Grid _chrome = new() { Cursor = Cursors.SizeAll, Background = Brushes.Transparent };
        private readonly TextBlock _chromeNote = new() { FontSize = 11, Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        private readonly Button _widthButton = new();
        private readonly Button _settingsButton = new();
        private readonly TextBlock _chromeGlyph = new() { FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center };
        private readonly TextBlock _chromeName = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        private FrameworkElement? _content;

        protected HomeView(NotchWindow owner, HomeWidget widget)
        {
            Owner = owner;
            Widget = widget;
            Type = owner.TypeOf(widget)!;

            _empty.SetResourceReference(StyleProperty, "Card");
            _empty.Child = _emptyText;
            _emptyText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
            _emptyText.FontSize = 12;

            // In edit mode the widget is a thing to pick up, not to use: the chrome covers it and takes the clicks.
            // The widget shows faintly through, so it can still be told apart from the others.
            _chrome.MouseLeftButtonDown += (_, e) => owner.OnHomeWidgetPressed(this, e);
            var backdrop = new Border { Opacity = 0.88 };
            backdrop.SetResourceReference(Border.BackgroundProperty, "IslandBrush");
            backdrop.SetResourceReference(Border.CornerRadiusProperty, "CardRadius");
            var outline = new Border { BorderThickness = new Thickness(1.5) };
            outline.SetResourceReference(Border.BorderBrushProperty, "TrackBrush");
            outline.SetResourceReference(Border.CornerRadiusProperty, "CardRadius");

            var name = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            _chromeGlyph.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            name.Children.Add(_chromeGlyph);
            name.Children.Add(_chromeName);
            _chromeNote.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
            name.Children.Add(_chromeNote);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 4, 0) };
            buttons.Children.Add(ChromeButton(_widthButton, "", () => owner.ToggleHomeWidth(Widget)));
            buttons.Children.Add(ChromeButton(_settingsButton, "", () => owner.OpenHomeForm(Widget, isNew: false), "Settings"));

            buttons.Children.Add(ChromeButton(new Button(), "", () => owner.RemoveHomeWidget(Widget), "Remove from Home"));
            _chrome.Children.Add(backdrop);
            _chrome.Children.Add(outline);
            _chrome.Children.Add(name);
            _chrome.Children.Add(buttons);
        }

        protected NotchWindow Owner { get; }

        public HomeWidget Widget { get; }

        /// <summary>For a plugin's widget, the type its plugin registered, which can come and go while the widget stays.</summary>
        public WidgetType Type { get; private set; }

        /// <summary>What goes into the row.</summary>
        public FrameworkElement Host
        {
            get
            {
                if (_content is null)
                {
                    _content = CreateContent();
                    _host.MinHeight = MinHeight;
                    _host.Children.Add(_content);
                    _host.Children.Add(_empty);
                    _host.Children.Add(_chrome);
                }

                return _host;
            }
        }

        /// <summary>The widget has nothing to show; see <see cref="HomeWidget.HideWhenEmpty"/>.</summary>
        public virtual bool IsEmpty => false;

        /// <summary>Said in place of the widget while it is empty.</summary>
        protected virtual string EmptyText => "";

        protected virtual double MinHeight => 120;

        /// <summary>Builds the card once; built-in cards hand over the one from the XAML.</summary>
        protected abstract FrameworkElement CreateContent();

        /// <summary>Re-reads the options and repaints in the current theme.</summary>
        public virtual void Refresh()
        {
        }

        /// <summary>The user saved the widget's form.</summary>
        public virtual void OptionsChanged() => Refresh();

        /// <summary>Once a second while Home is on screen.</summary>
        public virtual void Tick(DateTime now)
        {
        }

        /// <summary>The widget left Home; a built-in card goes back where code can still reach it.</summary>
        public virtual void Release()
        {
            _host.Children.Clear();
            (_host.Parent as Panel)?.Children.Remove(_host);
        }

        /// <summary>
        /// Whether the widget sits on one of the look's coloured tiles. Those that colour what they show by its state
        /// (agents, deadlines, usage) and what plugins draw stay on a plain one, where every colour reads.
        /// </summary>
        public virtual bool TakesTileColor => Widget.Kind is not (WidgetKinds.Agents or WidgetKinds.Deadlines or WidgetKinds.Usage or WidgetKinds.Plugin or WidgetKinds.PluginWidget);

        /// <summary>Puts the widget in the look: on a coloured tile or not, and with its name on top or, in a list, at the left.</summary>
        public void ApplyLook(bool asList, ResourceDictionary? tile)
        {
            _ = Host;
            _host.MinHeight = asList ? 0 : MinHeight;
            Colour(_content!, tile);
            if (_content is Border { Child: DockPanel { Children.Count: > 0 } dock })
            {
                var header = (FrameworkElement)dock.Children[0];
                if (header is TextBlock or DockPanel or StackPanel)
                {
                    DockPanel.SetDock(header, asList ? Dock.Left : Dock.Top);
                    header.Width = asList ? ListNameWidth : double.NaN;
                    header.VerticalAlignment = asList ? VerticalAlignment.Top : VerticalAlignment.Stretch;
                    header.Margin = asList ? new Thickness(0, 5, 14, 0) : default;
                    if (header is StackPanel labels)
                    {
                        labels.Orientation = asList ? Orientation.Vertical : Orientation.Horizontal;
                        for (int i = 1; i < labels.Children.Count; i++)
                        {
                            ((FrameworkElement)labels.Children[i]).Margin = asList ? new Thickness(0, 2, 0, 0) : new Thickness(6, 0, 0, 0);
                        }
                    }
                    else if (header is DockPanel row)
                    {
                        // The name on top and the button under it, rather than side by side.
                        foreach (Button button in row.Children.OfType<Button>())
                        {
                            DockPanel.SetDock(button, asList ? Dock.Bottom : Dock.Right);
                            button.HorizontalAlignment = asList ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
                            button.Margin = asList ? new Thickness(0, 8, 0, 0) : new Thickness(0, -3, -6, -3);
                        }
                    }
                }
            }
        }

        private const double ListNameWidth = 104;

        /// <summary>Gives a tile the look's colour and the ink that reads on it, or takes them away again.</summary>
        public static void Colour(FrameworkElement card, ResourceDictionary? tile)
        {
            if (card.Resources.MergedDictionaries.Count == (tile is null ? 0 : 1) && (tile is null || ReferenceEquals(card.Resources.MergedDictionaries[0], tile)))
            {
                return;
            }

            card.Resources.MergedDictionaries.Clear();
            if (tile is not null)
            {
                card.Resources.MergedDictionaries.Add(tile);
                card.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextBrush");
            }
            else
            {
                card.ClearValue(System.Windows.Documents.TextElement.ForegroundProperty);
            }
        }

        public void UpdateChrome(bool editing)
        {
            Type = Owner.TypeOf(Widget) ?? Type;
            _chromeGlyph.Text = Type.Glyph;
            _chromeName.Text = Type.Name;
            _settingsButton.Visibility = Type.Options.Count > 0 || Type.CanBeEmpty ? Visibility.Visible : Visibility.Collapsed;

            bool empty = IsEmpty;
            _ = Host;
            _content!.Visibility = empty ? Visibility.Hidden : Visibility.Visible;
            _empty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            _emptyText.Text = EmptyText;
            _chromeNote.Text = empty && Widget.HideWhenEmpty && Type.CanBeEmpty ? "Hidden while empty" : "";
            _chromeNote.Visibility = _chromeNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _chrome.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
            _widthButton.Content = "\uE740";
            _widthButton.Visibility = Owner._homeAsList ? Visibility.Collapsed : Visibility.Visible;
            _widthButton.ToolTip = $"Size: {Widget.TileSize} (click for {HomeLayout.NextSize(Widget.TileSize)})";
        }

        private static Button ChromeButton(Button button, string glyph, Action click, string? tip = null)
        {
            button.SetResourceReference(StyleProperty, "IconButton");
            button.Width = button.Height = 26;
            button.FontSize = 11;
            button.Content = glyph;
            button.ToolTip = tip;
            // A button handles its own press, so pressing one does not pick the widget up.
            button.Click += (_, e) =>
            {
                e.Handled = true;
                click();
            };
            return button;
        }

        /// <summary>A small inner card, for figures in a widget's detail view.</summary>
        public static Border Tile()
        {
            var tile = new Border();
            tile.SetResourceReference(StyleProperty, "Card");
            return tile;
        }

        public static TextBlock Caption(string text) => Label(text);

        protected static Border Card()
        {
            var card = new Border();
            card.SetResourceReference(StyleProperty, "Card");
            return card;
        }

        protected static TextBlock Label(string text)
        {
            var label = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis };
            label.SetResourceReference(StyleProperty, "CardLabel");
            return label;
        }

        protected static TextBlock Secondary(string text = "", double size = 11)
        {
            var block = new TextBlock { Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis };
            block.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
            return block;
        }

        /// <summary>
        /// Focus left one of this widget's text boxes. The notch gives the keyboard back unless it went to
        /// something else in the notch, such as another box, or a form is open.
        /// </summary>
        protected void ReleaseKeyboard(KeyboardFocusChangedEventArgs e)
        {
            if (!Owner.HomeSheetOpen && !(e.NewFocus is DependencyObject next && Owner.IsAncestorOf(next)))
            {
                Owner.SetHomeKeyboard(false);
            }
        }

        protected static Button Pill(string text)
        {
            var button = new Button { Content = text, Margin = new Thickness(6, 6, 0, 0) };
            button.SetResourceReference(StyleProperty, "PillButton");
            return button;
        }
    }

    /// <summary>One of the cards declared in the XAML, which the rest of the window keeps filling in wherever it is.</summary>
    private sealed class BuiltInView(NotchWindow owner, HomeWidget widget, FrameworkElement card, Func<bool> isEmpty, string emptyText, double minHeight)
        : HomeView(owner, widget)
    {
        public override bool IsEmpty => isEmpty();

        protected override string EmptyText => emptyText;

        protected override double MinHeight => minHeight;

        protected override FrameworkElement CreateContent()
        {
            (card.Parent as Panel)?.Children.Remove(card);
            return card;
        }

        public override void Release()
        {
            base.Release();
            card.Visibility = Visibility.Visible;
            Owner.HomeParts.Children.Add(card);
        }
    }
}
