using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Notch.Core.Activities;
using Notch.Core.Agents;
using Notch.Core.Animation;

namespace Notch.App.Shell;

// How the activity in the closed pill moves: the way it comes in (PillEntrance) and what it keeps doing while it is
// there (PillEffect). Plugins choose them for their activities; Notch picks them for its own. The info strip either
// side stays still: only the activity in the middle moves.
public partial class NotchWindow
{
    /// <summary>Moved by the entrance.</summary>
    private readonly ScaleTransform _centreScale = new();
    private readonly TranslateTransform _centreShift = new();

    /// <summary>Moved by the lasting effect, separately, so it never cuts an entrance short.</summary>
    private readonly ScaleTransform _centreBreath = new();
    private readonly TranslateTransform _centreBob = new();

    private PillEffect _effectRunning = PillEffect.None;

    /// <summary>
    /// Plays the Shake and Glint effects again every few seconds. They move for well under a second of each round;
    /// a looping animation would keep ticking through the stillness in between.
    /// </summary>
    private readonly System.Windows.Threading.DispatcherTimer _effectTimer = new();

    /// <summary>What the effect timer plays each time it fires.</summary>
    private Action? _effectRound;

    /// <summary>The plugin view in the pill, and the function it was made with, so it is built again only for a new one.</summary>
    private (string Id, Func<object> View)? _pillViewMade;

    private void InitializePillMotion()
    {
        _effectTimer.Tick += (_, _) => _effectRound?.Invoke();
        var group = new TransformGroup();
        group.Children.Add(_centreScale);
        group.Children.Add(_centreShift);
        group.Children.Add(_centreBreath);
        group.Children.Add(_centreBob);
        foreach (FrameworkElement part in new FrameworkElement[] { CompactIcon, CompactText, CompactRight, CompactCustom, GlanceRow })
        {
            part.RenderTransformOrigin = new Point(0.5, 0.5);
            part.RenderTransform = group;
        }
    }

    /// <summary>Puts the activity's own view in the pill, when it has one; false when the usual parts should show.</summary>
    private bool FillPillView(Activity top)
    {
        bool custom = top.PillView is not null && top.Tier is ActivityTier.Ongoing or ActivityTier.Attention;
        CompactCustom.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        if (!custom)
        {
            if (_pillViewMade is not null)
            {
                _pillViewMade = null;
                CompactCustom.Child = null;
            }

            return false;
        }

        Func<object> view = top.PillView!;
        if (_pillViewMade is not { } made || made.Id != top.Id || !ReferenceEquals(made.View, view))
        {
            _pillViewMade = (top.Id, view);
            CompactCustom.Child = PluginViews.Create(view);
        }

        CompactIcon.Visibility = CompactText.Visibility = CompactRight.Visibility = Visibility.Collapsed;
        _deadlineChipShown = false;
        StopPillAnimations();
        return true;
    }

    /// <summary>The entrance Notch uses for an activity that does not choose one.</summary>
    private static PillEntrance EntranceFor(Activity top) => top.PillEntrance != PillEntrance.Default ? top.PillEntrance : top switch
    {
        { Tier: ActivityTier.Transient } => PillEntrance.Pop,
        { AgentState: AgentState.NeedsInput } => PillEntrance.Bounce,
        { AgentState: AgentState.Done } => PillEntrance.Pop,
        { Id: TimerActivityId, Tier: ActivityTier.Attention } => PillEntrance.Pop,
        _ when IsMedia(top) => PillEntrance.Slide,
        _ => PillEntrance.Fade,
    };

    /// <summary>The lasting effect Notch uses for an activity that does not choose one.</summary>
    private static PillEffect EffectFor(Activity top) => top.PillEffect != PillEffect.Default ? top.PillEffect : top switch
    {
        { AgentState: AgentState.NeedsInput } => PillEffect.Shake,
        { Id: TimerActivityId, Tier: ActivityTier.Attention } => PillEffect.Shake,
        { Id: Notch.Core.Deadlines.DeadlineActivities.PillId, Tier: ActivityTier.Attention } => PillEffect.Pulse,
        _ => PillEffect.None,
    };

