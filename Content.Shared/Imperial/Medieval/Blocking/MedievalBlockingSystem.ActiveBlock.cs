using Content.Shared.CCVar;
using Content.Shared.Damage.Events;
using Content.Shared.Imperial.Medieval.Poise.CombatStamina;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.MeleeParry.Components;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Configuration;

namespace Content.Shared.Imperial.Medieval.Blocking;

public sealed partial class MedievalBlockingSystem
{
    [Dependency] private readonly CombatStaminaSystem _combatStamina = default!;
    [Dependency] private readonly AdvancedAttackSystem _advancedAttack = default!;

    private TimeSpan RegularBlockWindow => ReadBlockTime(CCVars.RegularBlockDuration);
    private TimeSpan OffBalanceDuration => ReadBlockTime(CCVars.OffBalanceDuration);

    private TimeSpan ReadBlockTime(CVarDef<float> setting)
    {
        var seconds = _cfg.GetCVar(setting);
        return float.IsFinite(seconds) ? TimeSpan.FromSeconds(Math.Clamp((double) seconds, 0d, int.MaxValue)) : TimeSpan.Zero;
    }

    private float ReadBlockMultiplier(CVarDef<float> setting)
    {
        var multiplier = _cfg.GetCVar(setting);
        return float.IsFinite(multiplier) ? Math.Clamp(multiplier, 0f, 1f) : setting.DefaultValue;
    }

    private bool CanStartActiveBlock(EntityUid user, MedievalBlockStateComponent state, TimeSpan pressTime)
    {
        if (state.ActiveItem != null || state.AwaitingBlockOutcome || IsOffBalanceAt(state, _timing.CurTime))
            return false;

        return !TryComp<MeleeParryStorageComponent>(user, out var parry) || parry.VisualEnds <= pressTime;
    }

    private bool IsActiveItemValid(EntityUid user, EntityUid item) =>
        item == user ? GetNpcIntrinsicBlockWeapon(user) == item : _hands.IsHolding(user, item, out _);

    public bool HasBlockCommitment(EntityUid user, TimeSpan time) =>
        TryComp<MedievalBlockStateComponent>(user, out var state) && state.ActiveItem != null &&
        time < state.ActiveUntil;

    public bool IsAwaitingBlockOutcomeAt(EntityUid user, TimeSpan time) =>
        TryComp<MedievalBlockStateComponent>(user, out var state) && !state.InterceptedAttack &&
        state.PendingMeleeContacts > 0 && time >= state.ActiveUntil;

    public bool CanStartMeleeAttack(EntityUid user)
    {
        if (!TryComp<MedievalBlockStateComponent>(user, out var state))
            return true;

        var now = _timing.CurTime;
        if (IsOffBalanceAt(state, now) || state.AwaitingBlockOutcome)
            return false;

        return state.ActiveItem == null || state.InterceptedAttack && now >= state.ActiveFrom;
    }

    public void EndBlockForCounterattack(EntityUid user)
    {
        if (TryComp<MedievalBlockStateComponent>(user, out var state) && state.ActiveItem != null && state.InterceptedAttack &&
            _timing.CurTime >= state.ActiveFrom)
            EndBlockWindow(user, state, _timing.CurTime);
    }

    public void RewardActiveBlock(EntityUid user, MedievalBlock block, StaminaCostPaidEvent stamina)
    {
        var effectiveness = block.Hasty ? ReadBlockMultiplier(CCVars.HastyBlockEffectMultiplier) : 1f;
        _combatStamina.RestorePendingAfterBlock(user, stamina.ActualCost * 0.25f * effectiveness);
        var now = _timing.CurTime;
        foreach (var held in _hands.EnumerateHeld(user))
        {
            if (!TryComp<MeleeWeaponComponent>(held, out var weapon) || weapon.NextAttack <= now)
                continue;

            weapon.NextAttack = now + (weapon.NextAttack - now) * (1d - 0.5d * effectiveness);
            DirtyField(held, weapon, nameof(MeleeWeaponComponent.NextAttack));
        }
    }

    public void PenalizeBlockedAttack(EntityUid attacker, EntityUid weapon, uint sequence, TimeSpan recovery,
        MedievalBlock block, StaminaCostPaidEvent stamina)
    {
        var effectiveness = block.Hasty ? ReadBlockMultiplier(CCVars.HastyBlockEffectMultiplier) : 1f;
        _combatStamina.LosePendingAfterBlock(attacker, stamina.Refundable * 0.5f * effectiveness);
        if (!TryComp<MeleeWeaponComponent>(weapon, out var melee) || melee.RecoverySequence != sequence || recovery <= TimeSpan.Zero)
            return;

        melee.NextAttack += recovery * (0.30d * effectiveness);
        DirtyField(weapon, melee, nameof(MeleeWeaponComponent.NextAttack));
    }

    public bool TrackPendingBlockContact(EntityUid user, TimeSpan started)
    {
        if (!TryComp<MedievalBlockStateComponent>(user, out var state) || state.ActiveFrom != started || state.ActiveItem == null)
            return false;

        state.PendingMeleeContacts++;
        return true;
    }

