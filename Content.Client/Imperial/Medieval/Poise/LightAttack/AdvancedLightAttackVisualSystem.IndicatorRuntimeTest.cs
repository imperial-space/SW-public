using System;
using System.Collections.Generic;
using Content.Shared.Imperial.ICCVar;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Robust.Shared.GameObjects;

namespace Content.Client.Imperial.Medieval.Poise.LightAttack;

public sealed partial class AdvancedLightAttackVisualSystem
{
    // Opt-in, observer-only assertions on the actual network/render path. No gameplay writes.
    private bool _indicatorTestRunning;
    private bool _indicatorTestFrameEnabled;
    private long _indicatorTestFrame;
    private int _indicatorTestBadModeFrames;
    private int _indicatorTestPass, _indicatorTestFail, _indicatorTestIncomplete;
    private int _indicatorTestRawRegressions, _indicatorTestDrawOverwrites, _indicatorTestReplacements;
    private int _indicatorTestScheduleChanges, _indicatorTestClockDisagreements, _indicatorTestMissingCueEpisodes;
    private int _indicatorTestDeadlineFailures, _indicatorTestCompletedWindups, _indicatorTestSwingDeadlineFailures;
    private readonly Dictionary<AdvancedMeleePresentationKey, IndicatorTestSample> _indicatorTestSamples = new();
    private readonly Dictionary<EntityUid, AttackDisplay> _indicatorTestDraws = new();
    private readonly Dictionary<AdvancedMeleePresentationKey, IndicatorTestCase> _indicatorTestCases = new();
    private readonly List<AdvancedMeleePresentationKey> _indicatorTestFinished = new();

    private readonly record struct IndicatorTestSample(
        EntityUid Actor, EntityUid Weapon, MsgAdvancedLightAttackCue Packet,
        TimeSpan Now, TimeSpan Defense, TimeSpan Input, TimeSpan Observer, TimeSpan ServerReal, TimeSpan LocalReal, TimeSpan VisualStrike,
        TimeSpan Duration, bool Parryable, bool SynchronizedStrike, AttackCueTint Tint, float Progress, long Frame)
    {
        public bool Yellow => Tint == AttackCueTint.ParryWindow;
        public bool Red => Tint == AttackCueTint.Strike;
        public bool InputWindow => Parryable && Duration > TimeSpan.Zero &&
            Packet.Strikes > Input && Packet.Strikes - Input < Duration;
    }

    private sealed class IndicatorTestCase(IndicatorTestSample first)
    {
        public IndicatorTestSample Last = first;
        public bool SawRawYellow;
        public bool SawDrawYellow;
        public bool Failed;
        public bool Replacement;
        public bool ChangedAfterYellow;
        public string? LastDrawIssue;
        public bool ClockDisagreement;
        public bool MissingAfterYellow;
        public bool DeadlineFailure;
        public bool SawCompletedWindup;
        public long? PredictedSwingDueFrame;
        public bool SwingDeadlineFailed;
    }

    private void BeginIndicatorRuntimeFrame()
    {
        var enabled = _config.GetCVar(ICCVars.MeleeIndicatorRuntimeTest);
        _indicatorTestFrameEnabled = false;
        if (!enabled)
        {
            if (_indicatorTestRunning)
                FinishIndicatorRuntimeTest("stopped");
            return;
        }

        if (!_indicatorTestRunning)
        {
            _indicatorTestRunning = true;
            _indicatorTestFrame = 0;
            _indicatorTestBadModeFrames = 0;
            _indicatorTestPass = _indicatorTestFail = _indicatorTestIncomplete = 0;
            _indicatorTestRawRegressions = _indicatorTestDrawOverwrites = _indicatorTestReplacements = 0;
            _indicatorTestScheduleChanges = _indicatorTestClockDisagreements = _indicatorTestMissingCueEpisodes = 0;
            _indicatorTestDeadlineFailures = _indicatorTestCompletedWindups = _indicatorTestSwingDeadlineFailures = 0;
            Log.Info($"[indicator-test] START TPS={_timing.TickRate}; use mode 2 and incoming attacks; toggle test false for summary.");
        }

        _indicatorTestSamples.Clear();
        _indicatorTestDraws.Clear();
        _indicatorTestFrame++;
        // Mode 2 provides a fixed duration independent of cooldown/readiness. A mode
        // change during the run invalidates its overall result; don't compare across it.
        if (_config.GetCVar(ICCVars.MeleeIndicatorParryWindow) != (int)MeleeIndicatorParryWindowMode.AllParryable)
        {
            if (_indicatorTestBadModeFrames++ == 0)
                Log.Info("[indicator-test] INVALID MODE: set hud.melee_indicator_parry_window 2 and restart the test.");
            foreach (var test in _indicatorTestCases.Values)
                ScoreIndicatorTestCase(test, completed: false);
            _indicatorTestCases.Clear();
            return;
        }

        _indicatorTestFrameEnabled = !_timing.Paused && _players.LocalEntity != null;
    }

