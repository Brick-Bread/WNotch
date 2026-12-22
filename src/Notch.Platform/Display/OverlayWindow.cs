using Notch.Platform.Interop;

namespace Notch.Platform.Display;

/// <summary>Win32 styling and placement for the always-on-top notch window.</summary>
public static class OverlayWindow
{
    /// <summary>Keeps the window out of Alt+Tab and stops clicks on it from taking focus.</summary>
    public static void ApplyOverlayStyles(nint hwnd)
    {
        long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        style |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (nint)style);
    }

    /// <summary>Turn off while something inside the notch needs keyboard input.</summary>
    public static void SetNoActivate(nint hwnd, bool noActivate)
    {
        long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        style = noActivate ? style | NativeMethods.WS_EX_NOACTIVATE : style & ~NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (nint)style);
    }

    /// <summary>Has the mouse act on what is under the window, as if it were not there.</summary>
    public static void SetClickThrough(nint hwnd, bool through)
    {
        long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        long wanted = through ? style | NativeMethods.WS_EX_TRANSPARENT : style & ~NativeMethods.WS_EX_TRANSPARENT;
        if (wanted != style)
        {
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (nint)wanted);
        }
    }

    public static PixelRect GetBounds(nint hwnd) =>
        NativeMethods.GetWindowRect(hwnd, out RECT rect) ? PixelRect.From(rect) : default;

    public static void SetBounds(nint hwnd, PixelRect bounds) =>
        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            NativeMethods.SWP_NOACTIVATE);

    /// <summary>The window that has the keyboard, to hand it back to later with <see cref="SetForeground"/>.</summary>
    public static nint GetForeground() => NativeMethods.GetForegroundWindow();

    public static void SetForeground(nint hwnd) => NativeMethods.SetForegroundWindow(hwnd);

    /// <summary>The pointer's position in physical screen pixels, or null when Windows will not say (e.g. on the lock screen).</summary>
    public static (int X, int Y)? GetCursorPosition() =>
        NativeMethods.GetCursorPos(out POINT point) ? (point.X, point.Y) : null;

    /// <summary>Whether the left, right or middle mouse button is down, wherever the pointer is.</summary>
    public static bool IsAnyMouseButtonDown() =>
        (NativeMethods.GetAsyncKeyState(0x01) & 0x8000) != 0
        || (NativeMethods.GetAsyncKeyState(0x02) & 0x8000) != 0
        || (NativeMethods.GetAsyncKeyState(0x04) & 0x8000) != 0;

    /// <summary>As <see cref="IsAnyMouseButtonDown"/>, but also true for a click that came and went since this was last asked.</summary>
    public static bool IsOrWasMouseButtonDown()
    {
        // Every button is asked, as asking is what clears what each remembers.
        int state = (ushort)NativeMethods.GetAsyncKeyState(0x01) | (ushort)NativeMethods.GetAsyncKeyState(0x02) | (ushort)NativeMethods.GetAsyncKeyState(0x04);
        return (state & 0x8001) != 0;
    }

    /// <summary>Other topmost windows can end up above the notch; this puts it back on top.</summary>
    public static void BringToTop(nint hwnd) =>
        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
}
