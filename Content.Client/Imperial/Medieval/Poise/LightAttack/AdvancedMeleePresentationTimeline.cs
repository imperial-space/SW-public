using System;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Robust.Client.Timing;
using Robust.Shared.GameObjects;

namespace Content.Client.Imperial.Medieval.Poise.LightAttack;

public readonly record struct AdvancedMeleePresentationKey(NetEntity Attacker, NetEntity Weapon, uint AttackId, TimeSpan Started);

/// <summary>Ordering and absolute presentation time, independent of entity simulation.</summary>
public sealed class AdvancedMeleePresentationTimeline
{
    public MsgAdvancedLightAttackCue? Message { get; private set; }
    public bool Presented { get; private set; }
    public bool DefenseSampled { get; set; }
    private float _elapsed;
    private TimeSpan _attackTime;
    private TimeSpan _defenseTime;
    internal TimeSpan? PredictedStrike { get; private set; }

    public AdvancedMeleePresentationKey Key => KeyFor(Message!);

    public static AdvancedMeleePresentationKey KeyFor(MsgAdvancedLightAttackCue message)
        => new(message.Attacker, message.Weapon, message.AttackId, message.Started);

    internal static TimeSpan ObserverTime(IClientGameTiming timing)
    {
        // Match the processed snapshot and the transform interpolation that follows it.
        // Stay within the tick until another authoritative snapshot is available.
        var (baseTime, baseTick) = timing.TimeBase;
        var tickLength = timing.TickPeriod.Ticks;
        var ticksFromBase = (long)timing.LastProcessedTick.Value - baseTick.Value;
        var fraction = timing.InSimulation ? 0 : Math.Min(timing.TickRemainder.Ticks, tickLength - 1);
        return baseTime + TimeSpan.FromTicks(ticksFromBase * tickLength + fraction);
    }

    public bool Accept(MsgAdvancedLightAttackCue message)
    {
        if (Message is { } current && message.Revision <= current.Revision)
            return false;
        if (Message is { } previous && KeyFor(previous) == KeyFor(message))
        {
            // Terminal messages cannot be undone by a later scheduled-state
            // fallback for the same attack. New attacks have a different key.
            if (previous.PresentationState == AdvancedMeleeVisualState.Cancelled &&
                message.PresentationState != AdvancedMeleeVisualState.Cancelled ||
                previous.PresentationState == AdvancedMeleeVisualState.Confirmed &&
                message.PresentationState == AdvancedMeleeVisualState.Scheduled)
                return false;

            // Only an unconfirmed predicted swing can be invalidated by a revised schedule.
            // Aim-only revisions and confirmation retain the existing playback.
            if (PredictedStrike.HasValue && previous.PresentationState == AdvancedMeleeVisualState.Scheduled &&
                message.PresentationState != AdvancedMeleeVisualState.Confirmed &&
                (!CanPredictStrike(message) || previous.Strikes != message.Strikes ||
                 previous.CueStarts != message.CueStarts || previous.StrikeCueStarts != message.StrikeCueStarts ||
                 previous.IsCharged != message.IsCharged))
                ResetPlayback();
        }
        else
        {
            ResetPlayback();
            _attackTime = TimeSpan.Zero;
            _defenseTime = TimeSpan.Zero;
        }
        Message = message;
        return true;
    }

    internal TimeSpan AttackTime(TimeSpan snapshotTime, TimeSpan serverRealTime)
    {
        var current = snapshotTime;
        if (Message is { } message && serverRealTime > TimeSpan.Zero && message.ServerRealSample > TimeSpan.Zero)
        {
            // The direct cue pairs the server clock with the simulation clock at publication.
            // Age that sample without waiting for the buffered pose or using the predicted input tick.
            var age = serverRealTime > message.ServerRealSample ? serverRealTime - message.ServerRealSample : TimeSpan.Zero;
            var projected = message.ServerSimulationSample + age;
            if (projected > current)
                current = projected;
        }

        if (current > _attackTime)
            _attackTime = current;
        return _attackTime;
    }

    internal TimeSpan DefenseTime(TimeSpan attackTime, TimeSpan? inputTime)
    {
        // Highlight parry eligibility on the clock that will send defense input.
        var current = inputTime is { } predicted && predicted > attackTime ? predicted : attackTime;
        if (current > _defenseTime)
            _defenseTime = current;
        return _defenseTime;
    }

