using System;
using Content.Client.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using NUnit.Framework;

namespace Content.Tests.Imperial.Medieval;

[TestFixture]
public sealed class MeleeFeintPresentationTest
{
    [TestCase(false)]
    [TestCase(true)]
    public void RemoteFeintPausesOnTheServerClockBeforeThePauseConfirmation(bool charged)
    {
        var timeline = new AdvancedMeleePresentationTimeline();
        var pauseAt = TimeSpan.FromMilliseconds(1700);
        var strikeAt = TimeSpan.FromSeconds(2);
        var predictedInput = strikeAt + TimeSpan.FromMilliseconds(150);
        var beforePause = pauseAt - TimeSpan.FromMilliseconds(50);
        var initial = Cue(1, strikeAt);
        Assert.That(timeline.Accept(initial), Is.True);

        var times = AdvancedMeleePresentationSystem.GetWindupTimes(initial, timeline, beforePause,
            TimeSpan.Zero, predictedInput);
        Assert.That(times.AttackTime, Is.EqualTo(beforePause));
        Assert.That(times.DefenseTime, Is.EqualTo(predictedInput));

        var slip = Cue(2, strikeAt);
        slip.FeintPauseAt = pauseAt;
        if (charged)
            slip.PresentationState = AdvancedMeleeVisualState.None;
        Assert.That(timeline.Accept(slip), Is.True);
        Assert.That(Sample(slip, beforePause), Is.EqualTo((beforePause, false)));
        Assert.That(Sample(slip, strikeAt), Is.EqualTo((pauseAt, true)));
        Assert.That(timeline.Due(strikeAt), Is.False);

        var paused = Cue(3, strikeAt);
        paused.FeintPauseAt = pauseAt;
        paused.Phase = AdvancedLightAttackPhase.FeintPaused;
        Assert.That(timeline.Accept(paused), Is.True);
        Assert.That(Sample(paused, strikeAt), Is.EqualTo((pauseAt, true)));
        Assert.That(timeline.Accept(slip), Is.False);

        var resumedStrike = strikeAt + TimeSpan.FromMilliseconds(400);
        var resumed = Cue(4, resumedStrike);
        Assert.That(timeline.Accept(resumed), Is.True);
        Assert.That(Sample(resumed, strikeAt), Is.EqualTo((strikeAt, false)));
        Assert.That(timeline.Due(strikeAt), Is.False);
        Assert.That(timeline.Due(resumedStrike), Is.True);

        MsgAdvancedLightAttackCue Cue(uint revision, TimeSpan strike) => new()
        {
            AttackId = 1,
            Revision = revision,
            IsCharged = charged,
            Phase = AdvancedLightAttackPhase.Windup,
            Strikes = strike,
            PresentationStrike = strike,
            PresentationState = AdvancedMeleeVisualState.Scheduled,
            Presentation = new AdvancedMeleeVisualData(),
        };

        (TimeSpan Time, bool FeintPaused) Sample(MsgAdvancedLightAttackCue message, TimeSpan serverTime)
        {
            var (time, _) = AdvancedMeleePresentationSystem.GetWindupTimes(message, timeline, serverTime,
                TimeSpan.Zero, predictedInput);
            return AdvancedMeleePresentationTimeline.SampleWindup(time, message.Strikes, message.FeintPauseAt,
                message.IsCharged, message.Phase == AdvancedLightAttackPhase.FeintPaused);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RemoteArcStaysVisibleWhenTheFeintCueArrivesAfterTheProjectedStrike(bool charged)
    {
        var timeline = new AdvancedMeleePresentationTimeline();
        var strike = TimeSpan.FromSeconds(2);
        var pause = TimeSpan.FromMilliseconds(1900);
        var snapshot = TimeSpan.FromMilliseconds(1720);
        var serverRealTime = TimeSpan.FromMilliseconds(3040);
        var original = Cue(1);
        Assert.That(timeline.Accept(original), Is.True);

        var (projected, _) = AdvancedMeleePresentationSystem.GetWindupTimes(original, timeline, snapshot,
            serverRealTime, null);
        Assert.That(projected, Is.GreaterThanOrEqualTo(strike));
        var held = AdvancedMeleePresentationTimeline.SampleWindup(projected, strike, null, charged, false, snapshot);
        Assert.That(held.Time, Is.LessThan(strike));
        Assert.That(held.FeintPaused, Is.False);
        Assert.That(timeline.SwingDue(projected, snapshot), Is.False);
        Assert.That(AdvancedMeleePresentationTimeline.SampleWindup(projected, strike, null, charged, false, strike),
            Is.EqualTo((projected, false)));
        Assert.That(timeline.SwingDue(projected, strike), Is.True);

        var paused = Cue(2);
        paused.FeintPauseAt = pause;
        paused.Phase = AdvancedLightAttackPhase.FeintPaused;
        Assert.That(timeline.Accept(paused), Is.True);
        var (updated, _) = AdvancedMeleePresentationSystem.GetWindupTimes(paused, timeline, snapshot,
            serverRealTime, null);
        Assert.That(AdvancedMeleePresentationTimeline.SampleWindup(updated, strike, paused.FeintPauseAt, charged,
            true, snapshot), Is.EqualTo((pause, true)));
        Assert.That(timeline.SwingDue(updated, snapshot), Is.False);

        MsgAdvancedLightAttackCue Cue(uint revision) => new()
        {
            AttackId = 1,
            Revision = revision,
            IsCharged = charged,
            Phase = AdvancedLightAttackPhase.Windup,
            CueStarts = TimeSpan.FromSeconds(1),
            Strikes = strike,
            ServerSimulationSample = TimeSpan.FromSeconds(1),
            ServerRealSample = TimeSpan.FromSeconds(2),
            PresentationStrike = strike,
            PresentationState = AdvancedMeleeVisualState.Scheduled,
            Presentation = new AdvancedMeleeVisualData(),
        };
    }

    [TestCase(0)]
    [TestCase(100)]
    [TestCase(150)]
    [TestCase(400)]
    public void OrdinaryWindupCompletesAtDefenseDeadline(int leadMs)
    {
        var starts = TimeSpan.FromSeconds(1);
        var strike = starts + TimeSpan.FromMilliseconds(800);
        var lead = TimeSpan.FromMilliseconds(leadMs);
        var duration = TimeSpan.FromMilliseconds(233.3);
        var timeline = new AdvancedMeleePresentationTimeline();
        Assert.That(timeline.Accept(new MsgAdvancedLightAttackCue
        {
            AttackId = 1,
            Revision = 1,
            Phase = AdvancedLightAttackPhase.Windup,
            CueStarts = starts,
            Strikes = strike,
            PresentationStrike = strike,
            PresentationState = AdvancedMeleeVisualState.Scheduled,
            Presentation = new AdvancedMeleeVisualData(),
        }), Is.True);

        var first = Sample(starts);
        Assert.That(first.Progress, Is.EqualTo(0f));
        var lastProgress = first.Progress;
        for (var time = starts; time < strike - lead; time += TimeSpan.FromMilliseconds(1))
        {
            var sample = Sample(time);
            Assert.That(sample.Progress, Is.GreaterThanOrEqualTo(lastProgress));
            Assert.That(sample.Progress, Is.LessThan(1f));
            Assert.That(sample.Complete, Is.False);
            Assert.That(sample.ParryWindowOpen, Is.EqualTo(strike - (time + lead) < duration));
            lastProgress = sample.Progress;
        }

        var deadline = strike - lead;
        Assert.That(Sample(deadline - TimeSpan.FromMilliseconds(1)).ParryWindowOpen, Is.True);
        Assert.That(Sample(deadline), Is.EqualTo((1f, true, false)));
        Assert.That(Sample(deadline + TimeSpan.FromMilliseconds(1)), Is.EqualTo((1f, true, false)));

        // Existing observer playback is due at the same deadline as the accelerated fill.
        Assert.That(timeline.PredictedSwingDue(deadline - TimeSpan.FromMilliseconds(1),
            strike - TimeSpan.FromMilliseconds(1)), Is.False);
        Assert.That(timeline.PredictedSwingDue(deadline, strike), Is.True);
        if (leadMs > 0)
            Assert.That(timeline.SwingDue(deadline, deadline), Is.False);
        Assert.That(timeline.SwingDue(strike, strike), Is.True);

        (float Progress, bool Complete, bool ParryWindowOpen) Sample(TimeSpan visualTime)
            => AdvancedMeleePresentationTimeline.SampleSynchronizedStrike(starts, strike,
                visualTime, visualTime + lead, duration);
    }

    [Test]
    public void StrikeRevisionCanReopenACompletedWindup()
    {
        var starts = TimeSpan.FromSeconds(1);
        var strike = TimeSpan.FromMilliseconds(1800);
        var visual = TimeSpan.FromMilliseconds(1650);
        var duration = TimeSpan.FromMilliseconds(233.3);
        Assert.That(AdvancedMeleePresentationTimeline.SampleSynchronizedStrike(starts, strike,
            visual, strike, duration), Is.EqualTo((1f, true, false)));

        var revisedStrike = strike + TimeSpan.FromMilliseconds(300);
        var revised = AdvancedMeleePresentationTimeline.SampleSynchronizedStrike(starts, revisedStrike,
            visual, strike, duration);
        Assert.That(revised.Progress, Is.LessThan(1f));
        Assert.That(revised.Complete, Is.False);
        Assert.That(revised.ParryWindowOpen, Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PredictedObserverSwingUsesExistingTimelineAndConfirmationDoesNotRestart(bool charged)
    {
        var timeline = new AdvancedMeleePresentationTimeline();
        var start = TimeSpan.FromSeconds(1);
        var strike = TimeSpan.FromSeconds(2);
        var visual = strike - TimeSpan.FromMilliseconds(150);
        var original = Cue(1);
        Assert.That(timeline.Accept(original), Is.True);
        Assert.That(timeline.PredictedSwingDue(visual, strike - TimeSpan.FromTicks(1)), Is.False);
        Assert.That(timeline.PredictedSwingDue(visual, strike), Is.True);
        timeline.MarkPresented(strike);
        Assert.That(timeline.PredictedSwingDue(visual, strike), Is.False);
        Assert.That(timeline.Elapsed(strike), Is.Zero);
        Assert.That(timeline.Elapsed(strike + TimeSpan.FromMilliseconds(20)), Is.EqualTo(0.02f).Within(0.0001f));

        // Aim revisions and a confirmation with a corrected visual timestamp do not restart the swing.
        Assert.That(timeline.Accept(Cue(2)), Is.True);
        Assert.That(timeline.Presented, Is.True);
        var confirmed = Cue(3);
        confirmed.Phase = AdvancedLightAttackPhase.Recovery;
        confirmed.PresentationState = AdvancedMeleeVisualState.Confirmed;
        confirmed.PresentationStrike = strike + TimeSpan.FromMilliseconds(33);
        Assert.That(timeline.Accept(confirmed), Is.True);
        Assert.That(timeline.Presented, Is.True);
        Assert.That(timeline.PredictedSwingDue(strike, strike + TimeSpan.FromMilliseconds(33)), Is.False);
        Assert.That(timeline.Elapsed(strike + TimeSpan.FromMilliseconds(50)), Is.EqualTo(0.05f).Within(0.0001f));

        MsgAdvancedLightAttackCue Cue(uint revision) => new()
        {
            AttackId = 1, Revision = revision, Phase = AdvancedLightAttackPhase.Windup,
            IsCharged = charged, CueStarts = start, StrikeCueStarts = charged ? start : TimeSpan.Zero,
            Strikes = strike, PresentationStrike = strike, PresentationState = AdvancedMeleeVisualState.Scheduled,
            Presentation = new AdvancedMeleeVisualData(),
        };
    }

    [Test]
    public void KnownFeintAndCounterattackDoNotUseEarlyObserverPlayback()
    {
        var timeline = new AdvancedMeleePresentationTimeline();
        var strike = TimeSpan.FromSeconds(2);
        var cue = new MsgAdvancedLightAttackCue
        {
            AttackId = 1, Revision = 1, IsCharged = true, Phase = AdvancedLightAttackPhase.Windup,
            CueStarts = TimeSpan.FromSeconds(1), StrikeCueStarts = TimeSpan.FromMilliseconds(1800),
            Strikes = strike, PresentationStrike = strike, PresentationState = AdvancedMeleeVisualState.Scheduled,
            Presentation = new AdvancedMeleeVisualData(),
        };
        Assert.That(timeline.Accept(cue), Is.True);
        Assert.That(timeline.PredictedSwingDue(TimeSpan.FromMilliseconds(1700), strike), Is.False);
        var feint = new MsgAdvancedLightAttackCue
        {
            AttackId = 1, Revision = 3, IsCharged = true, Phase = AdvancedLightAttackPhase.Windup,
            CueStarts = TimeSpan.FromSeconds(1), StrikeCueStarts = TimeSpan.FromMilliseconds(1800),
            FeintPauseAt = TimeSpan.FromMilliseconds(1900), Strikes = strike, PresentationStrike = strike,
            PresentationState = AdvancedMeleeVisualState.Scheduled, Presentation = new AdvancedMeleeVisualData(),
        };
        Assert.That(timeline.Accept(feint), Is.True);
        Assert.That(timeline.PredictedSwingDue(strike, strike), Is.False);
        var counter = new MsgAdvancedLightAttackCue
        {
            AttackId = 1, Revision = 4, Phase = AdvancedLightAttackPhase.Windup, ParryCounterattack = true,
            CueStarts = TimeSpan.FromSeconds(1), Strikes = strike, PresentationStrike = strike,
            PresentationState = AdvancedMeleeVisualState.Scheduled, Presentation = new AdvancedMeleeVisualData(),
        };
        Assert.That(timeline.Accept(counter), Is.True);
        Assert.That(timeline.PredictedSwingDue(strike, strike), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LateScheduleChangeRearmsUnconfirmedPredictedSwing(bool cancel)
    {
        var timeline = new AdvancedMeleePresentationTimeline();
        var strike = TimeSpan.FromSeconds(2);
        var later = strike + TimeSpan.FromMilliseconds(400);
        Assert.That(timeline.Accept(Cue(1, strike)), Is.True);
        timeline.MarkPresented(strike);
        var revised = Cue(2, cancel ? strike : later);
        if (cancel)
            revised.PresentationState = AdvancedMeleeVisualState.Cancelled;
        Assert.That(timeline.Accept(revised), Is.True);
        Assert.That(timeline.Presented, Is.False);
        Assert.That(timeline.PredictedStrike, Is.Null);
        Assert.That(timeline.PredictedSwingDue(strike, strike), Is.False);
        Assert.That(timeline.PredictedSwingDue(later, later), Is.EqualTo(!cancel));

        MsgAdvancedLightAttackCue Cue(uint revision, TimeSpan deadline) => new()
        {
            AttackId = 1, Revision = revision, Phase = AdvancedLightAttackPhase.Windup,
            CueStarts = TimeSpan.FromSeconds(1), Strikes = deadline, PresentationStrike = deadline,
            PresentationState = AdvancedMeleeVisualState.Scheduled, Presentation = new AdvancedMeleeVisualData(),
        };
    }

    [Test]
    public void LightCounterattackWinsATieWithTheFeintPause()
    {
        var timeline = new AdvancedMeleePresentationTimeline();
        var strike = TimeSpan.FromSeconds(1);
        var cue = new MsgAdvancedLightAttackCue
        {
            AttackId = 1,
            Revision = 1,
            Phase = AdvancedLightAttackPhase.Windup,
            ParryCounterattack = true,
            Strikes = strike,
            FeintPauseAt = strike,
            PresentationStrike = strike,
            PresentationState = AdvancedMeleeVisualState.Scheduled,
            Presentation = new AdvancedMeleeVisualData(),
        };

        Assert.That(timeline.Accept(cue), Is.True);
        Assert.That(AdvancedMeleePresentationTimeline.SampleWindup(strike, strike, strike, false, false),
            Is.EqualTo((strike, false)));
        Assert.That(timeline.Due(strike), Is.True);
    }
}
