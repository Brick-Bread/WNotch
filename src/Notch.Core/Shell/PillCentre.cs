using Notch.Core.Activities;
using Notch.Core.Agents;
using Notch.Core.Deadlines;
using Notch.Core.Media;

namespace Notch.Core.Shell;

/// <summary>What may take the middle of the closed pill.</summary>
public enum PillCentreKind
{
    /// <summary>A coding agent waiting for an answer.</summary>
    AgentNeedsYou,

    /// <summary>The timer, counting or done.</summary>
    Timer,

    /// <summary>A deadline that is near.</summary>
    Deadline,

    /// <summary>What is playing.</summary>
    Media,

    /// <summary>A coding agent at work, or just done.</summary>
    Agent,

    /// <summary>Everything else, which is what plugins and automation show.</summary>
    Other,
}

/// <summary>One of them in the user's list: whether it may take the middle, in the list's order.</summary>
public sealed class PillCentreSetting
{
    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<PillCentreKind>))]
    public PillCentreKind Kind { get; set; }

    public bool Enabled { get; set; } = true;
}

/// <summary>Decides which activity takes the middle of the closed pill when there are several.</summary>
public static class PillCentre
{
    /// <summary>The timer's <see cref="Activity.Id"/>.</summary>
    public const string TimerId = "timer";

    /// <summary>What needs the user first, then what is counting down, then music, then the rest.</summary>
    public static List<PillCentreSetting> Defaults() => [.. Enum.GetValues<PillCentreKind>().Select(kind => new PillCentreSetting { Kind = kind })];

    public static string Name(PillCentreKind kind) => kind switch
    {
        PillCentreKind.AgentNeedsYou => "Agents that need you",
        PillCentreKind.Timer => "Timer and Pomodoro",
        PillCentreKind.Deadline => "Near deadlines",
        PillCentreKind.Media => "Music",
        PillCentreKind.Agent => "Agents at work",
        _ => "Everything else",
    };

    /// <summary>Each kind once, in the saved order; what is missing is added at the end, switched on.</summary>
    public static List<PillCentreSetting> Normalize(IEnumerable<PillCentreSetting>? saved)
    {
        var result = new List<PillCentreSetting>();
        foreach (PillCentreSetting item in (saved ?? []).Concat(Defaults()))
        {
            if (item is not null && Enum.IsDefined(item.Kind) && result.All(r => r.Kind != item.Kind))
            {
                result.Add(new PillCentreSetting { Kind = item.Kind, Enabled = item.Enabled });
            }
        }

        return result;
    }

    public static PillCentreKind KindOf(Activity activity) => activity switch
    {
        { AgentState: AgentState.NeedsInput } => PillCentreKind.AgentNeedsYou,
        { AgentState: not null } => PillCentreKind.Agent,
        { Id: TimerId } => PillCentreKind.Timer,
        { Id: DeadlineActivities.PillId } => PillCentreKind.Deadline,
        { Id: MediaActivityPublisher.ActivityId } => PillCentreKind.Media,
        _ => PillCentreKind.Other,
    };

    /// <summary>
    /// The activities in the order they may take the middle, without the ones the user keeps out of it. A brief HUD
    /// (volume, a toast) always comes first, and figures to glance at always last; within a kind the order given stays.
    /// </summary>
    /// <param name="activities">Ordered as returned by <see cref="ActivityManager.Snapshot"/>.</param>
    public static IReadOnlyList<Activity> Arrange(IReadOnlyList<Activity> activities, IReadOnlyList<PillCentreSetting> order)
    {
        if (activities.Count == 0)
        {
            return activities;
        }

        // Runs every second, with a handful of activities and mostly in order already: a stable insertion sort.
        var result = new List<Activity>(activities.Count);
        var ranks = new List<int>(activities.Count);
        foreach (Activity activity in activities)
        {
            int rank = Rank(activity, order);
            if (rank < 0)
            {
                continue;
            }

            int at = result.Count;
            while (at > 0 && ranks[at - 1] > rank)
            {
                at--;
            }

            result.Insert(at, activity);
            ranks.Insert(at, rank);
        }

        return result;
    }

    private static int Rank(Activity activity, IReadOnlyList<PillCentreSetting> order)
    {
        if (activity.Tier == ActivityTier.Transient)
        {
            return 0;
        }

        PillCentreKind kind = KindOf(activity);
        for (int i = 0; i < order.Count; i++)
        {
            if (order[i].Kind == kind)
            {
                return !order[i].Enabled ? -1 : activity.Tier == ActivityTier.Glance ? 1000 : i + 1;
            }
        }

        return activity.Tier == ActivityTier.Glance ? 1000 : 999;
    }
}