    private void SampleIndicatorRuntimeAttack(EntityUid weapon, EntityUid actor, in WindupCue cue,
        TimeSpan now, TimeSpan defenseTime, TimeSpan duration, bool parryable, bool synchronizedStrike,
        AttackCueTint tint, float progress)
    {
        if (!_indicatorTestFrameEnabled || actor == _players.LocalEntity ||
            !_remote.TryGetValue(GetNetEntity(weapon), out var packet) || packet.AttackId != cue.AttackId)
            return;

        var key = AdvancedMeleePresentationTimeline.KeyFor(packet);
        _indicatorTestSamples[key] = new IndicatorTestSample(actor, weapon, packet, now, defenseTime, _timing.CurTime,
            AdvancedMeleePresentationTimeline.ObserverTime(_timing), _timing.ServerTime, _timing.RealTime,
            cue.StrikeAt, duration, parryable, synchronizedStrike,
            tint, progress, _indicatorTestFrame);
    }

    private void SampleIndicatorRuntimeDraw(EntityUid actor, in AttackDisplay display, bool hasAttack)
    {
        if (_indicatorTestFrameEnabled && hasAttack && display.Width > 0f)
            _indicatorTestDraws[actor] = display;
    }

    private static bool SameIndicatorGameplaySchedule(in IndicatorTestSample a, in IndicatorTestSample b)
    {
        // PresentationStrike, revision and confirmation state intentionally do not
        // participate: a presentation-only correction must not close a gameplay window.
        var x = a.Packet;
        var y = b.Packet;
        return x.Strikes == y.Strikes && x.CueStarts == y.CueStarts &&
            x.StrikeCueStarts == y.StrikeCueStarts && x.ChargeEnds == y.ChargeEnds &&
            x.MaximumChargeEnd == y.MaximumChargeEnd && x.FeintPauseAt == y.FeintPauseAt &&
            x.IsCharged == y.IsCharged && x.ParryCounterattack == y.ParryCounterattack &&
            a.Duration == b.Duration && a.Parryable == b.Parryable;
    }

