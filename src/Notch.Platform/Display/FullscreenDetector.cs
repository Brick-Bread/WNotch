using Notch.Core.Shell;
using Notch.Platform.Interop;

namespace Notch.Platform.Display;

public static unsafe class FullscreenDetector
{
    // Walking the window stack races with windows being created and destroyed; this bounds it.
    private const int MaxWindows = 2000;

    private static readonly string[] ShellClasses = ["Progman", "WorkerW", "Shell_TrayWnd", "XamlExplorerHostIslandWindow"];

    /// <summary>
    /// True when a fullscreen app (game, video, F11 browser) is what shows on <paramref name="display"/>:
    /// either it has the keyboard, or it is the uppermost application window there, as when the
    /// user is working on another display while a game runs on this one.
    /// </summary>
    /// <param name="ownWindow">The notch window, which never counts.</param>
    public static bool IsFullscreenAppOn(DisplayInfo display, nint ownWindow)
    {
        // Asked once a check rather than once for every window looked at.
        nint shell = NativeMethods.GetShellWindow();
        nint foreground = NativeMethods.GetForegroundWindow();
        if (foreground != 0 && foreground != ownWindow && NativeMethods.GetWindowRect(foreground, out RECT foregroundRect)
            && CoversDisplay(foreground, PixelRect.From(foregroundRect), display, shell))
        {
            return true;
        }

        return FullscreenRule.IsCovered(WindowsOn(display, ownWindow, shell));
    }

    /// <summary>See <see cref="WindowsUnder.Any"/>.</summary>
    internal static bool AnyOrdinaryWindowIn(PixelRect area, nint ownWindow)
    {
        nint shell = NativeMethods.GetShellWindow();
        int seen = 0;
        for (nint hwnd = NativeMethods.GetTopWindow(0); hwnd != 0 && seen < MaxWindows; hwnd = NativeMethods.GetWindow(hwnd, NativeMethods.GW_HWNDNEXT), seen++)
        {
            if (hwnd != ownWindow
                && hwnd != shell
                && IsApplicationWindow(hwnd, out long exStyle)
                && (exStyle & NativeMethods.WS_EX_TOPMOST) == 0
                && VisibleBounds(hwnd) is { Width: > 1, Height: > 1 } bounds
                && bounds.Intersects(area)
                && !IsShellClass(hwnd))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The part of a window that can be seen. GetWindowRect counts the invisible border it is resized by as well, which
    /// for a window maximised on one display hangs a few pixels into the next.
    /// </summary>
    private static PixelRect VisibleBounds(nint hwnd) =>
        NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out RECT rect, sizeof(RECT)) == 0
            || NativeMethods.GetWindowRect(hwnd, out rect)
            ? PixelRect.From(rect)
            : default;

    /// <summary>The application windows that overlap the display, uppermost first.</summary>
    private static IEnumerable<StackedWindow> WindowsOn(DisplayInfo display, nint ownWindow, nint shell)
    {
        int seen = 0;
        for (nint hwnd = NativeMethods.GetTopWindow(0); hwnd != 0 && seen < MaxWindows; hwnd = NativeMethods.GetWindow(hwnd, NativeMethods.GW_HWNDNEXT), seen++)
        {
            if (hwnd == ownWindow || !IsApplicationWindow(hwnd, out long exStyle))
            {
                continue;
            }

            if (!NativeMethods.GetWindowRect(hwnd, out RECT rect))
            {
                continue;
            }

            PixelRect bounds = PixelRect.From(rect);
            if (!bounds.Intersects(display.Bounds))
            {
                continue;
            }

            yield return new StackedWindow(CoversDisplay(hwnd, bounds, display, shell), (exStyle & NativeMethods.WS_EX_TOPMOST) != 0);
        }
    }

    /// <summary>
    /// Leaves out what the user does not see as a window of an app: hidden, minimised and
    /// cloaked windows (other virtual desktops, suspended store apps), and the click-through
    /// overlays that graphics drivers and chat apps keep stretched over the whole screen.
    /// </summary>
    private static bool IsApplicationWindow(nint hwnd, out long exStyle)
    {
        exStyle = 0;
        if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
        {
            return false;
        }

        exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        if ((exStyle & (NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT)) != 0)
        {
            return false;
        }

        return NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    /// <param name="bounds">The window's rectangle, already read by the caller.</param>
    /// <param name="shell">The desktop's shell window, which never counts.</param>
    private static bool CoversDisplay(nint hwnd, PixelRect bounds, DisplayInfo display, nint shell)
    {
        // The cheap tests first: most windows are smaller than the display.
        if (hwnd == shell || !bounds.Contains(display.Bounds))
        {
            return false;
        }

        if (NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST) != display.Handle)
        {
            return false;
        }

        // A maximized window also covers the monitor when the taskbar auto-hides, but it keeps its caption.
        long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE);
        if ((style & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION)
        {
            return false;
        }

        return !IsShellClass(hwnd);
    }

    /// <summary>Whether the window is one of the shell's own (desktop, taskbar), compared in place without making a string.</summary>
    private static bool IsShellClass(nint hwnd)
    {
        char* buffer = stackalloc char[256];
        int length = NativeMethods.GetClassName(hwnd, buffer, 256);
        var name = new ReadOnlySpan<char>(buffer, Math.Max(0, length));
        foreach (string shellClass in ShellClasses)
        {
            if (name.SequenceEqual(shellClass))
            {
                return true;
            }
        }

        return false;
    }
}
