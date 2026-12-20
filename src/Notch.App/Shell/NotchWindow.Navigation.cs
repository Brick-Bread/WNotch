using System.Windows;
using System.Windows.Controls;

namespace Notch.App.Shell;

// Where the open notch's tabs are. A notch in the taskbar opens upwards from the bottom of the screen, so its tabs are a
// floating dock along its bottom edge, next to where the pointer comes from; a notch at the top keeps them in a row
// along the top, for the same reason. Either way they are pinned to the left: the tabs, then the edit and settings
// buttons after a divider.
public partial class NotchWindow
{
    /// <summary>A tab in the dock: a little larger than in the row, to be easy to hit.</summary>
    private const double DockTabSize = 30;

    /// <summary>How much taller the dock (with its padding and the gap above it) is than the row of tabs.</summary>
    private const double DockExtraHeight = 22;

    /// <summary>The tabs are a dock at the bottom: the notch sits at the bottom of the screen.</summary>
    private bool DockNavigation => _placement.AtBottom;

    private bool _dockShown;

    /// <summary>Puts the tabs where the notch's place says, and draws them as a dock or a row.</summary>
    private void ApplyNavigation()
    {
        bool dock = DockNavigation;
        _dockShown = dock;
        Grid.SetRow(NavBar, dock ? 2 : 0);
        NavBar.HorizontalAlignment = HorizontalAlignment.Left;
        NavBar.Margin = dock ? new Thickness(0, 10, 0, 0) : new Thickness(0);
        NavBar.Padding = dock ? new Thickness(6, 4, 6, 4) : new Thickness(0);
        NavBar.CornerRadius = dock ? new CornerRadius((DockTabSize / 2) + 4) : new CornerRadius(0);
        NavBar.BorderThickness = dock ? new Thickness(1) : new Thickness(0);
        if (dock)
        {
            NavBar.SetResourceReference(Border.BackgroundProperty, "ControlBrush");
            NavBar.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        }
        else
        {
            NavBar.ClearValue(Border.BackgroundProperty);
            NavBar.ClearValue(Border.BorderBrushProperty);
        }

        // Everything follows the tabs, left to right: docked to the right of a panel that is only as wide as it.
        DockPanel.SetDock(TabStrip, Dock.Right);
        NavDivider.Visibility = Visibility.Visible;

        foreach (RadioButton tab in TabStrip.Children.OfType<RadioButton>())
        {
            if (_pageTabPages.TryGetValue(tab, out var page))
            {
                ShowPageTab(tab, page);
            }
            else
            {
                tab.Width = dock ? DockTabSize : 24;
                tab.Height = dock ? DockTabSize : 24;
            }
        }

        foreach (Button button in new[] { HomeEditButton, OpenSettingsButton })
        {
            button.Width = button.Height = dock ? DockTabSize : 24;
        }
    }
}
