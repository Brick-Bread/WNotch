using Notch.Platform.Interop;

namespace Notch.Platform.Display;

/// <summary>Finds out whether an app's window is somewhere on the screen.</summary>
public static class WindowsUnder
{
    /// <summary>
    /// True when an ordinary application window reaches into <paramref name="area"/>. Always-on-top windows do not count:
    /// they are mostly overlays, which stretch over the screen without the user seeing them.
    /// </summary>
    /// <param name="ownWindow">The notch window, which never counts.</param>
    public static bool Any(PixelRect area, nint ownWindow) => FullscreenDetector.AnyOrdinaryWindowIn(area, ownWindow);
}
