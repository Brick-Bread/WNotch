using Notch.Core.Activities;
using Notch.Core.Agents;
using Notch.Core.Deadlines;
using Notch.Core.Hud;
using Notch.Core.Media;
using Notch.Core.Shell;

namespace Notch.Core.Tests;

public class StepAsideTests
{
    private static readonly DateTime Start = new(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc);

    private static Activity Of(string id, ActivityTier tier = ActivityTier.Ongoing, AgentState? agent = null, string? title = null) =>
        new() { Id = id, Tier = tier, Title = title ?? id, AgentState = agent };

    private static readonly Activity Music = Of(MediaActivityPublisher.ActivityId);
    private static readonly Activity Waiting = Of("agent.a", ActivityTier.Attention, AgentState.NeedsInput);
    private static readonly Activity Volume = HudActivities.Volume(0.5, muted: false);

    [Fact]
    public void Only_what_needs_the_user_may_come_up_over_a_window()
    {
        Assert.True(StepAside.MayShow(Waiting));
        Assert.True(StepAside.MayShow(Of(PillCentre.TimerId, ActivityTier.Attention)));
        Assert.True(StepAside.MayShow(Of(DeadlineActivities.PillId, ActivityTier.Attention)));
        Assert.True(StepAside.MayShow(Volume));
        Assert.True(StepAside.MayShow(HudActivities.Brightness(0.5)));

        Assert.False(StepAside.MayShow(Music));
        Assert.False(StepAside.MayShow(Of(PillCentre.TimerId)));
        Assert.False(StepAside.MayShow(Of(DeadlineActivities.PillId, ActivityTier.Glance)));
        Assert.False(StepAside.MayShow(Of("agent.b", ActivityTier.Attention, AgentState.Done)));
        Assert.False(StepAside.MayShow(HudActivities.Bluetooth("Headphones", connected: true)));
        Assert.False(StepAside.MayShow(HudActivities.CapsLock(on: true)));
    }

    [Fact]
    public void With_nothing_under_the_notch_everything_shows()
    {
        var aside = new StepAside();

        Assert.Equal([Waiting, Music], aside.Arrange([Waiting, Music], aside: false, Start));
        Assert.Null(aside.Until);
    }

    [Fact]
    public void What_needs_the_user_comes_up_once_and_then_leaves_its_glow()
    {
        var aside = new StepAside();
        Assert.Empty(aside.Arrange([Music], aside: true, Start));

        Assert.Equal([Waiting], aside.Arrange([Waiting, Music], aside: true, Start));
        Assert.Equal([Waiting], aside.Arrange([Waiting, Music], aside: true, Start + TimeSpan.FromSeconds(7)));
        Assert.Empty(aside.Arrange([Waiting, Music], aside: true, Start + StepAside.ShowFor));
        Assert.Equal(Waiting, aside.Waiting);

        // The volume still shows, and does not bring the agent back with it.
        Assert.Equal([Volume], aside.Arrange([Volume, Waiting, Music], aside: true, Start + TimeSpan.FromSeconds(20)));

        // Answered, and then another question.
        Assert.Empty(aside.Arrange([Music], aside: true, Start + TimeSpan.FromSeconds(30)));
        Assert.Null(aside.Waiting);
        Assert.Equal([Waiting], aside.Arrange([Waiting, Music], aside: true, Start + TimeSpan.FromSeconds(40)));
    }

    [Fact]
    public void What_was_seen_before_the_window_came_does_not_come_up_again()
    {
        var aside = new StepAside();
        aside.Arrange([Waiting], aside: false, Start);

        Assert.Empty(aside.Arrange([Waiting], aside: true, Start + TimeSpan.FromSeconds(1)));
        Assert.Equal(Waiting, aside.Waiting);
    }

    [Fact]
    public void A_second_thing_needing_the_user_comes_up_too()
    {
        var aside = new StepAside();
        aside.Arrange([Waiting], aside: true, Start);
        DateTime later = Start + TimeSpan.FromSeconds(60);
        Assert.Empty(aside.Arrange([Waiting], aside: true, later));

        Activity timer = Of(PillCentre.TimerId, ActivityTier.Attention);
        Assert.Contains(timer, aside.Arrange([Waiting, timer], aside: true, later));
    }

    [Fact]
    public void Resting_on_the_bar_opens_the_notch_once()
    {
        var dwell = new EdgeDwell();
        dwell.Step(onBar: false, buttonDown: false, Start);

        Assert.Equal(EdgeAnswer.None, dwell.Step(true, false, Start));
        Assert.Equal(EdgeAnswer.None, dwell.Step(true, false, Start + TimeSpan.FromMilliseconds(300)));
        Assert.Equal(EdgeAnswer.Open, dwell.Step(true, false, Start + EdgeDwell.Rest));
        Assert.Equal(EdgeAnswer.None, dwell.Step(true, false, Start + TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Passing_over_or_clicking_the_tab_under_it_does_not()
    {
        var dwell = new EdgeDwell();
        dwell.Step(false, false, Start);
        dwell.Step(true, false, Start);
        dwell.Step(false, false, Start + TimeSpan.FromMilliseconds(200));
        Assert.Equal(EdgeAnswer.None, dwell.Step(true, false, Start + TimeSpan.FromMilliseconds(400)));

        Assert.Equal(EdgeAnswer.None, dwell.Step(true, true, Start + TimeSpan.FromMilliseconds(450)));
        Assert.Equal(EdgeAnswer.None, dwell.Step(true, false, Start + TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public void A_click_as_the_pointer_arrives_is_no_drag()
    {
        var dwell = new EdgeDwell();
        dwell.Step(false, false, Start);

        Assert.Equal(EdgeAnswer.None, dwell.Step(true, true, Start));
        Assert.Equal(EdgeAnswer.None, dwell.Step(true, false, Start + TimeSpan.FromSeconds(1)));
        Assert.Equal(EdgeAnswer.None, dwell.Step(true, false, Start + TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public void A_pointer_already_there_has_to_leave_first() =>
        Assert.Equal(EdgeAnswer.None, StepTwice(new EdgeDwell()));

    [Fact]
    public void A_drag_onto_the_bar_is_taken_and_never_counts_as_resting()
    {
        var dwell = new EdgeDwell();
        dwell.Step(false, true, Start);

        Assert.Equal(EdgeAnswer.TakeDrag, dwell.Step(true, true, Start));
        Assert.Equal(EdgeAnswer.TakeDrag, dwell.Step(true, true, Start + TimeSpan.FromSeconds(1)));
        Assert.Equal(EdgeAnswer.None, dwell.Step(true, false, Start + TimeSpan.FromSeconds(2)));
        Assert.Equal(EdgeAnswer.None, dwell.Step(true, false, Start + TimeSpan.FromSeconds(3)));
    }

    private static EdgeAnswer StepTwice(EdgeDwell dwell)
    {
        dwell.Step(true, false, Start);
        return dwell.Step(true, false, Start + TimeSpan.FromSeconds(2));
    }
}