    private void EndIndicatorRuntimeFrame()
    {
        if (!_indicatorTestFrameEnabled)
            return;

        foreach (var (key, sample) in _indicatorTestSamples)
        {
            if (!_indicatorTestCases.TryGetValue(key, out var test))
            {
                test = new IndicatorTestCase(sample);
                _indicatorTestCases.Add(key, test);
            }
            else
            {
                var previous = test.Last;
                var sameSchedule = SameIndicatorGameplaySchedule(previous, sample);
                if (!sameSchedule)
                {
                    _indicatorTestScheduleChanges++;
                    test.ChangedAfterYellow |= test.SawRawYellow;
                    if (previous.Yellow || sample.Yellow)
                        Log.Info($"[indicator-test] RESCHEDULE (not a failure) {key}; old {DescribeIndicatorTestSample(previous)}; new {DescribeIndicatorTestSample(sample)}");
                }
                else if (previous.Yellow && sample.Red)
                {
                    _indicatorTestRawRegressions++;
                    test.Failed = true;
                    Log.Info($"[indicator-test] FAIL RAW_YELLOW_TO_RED {key}; " +
                        $"gapFrames={sample.Frame - previous.Frame}; old {DescribeIndicatorTestSample(previous)}; new {DescribeIndicatorTestSample(sample)}");
                }
                test.Last = sample;
            }

            test.PredictedSwingDueFrame = null;
            test.MissingAfterYellow = false;
            test.SawRawYellow |= sample.Yellow;
            // Independently check the new visual contract, not just the absence of red.
            if (sample.SynchronizedStrike)
            {
                var remaining = sample.Packet.Strikes - sample.Defense;
                var complete = remaining <= TimeSpan.Zero;
                var expected = complete ? AttackCueTint.AwaitingStrike :
                    sample.Parryable && remaining < sample.Duration ? AttackCueTint.ParryWindow : AttackCueTint.Strike;
                var valid = sample.Tint == expected && (!complete || sample.Progress == 1f);
                if (!valid && !test.DeadlineFailure)
                {
                    test.DeadlineFailure = true;
                    test.Failed = true;
                    _indicatorTestDeadlineFailures++;
                    Log.Info($"[indicator-test] FAIL DEADLINE_MISMATCH {key}; expected={expected}; {DescribeIndicatorTestSample(sample)}");
                }
                if (complete && valid && !test.SawCompletedWindup)
                {
                    test.SawCompletedWindup = true;
                    _indicatorTestCompletedWindups++;
                    Log.Info($"[indicator-test] WINDUP_COMPLETE {key}; {DescribeIndicatorTestSample(sample)}");
                }
            }
            // Compare the current visual calculation to an input-clock reference.
            // This is diagnostic only (not an assertion of server acceptance/grace).
            var disagreement = (sample.Yellow || sample.Red) && sample.Yellow != sample.InputWindow;
            if (disagreement && !test.ClockDisagreement)
            {
                _indicatorTestClockDisagreements++;
                Log.Info($"[indicator-test] CLOCK_DIFFERENCE {key}; inputWindow={sample.InputWindow}; {DescribeIndicatorTestSample(sample)}");
            }
            test.ClockDisagreement = disagreement;

            // Don't fail intentionally hidden attacks (guard, off balance, missing sprite/PVS).
            // Compare final artwork for this weapon, not merely the actor's overall tint.
            string? issue = null;
            var awaitingStrike = sample.Tint == AttackCueTint.AwaitingStrike;
            if ((sample.Yellow || awaitingStrike) && sample.Progress > 0f &&
                _indicatorTestDraws.TryGetValue(sample.Actor, out var draw))
            {
                var left = draw.LeftArt.Weapon == sample.Weapon && draw.Left > 0f;
                var right = draw.RightArt.Weapon == sample.Weapon && draw.Right > 0f;
                var yellow = left && draw.LeftArt.Tint == AttackCueTint.ParryWindow ||
                    right && draw.RightArt.Tint == AttackCueTint.ParryWindow;
                var red = left && draw.LeftArt.Tint == AttackCueTint.Strike ||
                    right && draw.RightArt.Tint == AttackCueTint.Strike;
                test.SawDrawYellow |= yellow;
                var incorrectCompletedDraw = awaitingStrike &&
                    (left && (draw.LeftArt.Tint != AttackCueTint.AwaitingStrike || draw.Left != 1f) ||
                     right && (draw.RightArt.Tint != AttackCueTint.AwaitingStrike || draw.Right != 1f));
                if (incorrectCompletedDraw)
                    issue = "FAIL DRAW_DEADLINE_MISMATCH";
                else if (red)
                    issue = "FAIL DRAW_YELLOW_TO_RED";
                else if (!yellow && !left && !right &&
                    (draw.Left > 0f && draw.LeftArt.Tint == AttackCueTint.Strike ||
                     draw.Right > 0f && draw.RightArt.Tint == AttackCueTint.Strike))
                    issue = "SUSPECT REPLACED_BY_OTHER_CUE";

                if (issue != null && issue != test.LastDrawIssue)
                {
                    if (red || incorrectCompletedDraw)
                    {
                        test.Failed = true;
                        _indicatorTestDrawOverwrites++;
                    }
                    else
                    {
                        test.Replacement = true;
                        _indicatorTestReplacements++;
                    }
                    Log.Info($"[indicator-test] {issue} {key}; {DescribeIndicatorTestSample(sample)}; " +
                        $"left={draw.LeftArt.Weapon}/{draw.LeftArt.Tint}/{draw.Left:F3} " +
                        $"right={draw.RightArt.Weapon}/{draw.RightArt.Tint}/{draw.Right:F3} dual={draw.Dual}");
                }
            }
            test.LastDrawIssue = issue;
        }

        // Swing playback runs after this visual system; observe MarkPresented on the
        // following frame. Do not call a disappeared/cancelled cue a passing attack.
        _indicatorTestFinished.Clear();
        foreach (var (key, test) in _indicatorTestCases)
        {
            if (!_remote.TryGetValue(key.Weapon, out var packet) ||
                AdvancedMeleePresentationTimeline.KeyFor(packet) != key ||
                packet.PresentationState == AdvancedMeleeVisualState.Cancelled)
            {
                ScoreIndicatorTestCase(test, completed: false);
                _indicatorTestFinished.Add(key);
            }
            else if (_presentation.HasPresented(packet, out var timeline))
            {
                ScoreIndicatorTestCase(test, completed: true);
                _indicatorTestFinished.Add(key);
            }
            else if (test.Last.Yellow && !_indicatorTestSamples.ContainsKey(key) &&
                IsIndicatorRuntimePredictedSwingDue(packet, timeline))
            {
                // Presentation runs after this test. If the same eligible schedule is
                // still due on the next frame, the existing playback failed to launch.
                if (test.PredictedSwingDueFrame.HasValue && !test.SwingDeadlineFailed &&
                    test.Last.Packet.Strikes == packet.Strikes && test.Last.Packet.FeintPauseAt == packet.FeintPauseAt)
                {
                    test.SwingDeadlineFailed = test.Failed = true;
                    _indicatorTestSwingDeadlineFailures++;
                    Log.Info($"[indicator-test] FAIL SWING_DEADLINE_MISSED {key}; rev={packet.Revision}; firstDueFrame={test.PredictedSwingDueFrame} currentFrame={_indicatorTestFrame}");
                }
                test.PredictedSwingDueFrame ??= _indicatorTestFrame;
            }
            else if (test.Last.Yellow && !_indicatorTestSamples.ContainsKey(key) && !test.MissingAfterYellow)
            {
                // The cue may have expired on its clock before the presentation actually
                // runs. A missing sample is not by itself a failed parry-window assertion.
                test.MissingAfterYellow = true;
                _indicatorTestMissingCueEpisodes++;
                var drawInfo = "no final attack display";
                if (_indicatorTestDraws.TryGetValue(test.Last.Actor, out var draw))
                {
                    drawInfo = $"left={draw.LeftArt.Weapon}/{draw.LeftArt.Tint}/{draw.Left:F3} " +
                        $"right={draw.RightArt.Weapon}/{draw.RightArt.Tint}/{draw.Right:F3}";
                    if (draw.Left > 0f && draw.LeftArt.Tint == AttackCueTint.Strike ||
                        draw.Right > 0f && draw.RightArt.Tint == AttackCueTint.Strike)
                    {
                        test.Replacement = true;
                        _indicatorTestReplacements++;
                        drawInfo = "SUSPECT red replacement; " + drawInfo;
                    }
                }
                Log.Info($"[indicator-test] CUE_MISSING_AFTER_YELLOW {key}; currentRev={packet.Revision} " +
                    $"currentPhase={packet.Phase} currentState={packet.PresentationState} {drawInfo}; " +
                    $"previous {DescribeIndicatorTestSample(test.Last)}");
            }
        }
        foreach (var key in _indicatorTestFinished)
            _indicatorTestCases.Remove(key);
    }

