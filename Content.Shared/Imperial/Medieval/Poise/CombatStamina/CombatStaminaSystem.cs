using Content.Shared.CombatMode;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Inventory;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Content.Shared.Damage.Events;

namespace Content.Shared.Imperial.Medieval.Poise.CombatStamina;

/// <summary>
/// Server-authoritative refundable expenditure, with prediction for the owning player.
/// Ordinary stamina remains the source of truth for available stamina and critical state.
/// </summary>
public sealed class CombatStaminaSystem : EntitySystem
{
    [Dependency] private readonly SharedStaminaSystem _stamina = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;

    private enum ChangeKind : byte { Parry, Refund, FeintRecommit }
    private readonly record struct ChangeContext(ChangeKind Kind, float FixedChange = 0f);
    private readonly Dictionary<EntityUid, ChangeContext> _contexts = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PoiseComponent, ComponentStartup>(OnPoiseStartup);
        SubscribeLocalEvent<StaminaComponent, StaminaCostCheckEvent>(OnCostCheck);
        SubscribeLocalEvent<StaminaComponent, StaminaCostPaidEvent>(OnCostPaid);
        SubscribeLocalEvent<StaminaComponent, StaminaFinalChangeEvent>(OnFinalChange);
        SubscribeLocalEvent<StaminaComponent, StaminaNaturalRegenAttemptEvent>(OnNaturalRegen);
        SubscribeLocalEvent<StaminaComponent, StaminaDamageQueryEvent>(OnQuery);
    }

    private bool Simulates(EntityUid uid) => _net.IsServer || _players.LocalEntity == uid;

    private bool Eligible(EntityUid uid)
    {
        if (!TryComp<CombatModeComponent>(uid, out var combat) || !combat.IsInCombatMode)
            return false;

        var poise = CompOrNull<PoiseComponent>(uid);
        if (poise?.HasPoiseBreakPenalties == true)
            return false;

        return HasComp<NpcPlayerCombatComponent>(uid) ||
            poise is { Npc: false } && PoiseSystem.GetEffectivePoiseThreshold(poise) > 0;
    }

    private void OnPoiseStartup(Entity<PoiseComponent> entity, ref ComponentStartup args)
    {
        if (_net.IsServer && !entity.Comp.Npc && HasComp<StaminaComponent>(entity.Owner))
            EnsureComp<CombatStaminaComponent>(entity.Owner);
    }

    private void OnCostCheck(EntityUid uid, StaminaComponent stamina, ref StaminaCostCheckEvent args)
    {
        if (!Simulates(uid))
            return;
        Advance(uid);
    }

    private void OnCostPaid(EntityUid uid, StaminaComponent stamina, ref StaminaCostPaidEvent args)
    {
        if (!Simulates(uid) || _contexts.ContainsKey(uid) || !Eligible(uid))
            return;

        if (args.ActualCost is not (> 0f and <= float.MaxValue) || stamina.Critical)
            return;

        var combat = EnsureComp<CombatStaminaComponent>(uid);
        var fraction = GetRefundFraction(uid, combat);
        var added = args.ActualCost * fraction;
        if (added <= 0f)
            return;

        if (combat.Pending <= CombatStaminaMath.Epsilon)
        {
            combat.Pending = 0f;
            combat.RecoveryStarts = _timing.CurTime + combat.RecoveryDelay;
            combat.LastUpdate = _timing.CurTime;
        }

        var before = combat.Pending;
        combat.Pending = MathF.Min(stamina.StaminaDamage, before + added);
        args.Refundable = Math.Max(0f, combat.Pending - before);
        Dirty(uid, combat);
    }

    private float GetRefundFraction(EntityUid uid, CombatStaminaComponent combat)
    {
        if (HasComp<NpcPlayerCombatComponent>(uid))
            return NpcPlayerCombatComponent.CombatStaminaRefund;

        var fraction = combat.LightRefund;
        if (TryComp<InventoryComponent>(uid, out var inventory))
        {
            var slots = _inventory.GetSlotEnumerator((uid, inventory), SlotFlags.OUTERCLOTHING);
            while (slots.NextItem(out var item))
            {
                if (!TryComp<PoiseArmorComponent>(item, out var armor) || !armor.ProvidesArmorBonuses)
                    continue;
                fraction = armor.ArmorClass switch
                {
                    PoiseArmorClass.Medium => combat.MediumRefund,
                    PoiseArmorClass.Heavy => combat.HeavyRefund,
                    _ => combat.LightRefund,
                };
                break;
            }
        }

        return float.IsFinite(fraction) ? Math.Clamp(fraction, 0f, 1f) : 0f;
    }

    private void OnFinalChange(EntityUid uid, StaminaComponent stamina, ref StaminaFinalChangeEvent args)
    {
        if (!Simulates(uid))
            return;

        if (_contexts.TryGetValue(uid, out var context))
        {
            if (context.Kind is ChangeKind.Refund or ChangeKind.FeintRecommit)
            {
                // Fixed amounts are already in actual units after global scaling.
                args.Value = context.FixedChange;
                return;
            }

            if (args.Value > 0f && TryComp<CombatStaminaComponent>(uid, out var combat))
            {
                var split = CombatStaminaMath.SplitCost(GetPending(uid, combat), args.Value, 1f);
                args.Value = split.NormalCost;
                if (split.CombatSpent > 0f)
                    SetPending(uid, combat, combat.Pending - split.CombatSpent);
            }
        }

        // External healing may restore non-refundable expenditure first. Never keep
        // a pending refund larger than the actual remaining stamina deficit.
        if (args.Value < 0f && TryComp<CombatStaminaComponent>(uid, out var pending))
            SetPending(uid, pending, MathF.Min(pending.Pending, MathF.Max(0f, stamina.StaminaDamage + args.Value)));
    }

    private void OnNaturalRegen(EntityUid uid, StaminaComponent stamina, ref StaminaNaturalRegenAttemptEvent args)
    {
        if (GetPending(uid) > CombatStaminaMath.Epsilon)
            args.Cancelled = true;
    }

    private void OnQuery(EntityUid uid, StaminaComponent stamina, ref StaminaDamageQueryEvent args)
    {
        if (TryComp<CombatStaminaComponent>(uid, out var combat) && GetPending(combat, stamina) > CombatStaminaMath.Epsilon)
            args.Value = stamina.StaminaDamage;
    }

    public float GetPending(EntityUid uid, CombatStaminaComponent? combat = null, StaminaComponent? stamina = null)
    {
        if (!Resolve(uid, ref combat, false) || !Resolve(uid, ref stamina, false))
            return 0f;

        return GetPending(combat, stamina);
    }

    private static float GetPending(CombatStaminaComponent combat, StaminaComponent stamina)
        => float.IsFinite(combat.Pending)
            ? Math.Clamp(combat.Pending, 0f, MathF.Max(0f, stamina.StaminaDamage))
            : 0f;

    /// <summary>
    /// Dedicated sprint transaction. The sprint system owns movement/exhaustion
    /// eligibility; this method owns affordability and commits both balances.
    /// Retains the pre-damage cancellation hook, but bypasses final-damage
    /// interception and refundable-expenditure events.
    /// </summary>
    internal bool TrySpendSprint(EntityUid uid, StaminaComponent stamina, float cost)
    {
        var actualCost = cost * _stamina.UniversalStaminaDamageModifier;
        if (!Simulates(uid))
            return false;

        if (stamina.Critical || stamina.CritThreshold <= 0f)
            return false;

        if (!float.IsFinite(cost) || cost < 0f ||
            !float.IsFinite(actualCost) || actualCost < 0f)
            return false;

        var combat = CompOrNull<CombatStaminaComponent>(uid);
        var multiplier = combat?.SprintMultiplier ?? 0f;
        var pending = combat != null && Eligible(uid) ? GetPending(combat, stamina) : 0f;
        var split = CombatStaminaMath.SplitCost(pending, actualCost, multiplier);
        if (stamina.StaminaDamage + split.NormalCost >= stamina.CritThreshold)
            return false;
        if (actualCost == 0f)
            return true;

        // Preserve the expenditure cancellation contract (e.g. godmode and
        // spawn protection). A cancellation waives the entire sprint fee.
        // As before, sprint ignores resistance/event value changes.
        var ev = new BeforeStaminaDamageEvent(cost) { Expenditure = true };
        RaiseLocalEvent(uid, ref ev);
        if (stamina.Critical)
            return false;
        if (ev.Cancelled)
            return true;

        // Re-read after the callback before committing either balance.
        combat = CompOrNull<CombatStaminaComponent>(uid);
        pending = combat != null && Eligible(uid) ? GetPending(combat, stamina) : 0f;
        split = CombatStaminaMath.SplitCost(pending, actualCost, combat?.SprintMultiplier ?? 0f);
        if (!_stamina.TryApplySprintExpenditure(stamina, split.NormalCost))
            return false;
        if (combat != null && split.CombatSpent > 0f)
            SetPending(uid, combat, pending - split.CombatSpent);
        if (split.NormalCost > 0f)
            _stamina.CompleteSprintExpenditure(uid, stamina);
        return true;
    }

    /// <summary>Spends the full fee in actual stamina units without creating a refundable balance.</summary>
    internal bool TrySpendFeintRecommit(EntityUid uid, float cost)
    {
        if (!Simulates(uid) || !float.IsFinite(cost) || cost < 0f)
            return false;
        if (cost == 0f)
            return true;
        if (!TryComp<StaminaComponent>(uid, out var stamina))
            return true;
        if (stamina.Critical)
            return false;

        Advance(uid);
        var combat = CompOrNull<CombatStaminaComponent>(uid);
        var (poolSpent, normalCost) = CombatStaminaMath.SplitCost(GetPending(uid, combat, stamina), cost, 1f);
        if (normalCost > CombatStaminaMath.Epsilon)
        {
            var previous = PushContext(uid, new ChangeContext(ChangeKind.FeintRecommit, normalCost));
            try
            {
                if (!_stamina.TryTakeStamina(uid, normalCost, out var paid, stamina, ignoreResist: true, log: false) ||
                    paid.ActualCost <= 0f)
                    return false;
            }
            finally
            {
                RestoreContext(uid, previous);
            }
        }

        // A rejected normal-stamina charge leaves the pool available for a later attempt.
        if (combat != null && poolSpent > 0f)
            SetPending(uid, combat, combat.Pending - poolSpent);
        return true;
    }

    /// <summary>Only parry penalties consume the pool at 1:1; other incoming hits do not.</summary>
    public void ApplyParryStaminaDamage(EntityUid uid, float damage)
    {
        if (!float.IsFinite(damage) || damage < 0f)
            return;
        Advance(uid);
        var previous = PushContext(uid, new ChangeContext(ChangeKind.Parry));
        try
        {
            // Preserve the existing parry's resistance behavior and lack of a weapon
            // origin: it must bypass poise protection and cannot itself be parried.
            // The perfect-parry outcome supplies its own flash.
            _stamina.TakeStaminaDamage(uid, damage, visual: false);
        }
        finally
        {
            RestoreContext(uid, previous);
        }
    }

    public void OnPoiseBroken(EntityUid uid)
    {
        if (!Simulates(uid) || !TryComp<CombatStaminaComponent>(uid, out var combat))
            return;
        // PoiseSystem invokes this just before flipping the broken flag. Settle any
        // recovery already due, then refund half of the remaining balance once.
        Advance(uid);
        var fraction = float.IsFinite(combat.PoiseBreakRefund) ? Math.Clamp(combat.PoiseBreakRefund, 0f, 1f) : 0f;
        var refund = GetPending(uid) * fraction;
        Clear(uid);
        RestoreStamina(uid, refund);
    }

    internal void OnPoiseRecovered(EntityUid uid)
    {
        if (!TryComp<StaminaComponent>(uid, out var stamina) || stamina.CritThreshold is not (> 0f and <= float.MaxValue))
            return;

        var amount = stamina.StaminaDamage - stamina.CritThreshold * 0.5f;
        if (RestoreStamina(uid, amount, stamina, restoreWhileCritical: true) > 0f &&
            TryComp<CombatStaminaComponent>(uid, out var combat) && combat.Pending > stamina.StaminaDamage)
            SetPending(uid, combat, stamina.StaminaDamage);
    }

    public void Clear(EntityUid uid)
    {
        if (!Simulates(uid) || !TryComp<CombatStaminaComponent>(uid, out var combat))
            return;
        SetPending(uid, combat, 0f);
    }

    public void LosePendingAfterBlock(EntityUid uid, float requested)
    {
        if (!Simulates(uid) || requested <= 0f || !TryComp<CombatStaminaComponent>(uid, out var combat))
            return;

        Advance(uid);
        var pending = GetPending(uid, combat);
        if (pending > 0f)
            SetPending(uid, combat, pending - Math.Min(pending, requested));
    }

    public void RestorePendingAfterBlock(EntityUid uid, float requested)
    {
        if (!Simulates(uid) || requested <= 0f || !TryComp<CombatStaminaComponent>(uid, out var combat))
            return;

        Advance(uid);
        var pending = GetPending(uid, combat);
        var restored = RestoreStamina(uid, Math.Min(pending, requested));
        if (restored > 0f)
            SetPending(uid, combat, pending - restored);
    }

    private void SetPending(EntityUid uid, CombatStaminaComponent combat, float value)
    {
        combat.Pending = float.IsFinite(value) ? MathF.Max(0f, value) : 0f;
        if (combat.Pending <= CombatStaminaMath.Epsilon)
        {
            combat.Pending = 0f;
            combat.RecoveryStarts = TimeSpan.Zero;
            combat.LastUpdate = TimeSpan.Zero;
        }
        Dirty(uid, combat);
    }

    private float RestoreStamina(EntityUid uid, float amount, StaminaComponent? stamina = null, bool restoreWhileCritical = false)
    {
        if (!float.IsFinite(amount) || amount <= 0f || !Resolve(uid, ref stamina, false) ||
            stamina.Critical && !restoreWhileCritical)
            return 0f;
        amount = MathF.Min(amount, stamina.StaminaDamage);
        var before = stamina.StaminaDamage;
        var previous = PushContext(uid, new ChangeContext(ChangeKind.Refund, -amount));
        try
        {
            _stamina.TakeStaminaDamage(uid, -amount, stamina, visual: false, ignoreResist: true, log: false,
                restoreWhileCritical: restoreWhileCritical);
        }
        finally
        {
            RestoreContext(uid, previous);
        }
        return MathF.Max(0f, before - stamina.StaminaDamage);
    }

    private ChangeContext? PushContext(EntityUid uid, ChangeContext context)
    {
        ChangeContext? previous = _contexts.TryGetValue(uid, out var old) ? old : null;
        _contexts[uid] = context;
        return previous;
    }

    private void RestoreContext(EntityUid uid, ChangeContext? previous)
    {
        if (previous is { } context)
            _contexts[uid] = context;
        else
            _contexts.Remove(uid);
    }

    internal void Advance(EntityUid uid)
    {
        if (!Simulates(uid) || !TryComp<CombatStaminaComponent>(uid, out var combat) || combat.Pending <= 0f)
            return;
        Advance(uid, combat);
    }

    private void Advance(EntityUid uid, CombatStaminaComponent combat)
    {
        if (!TryComp<StaminaComponent>(uid, out var stamina))
            return;
        if (!Eligible(uid))
        {
            // Explicit break handling pays the emergency refund. Invalid/removed
            // combat state must never allow an old pool to survive.
            SetPending(uid, combat, 0f);
            return;
        }

        var now = _timing.CurTime;
        if (now <= combat.RecoveryStarts)
        {
            if (combat.Pending > stamina.StaminaDamage)
                SetPending(uid, combat, stamina.StaminaDamage);
            return;
        }
        var amount = stamina.Critical ? 0f : CombatStaminaMath.RecoveryAmount(
            GetPending(combat, stamina), combat.RecoveryPerSecond, combat.LastUpdate, combat.RecoveryStarts, now);
        combat.LastUpdate = now;
        // Set the clock before invoking stamina: movement refresh callbacks may reenter.
        if (amount > 0f)
        {
            var restored = _stamina.RestoreCombatStamina(uid, stamina, amount);
            SetPending(uid, combat, MathF.Min(stamina.StaminaDamage, combat.Pending - restored));
            if (restored > 0f)
                _stamina.CompleteCombatStaminaRecovery(uid, stamina);
        }
        else if (combat.Pending > stamina.StaminaDamage)
            SetPending(uid, combat, stamina.StaminaDamage);
        else
            Dirty(uid, combat);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<CombatStaminaComponent>();
        while (query.MoveNext(out var uid, out var combat))
        {
            if (combat.Pending > 0f && Simulates(uid))
                Advance(uid, combat);
        }
    }
}
