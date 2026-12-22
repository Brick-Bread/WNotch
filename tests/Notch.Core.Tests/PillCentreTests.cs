using Notch.Core.Activities;
using Notch.Core.Agents;
using Notch.Core.Deadlines;
using Notch.Core.Media;
using Notch.Core.Shell;

namespace Notch.Core.Tests;

public class PillCentreTests
{
    private static Activity Of(string id, ActivityTier tier = ActivityTier.Ongoing, AgentState? agent = null) =>
        new() { Id = id, Tier = tier, Title = id, AgentState = agent };

    private static readonly Activity Music = Of(MediaActivityPublisher.ActivityId);
    private static readonly Activity Timer = Of(PillCentre.TimerId);
    private static readonly Activity Deadline = Of(DeadlineActivities.PillId, ActivityTier.Attention);
    private static readonly Activity Waiting = Of("agent.a", ActivityTier.Attention, AgentState.NeedsInput);
    private static readonly Activity Working = Of("agent.b", agent: AgentState.Working);
    private static readonly Activity Plugin = Of("some.plugin", ActivityTier.Attention);
    private static readonly Activity Glance = Of("some.count", ActivityTier.Glance);
    private static readonly Activity Volume = Of("hud.volume", ActivityTier.Transient);

    [Fact]
    public void What_needs_the_user_comes_first_then_time_then_music()
    {
        IReadOnlyList<Activity> order = PillCentre.Arrange([Volume, Plugin, Deadline, Waiting, Working, Music, Timer, Glance], PillCentre.Defaults());

        Assert.Equal([Volume, Waiting, Timer, Deadline, Music, Working, Plugin, Glance], order);
    }

    [Fact]
    public void The_users_order_and_what_they_keep_out_are_followed()
    {
        List<PillCentreSetting> chosen = PillCentre.Normalize(
        [
            new() { Kind = PillCentreKind.Media },
            new() { Kind = PillCentreKind.Agent, Enabled = false },
        ]);

        Assert.Equal(Enum.GetValues<PillCentreKind>().Length, chosen.Count);
        Assert.Equal([Music, Waiting], PillCentre.Arrange([Waiting, Working, Music], chosen));
    }

    [Fact]
    public void A_hud_shows_whatever_is_kept_out()
    {
        List<PillCentreSetting> none = PillCentre.Defaults();
        none.ForEach(s => s.Enabled = false);

        Assert.Equal([Volume], PillCentre.Arrange([Volume, Plugin, Glance], none));
        Assert.Empty(PillCentre.Arrange([], none));
    }

    [Fact]
    public void Activities_of_one_kind_keep_their_order()
    {
        Activity second = Of("other.plugin");
        Assert.Equal([Plugin, second], PillCentre.Arrange([Plugin, second], PillCentre.Defaults()));
    }
}
