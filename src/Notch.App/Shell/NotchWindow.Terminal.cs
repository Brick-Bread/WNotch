using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Notch.App.Terminal;
using Notch.Core.Terminal;
using Notch.Platform.Display;

namespace Notch.App.Shell;

// Tab switching and the Terminal tab.
public partial class NotchWindow
{
    /// <summary>Raised when the user clicks the settings button on the tab strip.</summary>
    public event Action? SettingsRequested;

    private NotchTab _tab = NotchTab.Home;
    private string _terminalFolder = "";
    private IReadOnlyList<TerminalProfile> _terminalProfiles = [];

    /// <summary>Wheel movement over the tabs that has not added up to a step yet.</summary>
    private int _tabWheel;

    private enum NotchTab
    {
        Home,
        Terminal,
        Stats,
        Shelf,
        Clipboard,
        Plugins,
        Page,
        Palette,
    }

    /// <summary>Something in the notch is taking keyboard input, so it must not close under the user while it has focus.</summary>
    private bool KeyboardInUse => _expanded && IsActive && (_tab is NotchTab.Terminal or NotchTab.Clipboard or NotchTab.Palette || PageTakesInput || _timerEntryOpen || _homeKeyboard);

    /// <summary>Selects a tab by name ("home", "terminal", "stats", "shelf", "plugins"); unknown names are ignored.</summary>
    public void ShowTab(string name)
    {
        if (Enum.TryParse(name, ignoreCase: true, out NotchTab tab))
        {
            if (tab == NotchTab.Clipboard && !_settings.ClipboardHistory && !_clipboardDemo)
            {
                _activities.Publish(new Notch.Core.Activities.Activity
                {
                    Id = "notice.clipboard-off",
                    Tier = Notch.Core.Activities.ActivityTier.Transient,
                    Title = "Clipboard history is off",
                    Detail = "Switch it on in Settings",
                    Lifetime = TimeSpan.FromSeconds(3),
                });
                return;
            }

            (tab switch
            {
                NotchTab.Terminal => TabTerminal,
                NotchTab.Stats => TabStats,
                NotchTab.Shelf => TabShelf,
                NotchTab.Clipboard => TabClipboard,
                NotchTab.Plugins => TabPlugins,
                _ => TabHome,
            }).IsChecked = true;
        }
    }

    /// <summary>Switches to the Terminal tab and starts a session there.</summary>
    public void OpenTerminal(TerminalProfile profile)
    {
        TabTerminal.IsChecked = true;
        OpenSession(profile);
    }

