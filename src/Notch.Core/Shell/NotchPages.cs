namespace Notch.Core.Shell;

/// <summary>One of the open notch's pages in the user's list: which, and whether its tab shows.</summary>
public sealed class NotchPageSetting
{
    /// <summary>One of <see cref="NotchPages.BuiltIn"/>, or "page:plugin-id/page-id" for a plugin's page.</summary>
    public string Key { get; set; } = "";

    public bool Shown { get; set; } = true;
}

/// <summary>The open notch's pages, which the user can hide and put in order in Settings. Home always shows.</summary>
public static class NotchPages
{
    public const string Home = "home";
    public const string Terminal = "terminal";
    public const string Stats = "stats";
    public const string Shelf = "shelf";
    public const string Clipboard = "clipboard";
    public const string Plugins = "plugins";

    /// <summary>Notch's own pages, in the order they have always had.</summary>
    public static IReadOnlyList<string> BuiltIn { get; } = [Home, Terminal, Stats, Shelf, Clipboard, Plugins];

    /// <summary>The key of a plugin's page.</summary>
    public static string PluginPageKey(string pluginId, string pageId) => $"page:{pluginId}/{pageId}";

    public static bool IsPluginPage(string key) => key.StartsWith("page:", StringComparison.Ordinal);

    public static string Name(string key) => key switch
    {
        Home => "Home",
        Terminal => "Terminal",
        Stats => "Stats",
        Shelf => "Shelf",
        Clipboard => "Clipboard (while its history is on)",
        Plugins => "Plugins (while a plugin has cards)",
        _ => key,
    };

    public static List<NotchPageSetting> Defaults() => [.. BuiltIn.Select(key => new NotchPageSetting { Key = key })];

    /// <summary>
    /// Each page once, in the saved order: empty and repeated keys are dropped, Notch's own pages missing from an older
    /// list are added at the end, shown, and Home is always shown. Plugin pages are kept, also while their plugin is off.
    /// </summary>
    public static List<NotchPageSetting> Normalize(IEnumerable<NotchPageSetting?>? saved)
    {
        var result = new List<NotchPageSetting>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (NotchPageSetting? page in saved ?? [])
        {
            if (page is null || string.IsNullOrWhiteSpace(page.Key) || (!BuiltIn.Contains(page.Key) && !IsPluginPage(page.Key)) || !seen.Add(page.Key))
            {
                continue;
            }

            result.Add(new NotchPageSetting { Key = page.Key, Shown = page.Shown || page.Key == Home });
        }

        foreach (string key in BuiltIn.Where(seen.Add))
        {
            result.Add(new NotchPageSetting { Key = key });
        }

        return result;
    }

    /// <summary>Whether the user lets a page's tab show. A page the list does not have yet, such as a new plugin's, shows.</summary>
    public static bool IsShown(IReadOnlyList<NotchPageSetting> pages, string key) =>
        key == Home || pages.FirstOrDefault(p => p.Key == key)?.Shown != false;

    /// <summary>Where a page goes among the tabs: its place in the list, and pages the list does not have after all of them.</summary>
    public static int Rank(IReadOnlyList<NotchPageSetting> pages, string key)
    {
        for (int i = 0; i < pages.Count; i++)
        {
            if (pages[i].Key == key)
            {
                return i;
            }
        }

        return pages.Count;
    }
}
