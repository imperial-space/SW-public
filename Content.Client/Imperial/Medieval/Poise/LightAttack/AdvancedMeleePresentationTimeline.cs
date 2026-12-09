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
    private float _elapsed;
    private TimeSpan _attackTime;
    private TimeSpan _windupTime;

    public AdvancedMeleePresentationKey Key => KeyFor(Message!);

    public static AdvancedMeleePresentationKey KeyFor(MsgAdvancedLightAttackCue message)
        => new(message.Attacker, message.Weapon, message.AttackId, message.Started);

    internal static TimeSpan ObserverTime(IClientGameTiming timing)
    {
        // Match the processed snapshot and the transform interpolation that follows it.
        // Stay within the tick until another authoritative snapshot is available.
        var (baseTime, baseTick) = timing.TimeBase;
        var tickLength = timing.TickPeriod.Ticks;
        var ticksFromBase = (long) timing.LastProcessedTick.Value - baseTick.Value;
        var fraction = timing.InSimulation ? 0 : Math.Min(timing.TickRemainder.Ticks, tickLength - 1);
        return baseTime + TimeSpan.FromTicks(ticksFromBase * tickLength + fraction);
    }

    internal static bool InterruptedByParry(MsgAdvancedLightAttackCue cue, TimeSpan starts, TimeSpan ends, TimeSpan now)
    {
        var strike = cue.PresentationState == AdvancedMeleeVisualState.None ? cue.Strikes : cue.PresentationStrike;
        return (cue.PresentationState is AdvancedMeleeVisualState.None or AdvancedMeleeVisualState.Scheduled) &&
               starts < ends && starts <= now && cue.Started < starts && starts <= strike;
    }

    public bool Accept(MsgAdvancedLightAttackCue message, NetEntity? localPlayer = null)
    {
        if (localPlayer == message.Attacker || Message is { } current && message.Revision <= current.Revision)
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
        }
        else
        {
            Presented = false;
            _elapsed = 0f;
            _attackTime = TimeSpan.Zero;
            _windupTime = TimeSpan.Zero;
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

    internal TimeSpan WindupTime(TimeSpan attackTime, TimeSpan? inputTime)
    {
        // The local player sends defense input on the predicted clock. Keep the
        // windup at least that far along without advancing observer swing playback.
        var current = inputTime is { } predicted && predicted > attackTime ? predicted : attackTime;
        if (current > _windupTime)
            _windupTime = current;
        return _windupTime;
    }

    public bool Due(TimeSpan simulationTime)
        => Message is { Presentation: not null } message &&
           message.PresentationState is AdvancedMeleeVisualState.Scheduled or AdvancedMeleeVisualState.Confirmed &&
           simulationTime >= message.PresentationStrike;

    internal bool SwingDue(TimeSpan attackTime, TimeSpan snapshotTime)
        => Due(attackTime) && (Message?.PresentationState != AdvancedMeleeVisualState.Scheduled || Due(snapshotTime));

    public float Elapsed(TimeSpan simulationTime)
    {
        if (Message == null)
            return 0f;
        var elapsed = MathF.Max(0f, (float) (simulationTime - Message.PresentationStrike).TotalSeconds);
        // Clock/confirmation adjustments never restart an already visible swing.
        if (Presented)
            _elapsed = MathF.Max(_elapsed, elapsed);
        else
            _elapsed = elapsed;
        return _elapsed;
    }

    public void MarkPresented() => Presented = true;
}
