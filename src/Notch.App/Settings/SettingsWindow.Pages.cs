using System.Windows;
using System.Windows.Controls;
using Notch.Core.Plugins;
using Notch.Core.Shell;

namespace Notch.App.Settings;

// The open notch's pages in Settings > Appearance: a tick box for each, and buttons to move it up and down.
public partial class SettingsWindow
{
    /// <summary>The list as edited; saved with the rest.</summary>
    private List<NotchPageSetting> _pages = NotchPages.Defaults();

    private void ShowPages()
    {
        // Plugin pages that are running and not in the list yet are offered at the end, shown, as the notch shows them.
        Dictionary<string, string> pluginTitles = _plugins.Pages.Snapshot()
            .GroupBy(e => NotchPages.PluginPageKey(e.PluginId, e.Page.Id))
            .ToDictionary(g => g.Key, g => g.First().Page.Title);
        foreach (string key in pluginTitles.Keys.Where(k => _pages.All(p => p.Key != k)))
        {
            _pages.Add(new NotchPageSetting { Key = key });
        }

        PageList.Children.Clear();
        for (int i = 0; i < _pages.Count; i++)
        {
            NotchPageSetting page = _pages[i];
            int index = i;
            bool plugin = NotchPages.IsPluginPage(page.Key);
            bool running = !plugin || pluginTitles.ContainsKey(page.Key);
            string name = plugin
                ? (pluginTitles.TryGetValue(page.Key, out string? title) ? title : page.Key["page:".Length..]) + (running ? "  (plugin)" : "  (plugin, not running)")
                : NotchPages.Name(page.Key);

            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1), LastChildFill = true };

            Button Move(string glyph, string tip, int by)
            {
                var button = new Button
                {
                    Content = glyph,
                    ToolTip = tip,
                    Width = 28,
                    Height = 24,
                    Padding = new Thickness(0),
                    Margin = new Thickness(4, 0, 0, 0),
                    FontSize = 10,
                    IsEnabled = index + by >= 0 && index + by < _pages.Count,
                };
                button.SetResourceReference(FontFamilyProperty, "IconFont");
                button.Click += (_, _) =>
                {
                    (_pages[index], _pages[index + by]) = (_pages[index + by], _pages[index]);
                    ShowPages();
                };
                DockPanel.SetDock(button, Dock.Right);
                return button;
            }

            row.Children.Add(Move("", "Move down", 1));
            row.Children.Add(Move("", "Move up", -1));
            bool home = page.Key == NotchPages.Home;
            var tick = new CheckBox
            {
                Content = name,
                IsChecked = page.Shown || home,
                IsEnabled = !home,
                ToolTip = home ? "Home always stays, so the notch always has somewhere to open to." : null,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = running ? 1 : 0.6,
            };
            tick.Checked += (_, _) => page.Shown = true;
            tick.Unchecked += (_, _) => page.Shown = false;
            row.Children.Add(tick);
            PageList.Children.Add(row);
        }
    }
}