    internal static (TimeSpan Time, bool FeintPaused) SampleWindup(TimeSpan now, TimeSpan strikeAt, TimeSpan? pauseAt,
        bool charged, bool pauseConfirmed, TimeSpan? snapshotTime = null)
    {
        if (pauseAt is { } pause && (charged || pause < strikeAt) && (pauseConfirmed || now >= pause))
            return (pause, true);

        // An extrapolated strike can pass before the snapshot carrying a late feint arrives.
        if (now >= strikeAt && snapshotTime is { } snapshot && snapshot < strikeAt)
            return (strikeAt - TimeSpan.FromTicks(1), false);

        return (now, false);
    }

    /// <summary>
    /// Compress the visible final windup into the time left on the defense clock.
    /// Both elapsed server time and remaining defense time are monotonic for a fixed schedule.
    /// This starts at zero at the visible cue start, rather than jumping ahead by the prediction lead.
    /// The same predicted deadline also starts the existing observer swing playback.
    /// </summary>
    internal static (float Progress, bool Complete, bool ParryWindowOpen) SampleSynchronizedStrike(
        TimeSpan starts, TimeSpan strikeAt, TimeSpan visualTime, TimeSpan defenseTime, TimeSpan parryDuration)
    {
        var remaining = strikeAt - defenseTime;
        if (remaining <= TimeSpan.Zero)
            return (1f, true, false);

        var elapsed = Math.Max(0d, (visualTime - starts).TotalSeconds);
        var progress = (float)(elapsed / (elapsed + remaining.TotalSeconds));
        return (progress, false, remaining < parryDuration);
    }

    private static bool CanPredictStrike(MsgAdvancedLightAttackCue message)
    {
        // Never predict a strike using a schedule still open to skill modifications.
        if (message.SkillWindupOpen)
            return false;
        if (message.Presentation == null)
            return false;
        if (message.PresentationState is not (AdvancedMeleeVisualState.Scheduled or AdvancedMeleeVisualState.Confirmed))
            return false;
        if (message.Phase is not (AdvancedLightAttackPhase.Preparing or AdvancedLightAttackPhase.Windup or AdvancedLightAttackPhase.Recovery))
            return false;
        return !message.ParryCounterattack && !message.FeintPauseAt.HasValue;
    }

    // Share the indicator's deadline, not its animation progress or parry eligibility.
    internal bool PredictedSwingDue(TimeSpan attackTime, TimeSpan defenseTime)
        => !Presented && Message is { } message && CanPredictStrike(message) &&
           attackTime >= (message.IsCharged ? message.StrikeCueStarts : message.CueStarts) &&
           defenseTime >= message.Strikes;

    public bool Due(TimeSpan simulationTime)
        => Message is { Presentation: not null } message &&
           message.Phase != AdvancedLightAttackPhase.FeintPaused &&
           message.PresentationState is AdvancedMeleeVisualState.Scheduled or AdvancedMeleeVisualState.Confirmed &&
           !(message.PresentationState == AdvancedMeleeVisualState.Scheduled &&
             message.FeintPauseAt is { } pause && pause < message.PresentationStrike) &&
           simulationTime >= message.PresentationStrike;

    internal bool SwingDue(TimeSpan attackTime, TimeSpan snapshotTime)
    {
        if (Message is { SkillWindupOpen: true, PresentationState: AdvancedMeleeVisualState.Scheduled })
            return false;
        return Due(attackTime) && (Message?.PresentationState != AdvancedMeleeVisualState.Scheduled || Due(snapshotTime));
    }

    public float Elapsed(TimeSpan simulationTime)
    {
        if (Message == null)
            return 0f;
        var elapsed = MathF.Max(0f, (float)(simulationTime - (PredictedStrike ?? Message.PresentationStrike)).TotalSeconds);
        // Clock/confirmation adjustments never restart an already visible swing.
        if (Presented)
            _elapsed = MathF.Max(_elapsed, elapsed);
        else
            _elapsed = elapsed;
        return _elapsed;
    }

    public void MarkPresented(TimeSpan? predictedStrike = null)
    {
        PredictedStrike = predictedStrike;
        Presented = true;
    }

    private void ResetPlayback()
    {
        Presented = false;
        DefenseSampled = false;
        PredictedStrike = null;
        _elapsed = 0f;
    }
}
