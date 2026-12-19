using Content.Shared.CCVar;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Poise;

namespace Content.Shared.Imperial.Medieval.Blocking;

public sealed partial class MedievalBlockingSystem
{
    // Both sides use the same eligibility rule. NPC combat stays on its existing
    // presets, including when an NPC is possessed by a player.
    public bool GuardPowerEnabled => _cfg.GetCVar(CCVars.GuardPowerEnabled);

    public bool UsesGuardPower(EntityUid user)
    {
        if (!GuardPowerEnabled)
            return false;

        return CanUseGuardPower(user);
    }

    private bool CanUseGuardPower(EntityUid user) =>
        CompOrNull<PoiseComponent>(user) is { Npc: false } &&
        !HasComp<NpcDefenseComponent>(user) && !HasComp<NpcPlayerCombatComponent>(user);

    // Switching experiments is a state boundary. The server clears old coverage
    // and the normal component-state reconciliation corrects the predicting client.
    private void ResetGuardPowerMode()
    {
        if (!_net.IsServer)
            return;

        var query = EntityQueryEnumerator<MedievalBlockStateComponent>();
        while (query.MoveNext(out var user, out var state))
        {
            if (!CanUseGuardPower(user))
                continue;

            if (state.StanceShield is { } shield)
                LowerStance(user, shield);

            CloseHeldBlockInput(user, state, _timing.CurTime, _timing.CurTime);
            state.ActiveItem = null;
            state.VisualItem = null;
            state.ActiveFrom = state.ActiveUntil = _timing.CurTime;
            state.ActivationPending = false;
            state.AwaitingBlockOutcome = false;
            state.InterceptedAttack = false;
            state.PendingMeleeContacts = 0;
            state.OffBalanceFrom = state.OffBalanceUntil = TimeSpan.Zero;
            state.StanceCollisionSuspended = false;
            state.GuardPowerBroken = false;
            _blockInputHistory.Remove(user);
            _stanceHistory.Remove(user);
            SetGuardPowerCheckpoint(state, 0f, 0f, 0f, _timing.CurTime);
            Changed(user, state);
        }
    }

    private static float GuardRate(float value, float fallback) =>
        float.IsFinite(value) ? Math.Max(0f, value) : fallback;

    /// <summary>Read the predicted resource without changing or replicating the checkpoint.</summary>
    public bool TryGetGuardPower(EntityUid user, out float current, out float maximum)
    {
        current = maximum = 0f;
        if (!UsesGuardPower(user) || !TryComp<MedievalBlockStateComponent>(user, out var state))
            return false;

        if (state.GuardPowerCapacity <= 0f)
            return false;

        maximum = state.GuardPowerCapacity;
        current = GuardPowerMath.ValueAt(state.GuardPowerAtCheckpoint, maximum, state.GuardPowerRate,
            state.GuardPowerCheckpointTime, _timing.CurTime);
        return true;
    }

    /// <summary>
    /// Read Guard Power for the HUD, including the initial full balance before
    /// the first block creates a checkpoint. Never allocate or dirty a component.
    /// </summary>
    public bool TryGetGuardPowerForDisplay(EntityUid user, out float current, out float maximum)
    {
        if (TryGetGuardPower(user, out current, out maximum))
            return true;

        if (!UsesGuardPower(user))
            return false;

        // First initialization uses exactly the same equipment selection and
        // capacity rule. There is no prior balance to preserve in this case.
        maximum = GetGuardPowerProfile(user, null)?.GuardPower ?? 0f;
        current = maximum;
        return maximum > 0f;
    }

    private void UpdateGuardPower(EntityUid user, MedievalBlockStateComponent state)
    {
        if (!SimulatesGuard(user))
            return;

        var now = _timing.CurTime;
        if (!UsesGuardPower(user))
        {
            if (state.GuardPowerCapacity <= 0f)
                return;

            SetGuardPowerCheckpoint(state, 0f, 0f, 0f, now);
            Dirty(user, state);
            return;
        }

        if (state.GuardPowerCapacity > 0f && now < state.GuardPowerCheckpointTime)
            return;

        var guard = Guard(user, state, now);
        var profile = GetGuardPowerProfile(user, guard);
        var capacity = profile?.GuardPower ?? state.GuardPowerCapacity;
        if (capacity <= 0f)
            return;

        var current = GuardPowerMath.ValueAt(state.GuardPowerAtCheckpoint, state.GuardPowerCapacity,
            state.GuardPowerRate, state.GuardPowerCheckpointTime, now);
        current = GuardPowerMath.WithCapacity(current, state.GuardPowerCapacity, capacity);

        if (state.GuardPowerBroken && now >= state.OffBalanceUntil)
        {
            state.GuardPowerBroken = false;
            // Recovery while unguarded continues, but is unusable during the
            // debuff. The end-of-break grant never takes recovered power away.
            current = Math.Max(current, capacity * state.GuardPowerBreakRecoveryFraction);
            SetGuardPowerCheckpoint(state, current, capacity, GuardPowerRateFor(user, state, guard, profile), now);
            _movement.RefreshMovementSpeedModifiers(user);
            Dirty(user, state);
            return;
        }

        // Check depletion before changing rate (e.g. a release on the tick the
        // held weapon runs out). A drain break has no incoming poise penalty.
        if (!state.GuardPowerBroken && state.GuardPowerRate < 0f && current <= 0f)
        {
            StartGuardBreak(user, state, capacity, profile);
            Dirty(user, state);
            return;
        }

        var rate = GuardPowerRateFor(user, state, guard, profile);
        if (capacity == state.GuardPowerCapacity && rate == state.GuardPowerRate)
            return;

        SetGuardPowerCheckpoint(state, current, capacity, rate, now);
        Dirty(user, state);
    }