    /// <summary>Plays the entrance of the activity that has just taken the pill; null for the bare info strip.</summary>
    private void PlayPillEntrance(Activity? top)
    {
        MotionTuning tuning = _animator.Tuning;
        PillEntrance entrance = top is null || top.Tier == ActivityTier.Glance ? PillEntrance.Fade : EntranceFor(top);
        _centreScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _centreScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _centreShift.BeginAnimation(TranslateTransform.XProperty, null);
        _centreShift.BeginAnimation(TranslateTransform.YProperty, null);

        TimeSpan delay = TimeSpan.FromMilliseconds(FadeInDelay.TotalMilliseconds * tuning.FadeScale);
        Duration Length(double ms) => TimeSpan.FromMilliseconds(ms * tuning.FadeScale);

        // The middle fades in on its own, so it can change while the info strip beside it stays.
        foreach (UIElement part in new UIElement[] { CompactIcon, CompactText, CompactRight, CompactCustom, GlanceRow })
        {
            var appear = new DoubleAnimationUsingKeyFrames { Duration = delay + Length(220).TimeSpan, FillBehavior = FillBehavior.Stop };
            appear.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            appear.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(delay)));
            appear.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(delay + Length(220).TimeSpan), new CubicEase { EasingMode = EasingMode.EaseOut }));
            part.BeginAnimation(OpacityProperty, appear);
        }

        // Less movement asked for: the fade is enough.
        if (tuning.ContentBlur <= 0 && tuning.ContentRise <= 0)
        {
            return;
        }

        // Away from the edge the notch hangs from: downwards at the top, upwards in the taskbar.
        double away = _placement.AtBottom ? 1 : -1;
        switch (entrance)
        {
            case PillEntrance.Slide:
                _centreShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10 * away, 0, Length(380))
                {
                    BeginTime = delay,
                    EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop,
                });
                break;

            case PillEntrance.Pop:
                var pop = new DoubleAnimation(0.55, 1, Length(440))
                {
                    BeginTime = delay,
                    EasingFunction = new BackEase { Amplitude = 0.45, EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop,
                };
                _centreScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
                _centreScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
                break;

            case PillEntrance.Bounce:
                _centreShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12 * away, 0, Length(640))
                {
                    BeginTime = delay,
                    EasingFunction = new BounceEase { Bounces = 2, Bounciness = 3, EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop,
                });
                break;

            case PillEntrance.Blur:
                Soften(CompactLayer, 14, 0, Length(420).TimeSpan, delay, clearAfter: true);
                break;
        }
    }

    /// <summary>Starts or stops the lasting effect for what the pill shows; null stops it.</summary>
    private void RunPillEffect(Activity? top)
    {
        PillEffect effect = top is null || top.Tier == ActivityTier.Glance ? PillEffect.None : EffectFor(top);

        // Gentle motion keeps the pill still.
        if (_animator.Tuning.ContentBlur <= 0 && _animator.Tuning.ContentRise <= 0)
        {
            effect = PillEffect.None;
        }

        if (effect == _effectRunning)
        {
            return;
        }

        _effectRunning = effect;
        _effectTimer.Stop();
        _effectRound = null;
        _centreBreath.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _centreBreath.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _centreBob.BeginAnimation(TranslateTransform.XProperty, null);
        _centreBob.BeginAnimation(TranslateTransform.YProperty, null);
        CompactSheenShift.BeginAnimation(TranslateTransform.XProperty, null);
        CompactSheen.Visibility = effect == PillEffect.Glint ? Visibility.Visible : Visibility.Collapsed;

        AnimationTimeline? Loop(AnimationTimeline animation)
        {
            animation.RepeatBehavior = RepeatBehavior.Forever;
            Timeline.SetDesiredFrameRate(animation, LoopFrameRate);
            return animation;
        }

        switch (effect)
        {
            case PillEffect.Float:
                _centreBob.BeginAnimation(TranslateTransform.YProperty, Loop(new DoubleAnimation(0, -1.6, TimeSpan.FromSeconds(1.6))
                {
                    AutoReverse = true,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                }));
                break;

            case PillEffect.Pulse:
                var breath = Loop(new DoubleAnimation(1, 1.045, TimeSpan.FromSeconds(1.3))
                {
                    AutoReverse = true,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                });
                _centreBreath.BeginAnimation(ScaleTransform.ScaleXProperty, breath);
                _centreBreath.BeginAnimation(ScaleTransform.ScaleYProperty, breath);
                break;

            case PillEffect.Shake:
                // A short wiggle, then stillness, every few seconds: noticeable without being a nuisance.
                var wiggle = new DoubleAnimationUsingKeyFrames();
                double[] steps = [0, -2.6, 2.6, -2, 1.4, -0.6, 0];
                for (int i = 0; i < steps.Length; i++)
                {
                    wiggle.KeyFrames.Add(new EasingDoubleKeyFrame(steps[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(55 * i)), new SineEase()));
                }

                Timeline.SetDesiredFrameRate(wiggle, LoopFrameRate);
                wiggle.Freeze();
                EveryFewSeconds(TimeSpan.FromSeconds(3.2), () => _centreBob.BeginAnimation(TranslateTransform.XProperty, wiggle));
                break;

            case PillEffect.Glint:
                // The band crosses, then waits off the right edge until the next round starts it again from the left.
                var pass = new DoubleAnimation(-1, 1, TimeSpan.FromSeconds(1.1)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                Timeline.SetDesiredFrameRate(pass, LoopFrameRate);
                pass.Freeze();
                EveryFewSeconds(TimeSpan.FromSeconds(3.6), () => CompactSheenShift.BeginAnimation(TranslateTransform.XProperty, pass));
                break;
        }
    }

    /// <summary>Plays <paramref name="round"/> now and then again every <paramref name="period"/>, until the effect changes.</summary>
    private void EveryFewSeconds(TimeSpan period, Action round)
    {
        if (_effectTimer.Interval != period)
        {
            _effectTimer.Interval = period;
        }

        _effectRound = round;
        round();
        _effectTimer.Start();
    }
}
