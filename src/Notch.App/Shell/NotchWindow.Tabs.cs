using System.Windows;
using System.Windows.Controls;
using Notch.Core.Shell;

namespace Notch.App.Shell;

// Which of the open notch's pages have a tab, and in what order: what the user chose in Settings, for the pages that
// have something to show (the clipboard while its history is on, the Plugins tab while a plugin has a card).
public partial class NotchWindow
{
    private bool _clipboardTabAvailable;
    private bool _pluginsTabAvailable;

    /// <summary>The settings key of a tab: one of Notch's own pages, or a plugin's page.</summary>
    private string TabKey(RadioButton tab)
    {
        if (tab == TabHome)
        {
            return NotchPages.Home;
        }

        if (tab == TabTerminal)
        {
            return NotchPages.Terminal;
        }

        if (tab == TabStats)
        {
            return NotchPages.Stats;
        }

        if (tab == TabShelf)
        {
            return NotchPages.Shelf;
        }

        if (tab == TabClipboard)
        {
            return NotchPages.Clipboard;
        }

        if (tab == TabPlugins)
        {
            return NotchPages.Plugins;
        }

        foreach (KeyValuePair<(string PluginId, string PageId), RadioButton> page in _pageTabs)
        {
            if (page.Value == tab)
            {
                return NotchPages.PluginPageKey(page.Key.PluginId, page.Key.PageId);
            }
        }

        return "";
    }

    /// <summary>Shows the tabs the user wants, of the pages that have something to show, in the user's order.</summary>
    private void UpdateTabs()
    {
        _settings.Pages ??= NotchPages.Defaults();
        List<NotchPageSetting> pages = _settings.Pages;
        RadioButton[] tabs = [.. TabStrip.Children.OfType<RadioButton>()];
        foreach (RadioButton tab in tabs)
        {
            string key = TabKey(tab);
            bool available = key switch
            {
                NotchPages.Clipboard => _clipboardTabAvailable,
                NotchPages.Plugins => _pluginsTabAvailable,
                _ => true,
            };
            tab.Visibility = available && NotchPages.IsShown(pages, key) ? Visibility.Visible : Visibility.Collapsed;
        }

        // In the user's order; pages the list does not have yet (a new plugin's) after the rest, as they came.
        RadioButton[] ordered = [.. tabs.Select((tab, index) => (tab, index))
            .OrderBy(t => NotchPages.Rank(pages, TabKey(t.tab)))
            .ThenBy(t => t.index)
            .Select(t => t.tab)];
        if (!ordered.SequenceEqual(tabs))
        {
            TabStrip.Children.Clear();
            foreach (RadioButton tab in ordered)
            {
                TabStrip.Children.Add(tab);
            }
        }

        // The page showing lost its tab: back to Home, which is always there.
        if (tabs.FirstOrDefault(t => t.IsChecked == true) is { Visibility: not Visibility.Visible })
        {
            TabHome.IsChecked = true;
        }

        // Another set of tabs may fit another way, and the rail and Home's height follow them.
        ApplyNavigation();
    }
}