    private bool IsIndicatorRuntimePredictedSwingDue(MsgAdvancedLightAttackCue packet,
        AdvancedMeleePresentationTimeline? timeline)
    {
        if (timeline == null || timeline.Message != packet || _timing.Paused || _players.LocalEntity == null ||
            packet.Attacker == GetNetEntity(_players.LocalEntity) ||
            !TryGetEntityData(packet.Attacker, out var actor, out var actorMeta) || !CanDisplay(actor.Value, actorMeta) ||
            !TryGetEntityData(packet.Weapon, out _, out var weaponMeta) ||
            (weaponMeta.Flags & MetaDataFlags.Detached) != 0 || weaponMeta.EntityLifeStage >= EntityLifeStage.Terminating)
            return false;
        var (attackTime, defenseTime) = AdvancedMeleePresentationSystem.GetWindupTimes(packet, timeline,
            AdvancedMeleePresentationTimeline.ObserverTime(_timing), _timing.ServerTime, _timing.CurTime);
        return timeline.PredictedSwingDue(attackTime, defenseTime);
    }

    private void ScoreIndicatorTestCase(IndicatorTestCase test, bool completed)
    {
        if (test.Failed)
            _indicatorTestFail++;
        else if (completed && test.SawDrawYellow && !test.Replacement && !test.ChangedAfterYellow)
            _indicatorTestPass++;
        else
            _indicatorTestIncomplete++;
    }

