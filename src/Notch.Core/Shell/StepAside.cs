using Notch.Core.Activities;
using Notch.Core.Deadlines;
using Notch.Core.Hud;

namespace Notch.Core.Shell;

/// <summary>
/// What the closed notch shows while it has stepped aside: a window's tabs or title bar are under it, so it is only a
/// slim bar. Whatever needs the user comes up for a few seconds, once, and then leaves the slim bar with its glow.
/// </summary>
public sealed class StepAside
{
    /// <summary>The notice between two phases of a Pomodoro.</summary>
    public const string TimerNoticeId = "timer.phase";

    /// <summary>How long something that needs the user stays over the window before the notch is a slim bar again.</summary>
    public static readonly TimeSpan ShowFor = TimeSpan.FromSeconds(8);

    private readonly HashSet<string> _seen = [];

    /// <summary>When what came up goes away again; null while nothing is up.</summary>
    public DateTime? Until { get; private set; }

    /// <summary>What needs the user, whether or not it is up at the moment; its glow stays around the slim bar.</summary>
    public Activity? Waiting { get; private set; }

    /// <summary>
    /// Whether an activity may come up over a window: an agent waiting for an answer, a finished timer or a near
    /// deadline, and the brief bars for the volume and the brightness, which the user has just changed.
    /// </summary>
    public static bool MayShow(Activity activity) => activity.Tier switch
    {
        ActivityTier.Transient => activity.Id is HudActivities.VolumeId or HudActivities.BrightnessId or DeadlineActivities.AlertId or TimerNoticeId,
        ActivityTier.Attention => PillCentre.KindOf(activity) is PillCentreKind.AgentNeedsYou or PillCentreKind.Timer or PillCentreKind.Deadline,
        _ => false,
    };

    /// <summary>The activities the pill may show now, in the order given.</summary>
    /// <param name="activities">What the pill would show with nothing under it.</param>
    /// <param name="aside">The notch has stepped aside. When not, everything shows, and counts as seen.</param>
    public IReadOnlyList<Activity> Arrange(IReadOnlyList<Activity> activities, bool aside, DateTime now)
    {
        List<Activity> waiting = [.. activities.Where(a => a.Tier != ActivityTier.Transient && MayShow(a))];
        _seen.IntersectWith(waiting.Select(Key));

        bool news = false;
        foreach (Activity activity in waiting)
        {
            news |= _seen.Add(Key(activity));
        }

        Waiting = waiting.Count > 0 ? waiting[0] : null;
        if (!aside)
        {
            Until = null;
            return activities;
        }

        if (news)
        {
            Until = now + ShowFor;
        }
        else if (waiting.Count == 0 || now >= Until)
        {
            Until = null;
        }

        return [.. activities.Where(a => MayShow(a) && (a.Tier == ActivityTier.Transient || Until is not null))];
    }

    /// <summary>Keeps what is up a little longer, as while the pointer is on it.</summary>
    public void Extend(DateTime until)
    {
        if (Until is not null)
        {
            Until = until;
        }
    }

    /// <summary>The same thing said again (a deadline counting down) is not news; another deadline or agent is.</summary>
    private static string Key(Activity activity) => $"{activity.Id}|{activity.Title}";
}

/// <summary>What the pointer at the screen edge asks of a notch that has stepped aside and lets clicks through.</summary>
public enum EdgeAnswer
{
    None,

    /// <summary>It rested on the slim bar: open the notch.</summary>
    Open,

    /// <summary>It came with a button held, so it may be dragging files to the Shelf: take the mouse, to be offered them.</summary>
    TakeDrag,
}

/// <summary>
/// Tells a pointer resting on the slim bar from one passing over it or clicking the tab under it. Fed the pointer's
/// place and buttons several times a second.
/// </summary>
public sealed class EdgeDwell
{
    /// <summary>How long the pointer has to rest on the slim bar to open the notch.</summary>
    public static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(350);

    private bool _armed;

    /// <summary>A button was already down elsewhere: whatever comes with it is being dragged. A press on the bar itself is a click on the tab under it.</summary>
    private bool _held;
    private bool _dragging;
    private DateTime? _since;

    /// <summary>Starts afresh; the pointer has to come from elsewhere before resting counts.</summary>
    public void Reset()
    {
        _armed = _held = _dragging = false;
        _since = null;
    }

    public EdgeAnswer Step(bool onBar, bool buttonDown, DateTime now)
    {
        if (!onBar)
        {
            Reset();
            _armed = true;
            _held = buttonDown;
            return EdgeAnswer.None;
        }

        if (!_armed)
        {
            return EdgeAnswer.None;
        }

        if (buttonDown)
        {
            if (_held)
            {
                _dragging = true;
                return EdgeAnswer.TakeDrag;
            }

            // A click on what is under the bar: the notch is not wanted until the pointer has been away.
            _armed = false;
            return EdgeAnswer.None;
        }

        if (_dragging)
        {
            _armed = _dragging = false;
            return EdgeAnswer.None;
        }

        _since ??= now;
        if (now - _since < Rest)
        {
            return EdgeAnswer.None;
        }

        _armed = false;
        return EdgeAnswer.Open;
    }
}
