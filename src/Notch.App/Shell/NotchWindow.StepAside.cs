using System.Windows.Threading;
using Notch.Core.Activities;
using Notch.Core.Shell;
using Notch.Platform.Display;

namespace Notch.App.Shell;

// Out of the way of windows. A maximised browser has its tabs where the notch at the top of the screen is. While a
// window reaches under it the closed notch is a slim bar on the edge that lets every click through; what needs the user
// comes up for a few seconds, and resting the pointer on the bar opens the notch.
public partial class NotchWindow
{
    /// <summary>The slim bar over a window: thin enough to leave a browser's tabs readable, and easy to find with the pointer.</summary>
    private const double AsideWidth = 120;
    private const double AsideHeight = 4;

    /// <summary>The room at the top the notch usually takes, at least; a window that reaches into it is in the way.</summary>
    private const double AsideMinReach = 360;

    private readonly StepAside _stepAside = new();
    private readonly EdgeDwell _edgeDwell = new();

    /// <summary>While clicks go through the notch it hears nothing of the pointer, so it looks where that is.</summary>
    private readonly DispatcherTimer _edgeWatch = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private readonly DispatcherTimer _popUpEnd = new();

    /// <summary>A window reaches under the closed notch, which is a slim bar until it no longer does.</summary>
    private bool _aside;
    private bool _clickThrough;
    private bool _keepInPlace;

    private void InitializeStepAside()
    {
        _edgeWatch.Tick += (_, _) => WatchEdge();
        _popUpEnd.Tick += (_, _) =>
        {
            _popUpEnd.Stop();
            if (!_clickThrough && PointerOverIsland())
            {
                // The user is on it: it stays until they have gone.
                _stepAside.Extend(DateTime.UtcNow + TimeSpan.FromSeconds(1.5));
            }

            Refresh();
        };
    }

    /// <summary>Never steps aside in this run, whatever is under the notch: for the pictures of it.</summary>
    public void KeepInPlace() => _keepInPlace = true;

    /// <summary>Looks whether a window reaches under the notch; part of the housekeeping.</summary>
    private void CheckWindowsUnder()
    {
        bool aside = _settings.StepAsideForWindows && !_keepInPlace && !_placement.AtBottom && _display is { } display && WindowReachesUnder(display);
        if (aside == _aside)
        {
            return;
        }

        _aside = aside;
        HoverTrace.Write($"aside={aside}");
        Refresh();
    }

    private bool WindowReachesUnder(DisplayInfo display)
    {
        // Always the room the notch takes with nothing in its way, or it would come back as soon as it had gone.
        int half = (int)Math.Round(Math.Max(AsideMinReach, _infoWidth) / 2 * display.Scale);
        int middle = display.Bounds.Left + (display.Bounds.Width / 2);
        int bottom = display.Bounds.Top + (int)Math.Round((_placement.EdgeGap + CompactHeight - 4) * display.Scale);
        return WindowsUnder.Any(new PixelRect(middle - half, display.Bounds.Top, middle + half, bottom), _hwnd);
    }

    /// <summary>Called by Refresh with the mode the notch goes to: lets clicks through a slim bar or a brief HUD over a window, and times what came up.</summary>
    private void ApplyStepAside(NotchMode mode)
    {
        // With opening by hovering switched off the bar has to be clickable, as that is how it opens.
        bool through = _aside && _settings.ExpandOnHover && mode is NotchMode.Idle or NotchMode.Peek;
        if (through != _clickThrough)
        {
            _clickThrough = through;
            if (through)
            {
                _lifted = false;
                _edgeDwell.Reset();
                _edgeWatch.Start();
            }
            else
            {
                _edgeWatch.Stop();
            }

            LetClicksThrough(through);
        }

        _popUpEnd.Stop();
        if (_aside && !_hiddenForFullscreen && _stepAside.Until is { } until)
        {
            TimeSpan left = until - DateTime.UtcNow;
            _popUpEnd.Interval = left > TimeSpan.FromMilliseconds(20) ? left : TimeSpan.FromMilliseconds(20);
            _popUpEnd.Start();
        }
    }

    private void LetClicksThrough(bool through)
    {
        if (_hwnd != 0)
        {
            OverlayWindow.SetClickThrough(_hwnd, through);
        }
    }

    private void WatchEdge()
    {
        if (_hiddenForFullscreen || _display is not { } display || OverlayWindow.GetCursorPosition() is not { } cursor)
        {
            return;
        }

        double half = AsideWidth / 2 * display.Scale;
        double middle = display.Bounds.Left + (display.Bounds.Width / 2.0);
        bool onBar = cursor.X >= middle - half && cursor.X < middle + half
            && cursor.Y >= display.Bounds.Top && cursor.Y < display.Bounds.Top + Math.Ceiling(AsideHeight * display.Scale);

        // On the bar a click too quick to be seen as a held button counts; off it only a button that is still down does.
        bool clicked = OverlayWindow.IsOrWasMouseButtonDown();
        EdgeAnswer answer = _edgeDwell.Step(onBar, onBar ? clicked : OverlayWindow.IsAnyMouseButtonDown(), DateTime.UtcNow);
        LetClicksThrough(answer == EdgeAnswer.None);
        if (answer == EdgeAnswer.Open)
        {
            HoverTrace.Write("rested on the bar");
            _hoverTimer.Stop();
            SetExpanded(true);
        }
    }
}