    private void FinishIndicatorRuntimeTest(string reason)
    {
        if (!_indicatorTestRunning)
            return;

        foreach (var test in _indicatorTestCases.Values)
            ScoreIndicatorTestCase(test, completed: false);
        var result = _indicatorTestFail > 0 ? "FAIL" :
            _indicatorTestPass > 0 && _indicatorTestReplacements == 0 && _indicatorTestBadModeFrames == 0 ? "PASS" : "INCONCLUSIVE";
        Log.Info($"[indicator-test] {result} SUMMARY reason={reason} passed={_indicatorTestPass} failed={_indicatorTestFail} " +
            $"incomplete={_indicatorTestIncomplete} rawRegressions={_indicatorTestRawRegressions} " +
            $"drawOverwrites={_indicatorTestDrawOverwrites} replacementEpisodes={_indicatorTestReplacements} " +
            $"reschedules={_indicatorTestScheduleChanges} clockDifferenceEpisodes={_indicatorTestClockDisagreements} " +
            $"missingCueEpisodes={_indicatorTestMissingCueEpisodes} deadlineFailures={_indicatorTestDeadlineFailures} " +
            $"completedWindups={_indicatorTestCompletedWindups} swingDeadlineFailures={_indicatorTestSwingDeadlineFailures} invalidModeFrames={_indicatorTestBadModeFrames} frames={_indicatorTestFrame}");
        _indicatorTestCases.Clear();
        _indicatorTestSamples.Clear();
        _indicatorTestDraws.Clear();
        _indicatorTestFinished.Clear();
        _indicatorTestRunning = _indicatorTestFrameEnabled = false;
    }

    private static string DescribeIndicatorTestSample(in IndicatorTestSample s) =>
        $"frame={s.Frame} rev={s.Packet.Revision} phase={s.Packet.Phase} state={s.Packet.PresentationState} " +
        $"tint={s.Tint} parryable={s.Parryable} progress={s.Progress:F3} " +
        $"now={s.Now.TotalMilliseconds:F1} defense={s.Defense.TotalMilliseconds:F1} input={s.Input.TotalMilliseconds:F1} observer={s.Observer.TotalMilliseconds:F1} " +
        $"serverReal={s.ServerReal.TotalMilliseconds:F1} localReal={s.LocalReal.TotalMilliseconds:F1} " +
        $"gameStrike={s.Packet.Strikes.TotalMilliseconds:F1} visualStrike={s.VisualStrike.TotalMilliseconds:F1} " +
        $"presentationStrike={s.Packet.PresentationStrike.TotalMilliseconds:F1} " +
        $"remaining={(s.VisualStrike - s.Now).TotalMilliseconds:F1} inputRemaining={(s.Packet.Strikes - s.Input).TotalMilliseconds:F1} " +
        $"defenseRemaining={(s.Packet.Strikes - s.Defense).TotalMilliseconds:F1} synchronized={s.SynchronizedStrike} " +
        $"duration={s.Duration.TotalMilliseconds:F1} cueStarts={s.Packet.CueStarts.TotalMilliseconds:F1} " +
        $"strikeCueStarts={s.Packet.StrikeCueStarts.TotalMilliseconds:F1} chargeEnd={s.Packet.ChargeEnds.TotalMilliseconds:F1} " +
        $"counter={s.Packet.ParryCounterattack} charged={s.Packet.IsCharged} feint={s.Packet.FeintPauseAt.HasValue} " +
        $"serverSimSample={s.Packet.ServerSimulationSample.TotalMilliseconds:F1} serverRealSample={s.Packet.ServerRealSample.TotalMilliseconds:F1}";
}
