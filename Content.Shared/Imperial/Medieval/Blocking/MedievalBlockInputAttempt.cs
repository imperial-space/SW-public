using System;
using Content.Shared.Imperial.Medieval.Parry;

namespace Content.Shared.Imperial.Medieval.Blocking;

/// <summary>
/// Server-side history for one block activation. Active coverage is determined by
/// activation, impact-based linger and interruption; held passive coverage,
/// when enabled, continues only until the original release timestamp. Receipt times are used solely for the confirmation
/// deadline and never extend either interval.
/// </summary>
public readonly record struct MedievalBlockInputAttempt(
    uint InputId,
    EntityUid Item,
    TimeSpan Start,
    TimeSpan ActiveEnd,
    bool Hasty,
    TimeSpan ReceivedAt,
    long InputOrder,
    TimeSpan? ReleaseTime = null,
    TimeSpan? ReleaseReceivedAt = null,
    long ReleaseOrder = 0,
    TimeSpan? InputTime = null,
    TimeSpan? LingerImpact = null,
    TimeSpan? InterruptedAt = null,
    long InterruptionOrder = 0,
    TimeSpan? InferredReleaseTime = null,
    TimeSpan? InferredReleaseReceivedAt = null,
    long InferredReleaseOrder = 0,
    bool PassiveOnly = false)
{
    public TimeSpan EffectiveEnd => InterruptedAt is { } interrupted && interrupted < ActiveEnd
        ? interrupted : ActiveEnd;

    internal bool MatchesActivation(EntityUid? item, TimeSpan? start) => Item == item && Start == start;

    private bool InterruptedByImpact(TimeSpan impact, long impactInputOrder) =>
        InterruptedAt is { } interrupted &&
        MeleeDefenseInputSystem.IsAtOrBeforeImpact(interrupted, InterruptionOrder, impact, impactInputOrder);

    private bool IsEligibleAtImpact(TimeSpan impact, TimeSpan deadline, long impactInputOrder)
    {
        if (ReceivedAt > deadline)
            return false;

        return !InterruptedByImpact(impact, impactInputOrder);
    }

    public bool IsActiveAt(TimeSpan impact, TimeSpan confirmationDeadline, long impactInputOrder,
        TimeSpan grace, bool allowGrace)
    {
        if (PassiveOnly || ActiveEnd <= Start || !IsEligibleAtImpact(impact, confirmationDeadline, impactInputOrder))
            return false;

        // An attempt which has started cannot fall back to pre-activation grace.
        if (MeleeDefenseInputSystem.IsAtOrBeforeImpact(Start, InputOrder, impact, impactInputOrder))
            return impact < ActiveEnd;

        // A press processed after contact can only qualify through the existing
        // bounded block grace. This does not move the activation's actual start.
        return allowGrace && Start - impact <= grace;
    }

    // Use the impact clock, not the time at which the server confirms the hit.
    // A successful block still changes the original window to the legacy linger.
    public MedievalBlockInputAttempt LingerAfterHit(TimeSpan impact, TimeSpan duration)
    {
        if (PassiveOnly || impact >= ActiveEnd || duration <= TimeSpan.Zero)
            return this;

        if (LingerImpact is { } previous && impact >= previous)
            return this;

        // A direct hit can be processed while an earlier melee impact awaits
        // confirmation. The earliest successful impact owns the one-shot linger.
        var end = (impact < Start ? Start : impact) + duration;
        return this with { ActiveEnd = end, LingerImpact = impact };
    }

    public MedievalBlockInputAttempt Interrupt(TimeSpan time, long order) =>
        InterruptedAt is { } previous && previous <= time ? this : this with
        {
            InterruptedAt = time,
            InterruptionOrder = order,
        };

    public bool IsPassiveAt(TimeSpan impact, TimeSpan confirmationDeadline, long impactInputOrder)
    {
        if (!IsEligibleAtImpact(impact, confirmationDeadline, impactInputOrder))
            return false;

        if (PassiveOnly)
        {
            // Passive-only presses have no active window or pre-activation grace.
            // A re-press during an existing active window starts passive coverage at its end.
            if (impact < Start || !MeleeDefenseInputSystem.IsAtOrBeforeImpact(
                    InputTime ?? Start, InputOrder, impact, impactInputOrder))
                return false;
        }
        else if (ActiveEnd <= Start || impact < ActiveEnd)
            return false;

        // Keep inferred and explicit endpoints independently: a later correction
        // must not erase an endpoint that was known by an earlier deadline.
        return !EndedAt(ReleaseTime, ReleaseReceivedAt, ReleaseOrder) &&
            !EndedAt(InferredReleaseTime, InferredReleaseReceivedAt, InferredReleaseOrder);

        bool EndedAt(TimeSpan? end, TimeSpan? received, long order) =>
            end is { } release && received is { } receipt && receipt <= confirmationDeadline &&
            MeleeDefenseInputSystem.IsAtOrBeforeImpact(release, order, impact, impactInputOrder);
    }
}
