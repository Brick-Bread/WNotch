using Notch.Core.Shell;

namespace Notch.Core.Tests;

public class NotchPagesTests
{
    [Fact]
    public void Home_always_shows_and_missing_pages_are_added()
    {
        List<NotchPageSetting> pages = NotchPages.Normalize(
        [
            new() { Key = NotchPages.Stats, Shown = false },
            new() { Key = NotchPages.Home, Shown = false },
            new() { Key = "page:acme.status/live" },
            new() { Key = "nonsense" },
            new() { Key = NotchPages.Stats },
        ]);

        Assert.Equal(NotchPages.Stats, pages[0].Key);
        Assert.False(pages[0].Shown);
        Assert.True(pages.Single(p => p.Key == NotchPages.Home).Shown);
        Assert.Equal("page:acme.status/live", pages[2].Key);
        Assert.Equal(NotchPages.BuiltIn.Count + 1, pages.Count);
        Assert.DoesNotContain(pages, p => p.Key == "nonsense");
    }

    [Fact]
    public void Pages_the_list_does_not_know_show_and_go_last()
    {
        List<NotchPageSetting> pages = NotchPages.Defaults();
        string fresh = NotchPages.PluginPageKey("acme.new", "page");

        Assert.True(NotchPages.IsShown(pages, fresh));
        Assert.Equal(pages.Count, NotchPages.Rank(pages, fresh));
        Assert.Equal(0, NotchPages.Rank(pages, NotchPages.Home));
    }

    [Fact]
    public void Hidden_pages_stay_hidden_but_home_cannot_be()
    {
        List<NotchPageSetting> pages = [new() { Key = NotchPages.Terminal, Shown = false }, new() { Key = NotchPages.Home, Shown = false }];

        Assert.False(NotchPages.IsShown(pages, NotchPages.Terminal));
        Assert.True(NotchPages.IsShown(pages, NotchPages.Home));
    }
}
