namespace Notch.Core.Settings;

/// <summary>The shape the pill takes against the edge of the screen.</summary>
public enum NotchStyle
{
    /// <summary>Grows out of the screen edge like a camera notch: flat against it, rounded away from it.</summary>
    Notch,

    /// <summary>A pill rounded all the way around that floats a little clear of the edge.</summary>
    Island,
}

/// <summary>Where on the display the pill sits.</summary>
public enum NotchPosition
{
    /// <summary>Middle of the top edge; the panel opens downwards.</summary>
    TopCenter,

    /// <summary>In the taskbar's far left corner; the panel opens upwards.</summary>
    TaskbarLeft,
}

/// <summary>How the open notch's pages are switched between.</summary>
public enum NotchNavigation
{
    /// <summary>What suits the notch's place: <see cref="Top"/> at the top of the screen, <see cref="Dock"/> in the taskbar.</summary>
    Automatic,

    /// <summary>Tabs in a row along the top.</summary>
    Top,

    /// <summary>Tabs in a floating dock along the bottom.</summary>
    Dock,

    /// <summary>Tabs in a column down the left side.</summary>
    Rail,

    /// <summary>No tabs: a dot per page at the bottom, and a sideways swipe on a touchpad goes from one to the next.</summary>
    Pages,
}

public static class NotchNavigations
{
    /// <summary>The navigation to draw: the chosen one, or for <see cref="NotchNavigation.Automatic"/> the one for the notch's place.</summary>
    public static NotchNavigation Resolve(NotchNavigation chosen, bool atBottom) => chosen switch
    {
        NotchNavigation.Top or NotchNavigation.Dock or NotchNavigation.Rail or NotchNavigation.Pages => chosen,
        _ => atBottom ? NotchNavigation.Dock : NotchNavigation.Top,
    };
}