    public void FinishPendingBlockContact(EntityUid user, TimeSpan started)
    {
        if (!TryComp<MedievalBlockStateComponent>(user, out var state) || state.ActiveFrom != started || state.PendingMeleeContacts == 0)
            return;

        state.PendingMeleeContacts--;
        if (state.PendingMeleeContacts == 0 && state.AwaitingBlockOutcome)
            ResolveEndedBlock(user, state);
    }

    private void EndBlockWindow(EntityUid user, MedievalBlockStateComponent state, TimeSpan ended)
    {
        state.ActiveItem = null;
        state.ActivationPending = false;
        if (ended < state.ActiveUntil)
            state.ActiveUntil = ended;

        state.AwaitingBlockOutcome = !state.InterceptedAttack && (!_net.IsServer || state.PendingMeleeContacts > 0);
        if (state.AwaitingBlockOutcome)
            Changed(user, state);
        else
            ResolveEndedBlock(user, state);
    }

    private void ResolveEndedBlock(EntityUid user, MedievalBlockStateComponent state)
    {
        state.AwaitingBlockOutcome = false;
        if (_net.IsServer && !state.InterceptedAttack)
        {
            state.OffBalanceFrom = state.ActiveUntil;
            state.OffBalanceUntil = state.OffBalanceFrom + OffBalanceDuration;
            if (IsOffBalanceAt(state, _timing.CurTime))
            {
                state.StanceCollisionSuspended = true;
                if (state.StanceShield is { } shield && GetStanceProfile(user, shield)?.StanceBlocksMovement == true)
                    SetStanceCollision(user, state, false);
            }
        }

        Changed(user, state);
    }

    private void UpdateOffBalance(EntityUid user, MedievalBlockStateComponent state)
    {
        if (!state.StanceCollisionSuspended || _timing.CurTime < state.OffBalanceUntil)
            return;

        state.StanceCollisionSuspended = false;
        if (GetValidStanceShield(user, state) is { } shield && GetStanceProfile(user, shield)?.StanceBlocksMovement == true)
            SetStanceCollision(user, state, true);
        Changed(user, state);
    }

    private bool IsOffBalanceAt(MedievalBlockStateComponent state, TimeSpan time)
    {
        if (state.OffBalanceFrom <= time && time < state.OffBalanceUntil)
            return true;

        // A hit can resolve at expiry before the guard update records the failed block.
        // Pending contacts can still turn the block into a success.
        return _net.IsServer && state.ActiveItem != null && !state.InterceptedAttack &&
            state.PendingMeleeContacts == 0 && state.ActiveUntil <= time && time < state.ActiveUntil + OffBalanceDuration;
    }

    public bool IsOffBalanceAt(EntityUid user, TimeSpan time) =>
        TryComp<MedievalBlockStateComponent>(user, out var state) && IsOffBalanceAt(state, time);

    public (TimeSpan Start, TimeSpan End) GetOffBalancePresentationInterval(MedievalBlockStateComponent state, bool predictOutcome)
    {
        // The local client knows when its block expires before the outcome snapshot arrives.
        if (predictOutcome && !state.InterceptedAttack && (state.ActiveItem != null || state.AwaitingBlockOutcome))
            return (state.ActiveUntil, state.ActiveUntil + OffBalanceDuration);

        return (state.OffBalanceFrom, state.OffBalanceUntil);
    }

    public float GetOffBalancePoiseMultiplier(EntityUid user, EntityUid? source)
    {
        var impact = IsConfirmedMeleeTarget(user, source) ? _confirmedImpactTime : null;
        if (!IsOffBalanceAt(user, impact ?? _timing.CurTime))
            return 1f;

        var multiplier = _cfg.GetCVar(CCVars.OffBalancePoiseMultiplier);
        return float.IsFinite(multiplier) ? Math.Max(0f, multiplier) : 1f;
    }

    private bool RetainsBlockPenalties(MedievalBlockStateComponent state, TimeSpan time) =>
        state.AwaitingBlockOutcome || IsOffBalanceAt(state, time);

    public float? GetMovementMultiplier(EntityUid user, TimeSpan time) =>
        TryComp<MedievalBlockStateComponent>(user, out var state) ? GetMovementMultiplier(user, state, time) : null;

    private float? GetMovementMultiplier(EntityUid user, MedievalBlockStateComponent state, TimeSpan time) =>
        RetainsBlockPenalties(state, time) ? state.BlockMovementMultiplier : Guard(user, state, time)?.Profile.MovementMultiplier;

    public float? GetTurningMultiplier(EntityUid user, TimeSpan time)
    {
        if (!TryComp<MedievalBlockStateComponent>(user, out var state))
            return null;

        return RetainsBlockPenalties(state, time) ? state.BlockTurningMultiplier : Guard(user, state, time)?.Profile.TurningMultiplier;
    }
}