    private void InitializeTerminal()
    {
        // The WebView2 is put there when the first session opens.
        _terminal.Bridge.Host = TerminalHost;
        SessionStrip.ItemsSource = _terminal.Sessions;
        _terminal.Sessions.CollectionChanged += (_, _) => UpdateTerminalEmpty();

        TabHome.Checked += (_, _) => SelectTab(NotchTab.Home);
        TabTerminal.Checked += (_, _) => SelectTab(NotchTab.Terminal);
        TabStats.Checked += (_, _) => SelectTab(NotchTab.Stats);
        TabShelf.Checked += (_, _) => SelectTab(NotchTab.Shelf);
        TabPlugins.Checked += (_, _) => SelectTab(NotchTab.Plugins);

        // The wheel over the row of tabs steps through them; a background lets the gaps between them catch it too.
        TabStrip.Background = System.Windows.Media.Brushes.Transparent;
        TabStrip.PreviewMouseWheel += OnTabStripWheel;

        ShowTerminalLaunchers();
        OpenSettingsButton.Click += (_, _) => SettingsRequested?.Invoke();
        TerminalFolder.Click += (_, _) => ShowFolderMenu();

        // Checking the recent folders can hang for seconds on a network or USB drive that is gone, so the
        // window starts in the user's folder and moves to the most recent one that exists once that is known.
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _terminalFolder = home;
        UpdateFolderButton();
        string[] recent = [.. _settings.RecentFolders];
        _ = Task.Run(() =>
        {
            if (recent.FirstOrDefault(Directory.Exists) is { } folder)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    // Unless the user picked a folder in the meantime.
                    if (ReferenceEquals(_terminalFolder, home))
                    {
                        _terminalFolder = folder;
                        UpdateFolderButton();
                        if (_tab == NotchTab.Terminal)
                        {
                            RefreshLibrary();
                        }
                    }
                });
            }
        });

        // Clicking another window is how the user leaves a focused terminal.
        Deactivated += (_, _) => CloseForClickAway();
    }

    /// <summary>The presets from the settings, which the launcher buttons and <c>--open=</c> start.</summary>
    public IReadOnlyList<TerminalProfile> TerminalProfiles => _terminalProfiles;

    /// <summary>Draws one "+ name" button per preset in the settings.</summary>
    private void ShowTerminalLaunchers()
    {
        _terminalProfiles = TerminalPresets.FromLines(_settings.TerminalPresets);
        TerminalLaunchers.Children.Clear();
        var style = (Style)FindResource("PillButton");
        foreach (TerminalProfile profile in _terminalProfiles)
        {
            var button = new Button
            {
                Style = style,
                Content = "+ " + profile.DisplayName,
                ToolTip = TerminalPresets.ToLine(profile),
            };
            button.Click += (_, _) => OpenSession(profile);
            TerminalLaunchers.Children.Add(button);
        }

        // Looking for OpenChamber reads the registry and the disk, so it is done off the UI thread and its
        // button added after the others. A newer call of this method replaces the buttons and looks again.
        int generation = ++_launcherGeneration;
        _ = Task.Run(() =>
        {
            if (Notch.App.Agents.OpenChamberLauncher.IsInstalled())
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (generation == _launcherGeneration)
                    {
                        AddOpenChamberLauncher(style);
                    }
                });
            }
        });
    }

    /// <summary>Counts the times the launcher buttons were drawn, so a late OpenChamber check for an older set is dropped.</summary>
    private int _launcherGeneration;

    /// <summary>OpenChamber is not a terminal program, but a folder picked here can be opened in it too.</summary>
    private void AddOpenChamberLauncher(Style style)
    {
        var openChamber = new Button
        {
            Style = style,
            Content = "OpenChamber ↗",
            ToolTip = "Open this folder in a new OpenChamber session",
        };
        openChamber.Click += async (_, _) =>
        {
            openChamber.IsEnabled = false;
            try
            {
                if (!await Notch.App.Agents.OpenChamberLauncher.OpenFolderAsync(_terminalFolder))
                {
                    Notice("notice.openchamber", "Opened OpenChamber", "Pick the folder there; Notch could not open it for you");
                }
            }
            finally
            {
                openChamber.IsEnabled = true;
            }
        };
        TerminalLaunchers.Children.Add(openChamber);
    }

    /// <summary>
    /// Scrolling down over the tabs goes to the next one, up to the one before; it stops at either end. A touchpad
    /// sends many small steps, which add up to one notch of a mouse wheel before the tab changes.
    /// </summary>
    private void OnTabStripWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (Math.Sign(e.Delta) != Math.Sign(_tabWheel))
        {
            _tabWheel = 0;
        }

        _tabWheel += e.Delta;
        if (Math.Abs(_tabWheel) < Mouse.MouseWheelDeltaForOneLine)
        {
            return;
        }

        int step = _tabWheel < 0 ? 1 : -1;
        _tabWheel = 0;
        RadioButton[] tabs = [.. TabStrip.Children.OfType<RadioButton>().Where(t => t.IsVisible && t.IsEnabled)];
        int current = Array.FindIndex(tabs, t => t.IsChecked == true);
        int next = current + step;
        if (current >= 0 && next >= 0 && next < tabs.Length)
        {
            tabs[next].IsChecked = true;
        }
    }

    private void SelectTab(NotchTab tab)
    {
        bool switched = _tab != tab && _expanded;
        _tab = tab;

        // Whatever box of a page's own view had the keyboard is gone with the page.
        _pageViewKeyboard = false;
        HomePanel.Visibility = tab == NotchTab.Home ? Visibility.Visible : Visibility.Collapsed;
        TerminalPanel.Visibility = tab == NotchTab.Terminal ? Visibility.Visible : Visibility.Collapsed;
        StatsPanel.Visibility = tab == NotchTab.Stats ? Visibility.Visible : Visibility.Collapsed;
        ShelfPanel.Visibility = tab == NotchTab.Shelf ? Visibility.Visible : Visibility.Collapsed;
        PluginsPanel.Visibility = tab == NotchTab.Plugins ? Visibility.Visible : Visibility.Collapsed;
        ClipboardPanel.Visibility = tab == NotchTab.Clipboard ? Visibility.Visible : Visibility.Collapsed;
        PalettePanel.Visibility = tab == NotchTab.Palette ? Visibility.Visible : Visibility.Collapsed;
        PagePanel.Visibility = tab == NotchTab.Page ? Visibility.Visible : Visibility.Collapsed;

        // The new tab eases in while the island springs to its size, rather than popping in.
        if (switched && new UIElement[] { HomePanel, TerminalPanel, StatsPanel, ShelfPanel, PluginsPanel, ClipboardPanel, PalettePanel, PagePanel }
            .FirstOrDefault(p => p.Visibility == Visibility.Visible) is { } shown)
        {
            shown.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
            });
        }

        if (tab != NotchTab.Home)
        {
            SetTimerEntryOpen(false);
            LeaveHomeEditing();
        }

        UpdateHomeEditButton();

        Refresh();
        UpdateKeyboardInteraction();
        UpdateStatsTimer();
        if (tab == NotchTab.Page)
        {
            ShowPage();
            FocusPageInput();
        }

        if (tab == NotchTab.Terminal)
        {
            RefreshLibrary();
            FocusTerminal();
        }

        if (tab == NotchTab.Clipboard)
        {
            UpdateClipboardList();
            Activate();
            ClipboardSearch.Focus();
        }
    }

    /// <summary>
    /// The notch normally refuses activation so it never steals focus. While the terminal is
    /// showing, or a timer length is being typed, it has to accept it or it could not receive
    /// keystrokes.
    /// </summary>
    private void UpdateKeyboardInteraction()
    {
        bool terminal = _expanded && _tab == NotchTab.Terminal;
        if (_hwnd != 0)
        {
            OverlayWindow.SetNoActivate(_hwnd, !(terminal || (_expanded && (_timerEntryOpen || _homeKeyboard || PageTakesInput || _tab is NotchTab.Clipboard or NotchTab.Palette))));
        }

        _terminal.IsViewing = terminal;
    }

    private void FocusTerminal()
    {
        if (_terminal.Sessions.Count == 0 || !_expanded)
        {
            return;
        }

        Activate();
        _terminal.Bridge.Focus();
    }

    private void OpenSession(TerminalProfile profile) => OpenSession(profile, _terminalFolder);

    private async void OpenSession(TerminalProfile profile, string folder)
    {
        _settings.RememberFolder(folder);
        _settingsStore.Save(_settings);

        try
        {
            await _terminal.OpenAsync(profile, folder);
            FocusTerminal();
        }
        catch (Exception e)
        {
            // Most likely the WebView2 runtime is missing or broken.
            TerminalEmpty.Text = "The terminal could not start: " + e.Message;
            TerminalEmpty.Visibility = Visibility.Visible;
        }
    }

    private void UpdateTerminalEmpty() =>
        TerminalEmpty.Visibility = _terminal.Sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnSessionTabClicked(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is TerminalSession session)
        {
            _terminal.Activate(session);
            FocusTerminal();
        }
    }

    private void OnSessionCloseClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is TerminalSession session)
        {
            _terminal.Close(session);
            FocusTerminal();
        }
    }

    private void ShowFolderMenu()
    {
        var menu = new ContextMenu { PlacementTarget = TerminalFolder };
        foreach (string folder in _settings.RecentFolders.Where(Directory.Exists))
        {
            var item = new MenuItem { Header = folder.Replace("_", "__"), IsChecked = folder == _terminalFolder };
            item.Click += (_, _) => SetTerminalFolder(folder);
            menu.Items.Add(item);
        }

        if (menu.Items.Count > 0)
        {
            menu.Items.Add(new Separator());
        }

        var browse = new MenuItem { Header = "Browse…" };
        browse.Click += (_, _) => BrowseForFolder();
        menu.Items.Add(browse);

        // The menu reaches outside the island, and opening it must not read as clicking away.
        menu.Closed += (_, _) =>
        {
            _folderMenuOpen = false;
            if (!PointerOverIsland())
            {
                ScheduleExpanded(false, CloseDelay);
            }
        };
        _folderMenuOpen = true;
        menu.IsOpen = true;
    }

    /// <summary>Set while the terminal folder menu is showing, which reaches outside the island.</summary>
    private bool _folderMenuOpen;

    private void BrowseForFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Folder for new terminal sessions",
            InitialDirectory = _terminalFolder,
        };

        if (dialog.ShowDialog(this) == true)
        {
            SetTerminalFolder(dialog.FolderName);
        }
    }

    private void SetTerminalFolder(string folder)
    {
        _terminalFolder = folder;
        _settings.RememberFolder(folder);
        _settingsStore.Save(_settings);
        UpdateFolderButton();
        RefreshLibrary();
    }

    private void UpdateFolderButton()
    {
        string name = Path.GetFileName(_terminalFolder.TrimEnd('\\', '/'));
        TerminalFolder.Content = "\U0001F4C1 " + (name.Length > 0 ? name : _terminalFolder);
        TerminalFolder.ToolTip = $"New sessions start in {_terminalFolder}";
    }
}