    private float GuardPowerRateFor(EntityUid user, MedievalBlockStateComponent state, MedievalBlock? guard,
        MedievalBlockProfilePrototype? profile) =>
        GuardPowerMath.Rate(guard,
            GuardRate(profile?.GuardPowerRecoveryPerSecond ?? 1f, 1f),
            GuardRate(profile?.GuardPowerWeaponDrain ?? 2f, 2f),
            guard?.Shield != null && ShieldStanceEnabled(user, state));

    private void StartGuardBreak(EntityUid user, MedievalBlockStateComponent state, float capacity,
        MedievalBlockProfilePrototype? profile)
    {
        var now = _timing.CurTime;
        state.GuardPowerBroken = true;
        // Equipment swaps during Off Balance cannot change the pending grant.
        var fraction = profile?.GuardPowerBreakRecoveryFraction ?? 1f;
        state.GuardPowerBreakRecoveryFraction = float.IsFinite(fraction) ? Math.Clamp(fraction, 0f, 1f) : 1f;
        state.OffBalanceFrom = now;
        state.OffBalanceUntil = now + ReadBlockTime(CCVars.GuardPowerOffBalanceDuration);
        SetGuardPowerCheckpoint(state, 0f, capacity, GuardPowerRateFor(user, state, Guard(user, state, now), profile), now);
        state.StanceCollisionSuspended = true;
        if (state.StanceShield is { } shield && GetStanceProfile(user, shield)?.StanceBlocksMovement == true)
            SetStanceCollision(user, state, false);

        // Keep an existing timed active window. The next hit uses degraded
        // protection; no extra active time or new cooldown is granted.
        _movement.RefreshMovementSpeedModifiers(user);
    }

    // Historical input decides coverage; resource availability is evaluated at
    // resolution, not rolled back to the historical impact. Freeze the result
    // for the health/stamina/poise transaction.
    private MedievalBlock? PrepareGuardForHit(EntityUid user, MedievalBlock? block, TimeSpan? impact = null)
    {
        if (block is not { } guard || !UsesGuardPower(user))
            return block;

        if (!TryComp<MedievalBlockStateComponent>(user, out var state))
            return null;

        UpdateGuardPower(user, state);

        var broken = guard.GuardBroken || state.GuardPowerBroken || IsOffBalanceAt(user, state, _timing.CurTime);
        if (impact is { } time && IsOffBalanceAt(user, state, time))
            broken = true;
        if (!TryGetGuardPower(user, out var current, out var capacity) || current <= 0f)
            broken = true;

        if (broken && !guard.Active)
            return null;

        return guard with { GuardPowerMode = true, GuardBroken = broken, GuardCapacityAtHit = capacity };
    }

    /// <summary>Consume raw incoming poise before armor; only a break returns a penalty.</summary>
    public bool TryAbsorbGuardPoise(EntityUid user, MedievalBlock block, int incoming, out float penalty)
    {
        penalty = 0f;
        if (!block.AbsorbsPoise || !UsesGuardPower(user) || incoming <= 0)
            return false;

        // Remote entities are reconciled by the server, not simulated by the
        // attacker's client. The local defender's networked checkpoint can replay.
        if (!SimulatesGuard(user))
            return true;

        if (!TryComp<MedievalBlockStateComponent>(user, out var state))
            return false;

        UpdateGuardPower(user, state);

        if (state.GuardPowerBroken || !TryGetGuardPower(user, out var current, out var capacity) || current <= 0f)
            return false;

        var cost = GuardPowerMath.HitCost(block, incoming);
        // A shield can be destroyed by the health part of this same hit. Pay
        // in the capacity that was frozen for the hit, preserving the resource
        // fraction if the resulting equipment change scaled the checkpoint.
        if (block.GuardCapacityAtHit > 0f && block.GuardCapacityAtHit != capacity)
            cost *= capacity / block.GuardCapacityAtHit;
        var remaining = Math.Max(0f, current - cost);
        if (remaining <= 0f)
        {
            StartGuardBreak(user, state, capacity, block.Profile);
            var penaltyFraction = block.Shield != null ? block.Profile.GuardPowerBreakPoisePenalty : 0.25f;
            penalty = incoming * Math.Max(0f, penaltyFraction);
        }
        else
            SetGuardPowerCheckpoint(state, remaining, capacity, state.GuardPowerRate, _timing.CurTime);

        Dirty(user, state);
        return true;
    }

    private MedievalBlockProfilePrototype? GetGuardPowerProfile(EntityUid user, MedievalBlock? guard)
    {
        var profile = guard?.Profile;
        // Select equipment even outside combat mode so lowering a guard or
        // leaving combat does not reset the resource or prevent its recovery.
        if (profile == null && FindActiveItem(user, out var source) is { } item)
            profile = (source ?? ResolveActiveBlock(user, item))?.CreateProfile();

        if (profile?.GuardPower is { } capacity && float.IsFinite(capacity) && capacity > 0f)
            return profile;

        return null;
    }

    private static void SetGuardPowerCheckpoint(MedievalBlockStateComponent state,
        float current, float capacity, float rate, TimeSpan now)
    {
        state.GuardPowerAtCheckpoint = current;
        state.GuardPowerCapacity = capacity;
        state.GuardPowerRate = rate;
        state.GuardPowerCheckpointTime = now;
    }
}
