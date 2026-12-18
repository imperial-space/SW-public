using Content.Shared.CombatMode;
using Content.Shared.Imperial.Medieval.Poise.CombatStamina;
// worn equipment can resist incoming poise damage.
using Content.Shared.Inventory;
using Robust.Shared.Timing;
using Robust.Shared.Network;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Damage.Events;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Blocking;
using Robust.Shared.Map;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.ChargedAttack;
// normal mounted lance two-handed poise
using Content.Shared.Imperial.Medieval.Lances;
using Content.Shared.Wieldable.Components;
using Content.Shared.Explosion;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Rejuvenate;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Poise;

public sealed class PoiseSystem : EntitySystem
{
    [Dependency] private readonly MedievalBlockingSystem _medievalBlocking = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly CombatStaminaSystem _combatStamina = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly ISharedAdminLogManager _adminLogger = default!;
    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    private static readonly EntProtoId NpcStagger = "MedievalStatusEffectPoiseStagger";


    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PoiseComponent, BeforeStaminaDamageEvent>(OnBeforeStaminaDamage);
        SubscribeLocalEvent<PoiseComponent, MeleeAttackEvent>(OnMeleeAttack);
        SubscribeLocalEvent<PoiseComponent, DamageModifyEvent>(OnDamageModify);
        SubscribeLocalEvent<PoiseComponent, AttackedEvent>(OnAttacked);
        SubscribeLocalEvent<PoiseComponent, MeleeHitResolvedEvent>(OnMeleeHitResolved);
        SubscribeLocalEvent<PoiseComponent, GetExplosionResistanceEvent>(OnExplosionResistance);
        SubscribeLocalEvent<PoiseComponent, CombatModeCheck>(OnCombatModeChange);
        SubscribeLocalEvent<PoiseComponent, RejuvenateEvent>(OnRejuvenate);
    }

    private void OnRejuvenate(Entity<PoiseComponent> entity, ref RejuvenateEvent args)
    {
        var (uid, poise) = entity;
        poise.PoiseDamage = 0;
        poise.PoiseBroken = false;
        poise.PoiseBreakPenaltiesSuppressed = false;
        poise.PoiseBreakEnds = TimeSpan.Zero;
        poise.PoiseRecoveryBlockedUntil = TimeSpan.Zero;
        poise.PoiseRecoveryStarts = TimeSpan.Zero;
        poise.NextPoiseRecoveryTick = TimeSpan.Zero;

        _combatStamina.Clear(uid);
        RemComp<ActivePoiseComponent>(uid);
        Dirty(uid, poise);
    }

    private void OnAttacked(EntityUid uid, PoiseComponent component, AttackedEvent args)
    {
        // Capture the original grip and charge; apply poise when this hit finishes.
        args.PoiseDamageOverride ??= GetMeleePoiseDamage(args.Used);
    }

    private void OnMeleeHitResolved(EntityUid uid, PoiseComponent component, ref MeleeHitResolvedEvent args)
    {
        var attack = args.Attack;
        var oldPoiseDamage = component.PoiseDamage;
        if (attack.PoiseDamageOverride is > 0 and var poiseDamage)
        {
            var scaled = (int)Math.Min((long)poiseDamage * args.PoiseDamageMultiplier, int.MaxValue);
            TakePoiseDamage(uid, scaled, source: attack.User, with: attack.Used == attack.User ? null : attack.Used);
        }

        if (_net.IsServer && HasComp<NpcDefenseComponent>(uid) &&
            (args.DealtHealthDamage || component.PoiseDamage > oldPoiseDamage) &&
            _medievalBlocking.GetBlockAgainst(uid, attack.User) == null)
        {
            var pressure = new NpcDefensivePressureEvent();
            RaiseLocalEvent(uid, ref pressure);
        }
    }

    /// <summary>Capture charge/grip-dependent poise at contact, before hit confirmation.</summary>
    public int GetMeleePoiseDamage(EntityUid weapon)
    {
        if (!TryComp<PoiseDamageComponent>(weapon, out var poise))
            return 0;
        if (poise.PoiseDamage <= 0)
            return 0;

        var damage = poise.PoiseDamage;
        // the normal lance gains eight poise when wielded in two hands.
        if (TryComp<LanceMeleeComponent>(weapon, out var lance) &&
            TryComp<WieldableComponent>(weapon, out var wieldable) && wieldable.Wielded)
            damage += lance.TwoHandedPoiseBonus;

        if (TryComp<ChargedAttackComponent>(weapon, out var charged) && charged.CurrentAttacking)
            damage = ScaleMeleePoiseDamage(damage, poise.HeavyPoiseMultiplier, charged.PoiseChargeRatio);

        return damage;
    }

    public static int ScaleMeleePoiseDamage(int damage, float heavyMultiplier, float chargeFraction)
    {
        var multiplier = 1f + (heavyMultiplier - 1f) * chargeFraction;
        return (int)MathF.Round(damage * multiplier, MidpointRounding.AwayFromZero);
    }

    public static int GetEffectivePoiseThreshold(PoiseComponent component)
    {
        // NPC capacity is set per prototype, independently of player armor bonuses.
        if (component.Npc)
            return component.PoiseThreshold;
        return component.PoiseThreshold + component.ArmorPoiseIncrease;
    }

    private bool CanUsePoise(EntityUid uid, PoiseComponent component)
    {
        // NPC poise is authoritative on the server and works outside combat mode.
        if (component.Npc)
            return _net.IsServer && component.PoiseThreshold > 0;

        return TryComp<CombatModeComponent>(uid, out var combatMode) && combatMode.IsInCombatMode;
    }

    /// <summary>Skill expenditure uses actual poise units, and cannot break the user's poise.</summary>
    public bool CanSpendPoise(EntityUid uid, int amount, PoiseComponent? component = null)
    {
        if (amount < 0 || !Resolve(uid, ref component, false) || !CanUsePoise(uid, component) || component.PoiseBroken)
            return false;
        return (long)component.PoiseDamage + amount < GetEffectivePoiseThreshold(component);
    }

    public bool TrySpendPoise(EntityUid uid, int amount, PoiseComponent? component = null)
    {
        if (!Resolve(uid, ref component, false) || !CanSpendPoise(uid, amount, component))
            return false;
        if (amount > 0)
            ApplyPoiseDamage(uid, amount, component, log: false);
        return true;
    }

    /// <summary>A short-lived reservation for one synchronous combat-skill payment.</summary>
    internal readonly record struct SkillPoiseReservation(
        EntityUid Owner,
        PoiseComponent Component,
        int DamageBefore,
        int DamageAfter,
        int Cost);

    internal bool TryReserveSkillPoise(
        EntityUid uid,
        int amount,
        out SkillPoiseReservation reservation)
    {
        reservation = default;
        if (amount <= 0 || !TryComp<PoiseComponent>(uid, out var poise) ||
            !CanSpendPoise(uid, amount, poise))
        {
            return false;
        }

        var after = (long)poise.PoiseDamage + amount;
        if (after <= poise.PoiseDamage || after >= GetEffectivePoiseThreshold(poise) || after > int.MaxValue)
            return false;

        reservation = new SkillPoiseReservation(uid, poise, poise.PoiseDamage, (int)after, amount);
        return true;
    }

    internal bool IsSkillPoiseReservationCurrent(in SkillPoiseReservation reservation)
    {
        return TryComp<PoiseComponent>(reservation.Owner, out var current) &&
               ReferenceEquals(current, reservation.Component) &&
               current.PoiseDamage == reservation.DamageBefore &&
               CanSpendPoise(reservation.Owner, reservation.Cost, current) &&
               reservation.DamageAfter < GetEffectivePoiseThreshold(current);
    }

    /// <summary>Writes only the resource balance; side effects are deferred until all resources commit.</summary>
    internal void CommitSkillPoise(in SkillPoiseReservation reservation)
    {
        reservation.Component.PoiseDamage = reservation.DamageAfter;
    }

    internal void FinishSkillPoise(in SkillPoiseReservation reservation)
    {
        EnsureComp<ActivePoiseComponent>(reservation.Owner);
        DelayPoiseRecovery(reservation.Owner, reservation.Component.PoiseRecoveryDelay, reservation.Component);
        Dirty(reservation.Owner, reservation.Component);
    }

    public void TakePoiseDamage(
    EntityUid uid,
    int amount,
    PoiseComponent? component = null,
    EntityUid? source = null,
    EntityUid? with = null,
    bool log = true,
        MapCoordinates? blockOrigin = null)
    {
        if (!Resolve(uid, ref component))
            return;

        if (!CanUsePoise(uid, component))
            return;

        if (amount <= 0)
            return;

        if (component.PoiseBroken)
            return;

        // Guard Power intercepts the raw incoming poise before armor.
        var block = blockOrigin is { } position
            ? _medievalBlocking.GetBlockAgainst(uid, position)
            : _medievalBlocking.GetBlockAgainst(uid, source);
        var penalty = 0f;
        var absorbed = block is { } guard && _medievalBlocking.TryAbsorbGuardPoise(uid, guard, amount, out penalty);
        // A successful absorption returns zero unless this hit broke the guard.
        // The one-time penalty gets armor protection but never the new debuff multiplier.
        if (absorbed && penalty <= 0f)
            return;

        var raw = absorbed ? penalty : amount;
        var coefficient = absorbed ? 1f : (block?.PoiseCoefficient ?? 1f) *
            _medievalBlocking.GetOffBalancePoiseMultiplier(uid, source);
        var resistedAmount = MathF.Round(raw * GetPoiseDamageCoefficient(uid) * coefficient,
            MidpointRounding.AwayFromZero);
        if (!float.IsFinite(resistedAmount) || resistedAmount <= 0f)
            return;

        amount = (int)Math.Min((double)resistedAmount, int.MaxValue);
        // ordinary hits use resistance; combat-exit damage enters below it.
        ApplyPoiseDamage(uid, amount, component, source, with, log, allowBreak: !absorbed);
    }

    private void ApplyPoiseDamage(
        EntityUid uid,
        int amount,
        PoiseComponent component,
        EntityUid? source = null,
        EntityUid? with = null,
        bool log = true,
        bool allowBreak = true)
    {
        var oldDamage = component.PoiseDamage;
        var threshold = GetEffectivePoiseThreshold(component);
        if (!allowBreak)
        {
            // Never lower existing damage (e.g. a changed armor threshold).
            amount = (int)Math.Min(amount, Math.Max(0L, (long)threshold - 1 - oldDamage));
            if (amount <= 0)
                return;
        }

        component.PoiseDamage = (int)Math.Clamp((long)component.PoiseDamage + amount, 0, threshold);

        var actualDamage = component.PoiseDamage - oldDamage;

        EnsureComp<ActivePoiseComponent>(uid);

        // every poise hit restarts the target's recovery delay.
        DelayPoiseRecovery(uid, component.PoiseRecoveryDelay, component);

        if (log && actualDamage > 0)
        {
            if (source != null)
            {
                _adminLogger.Add(
                LogType.Poise,
                $"{ToPrettyString(source.Value):user} caused {actualDamage} poise damage to {ToPrettyString(uid):target}" +
                $"{(with != null ? $" using {ToPrettyString(with.Value):using}" : "")}" + $" ({component.PoiseDamage}/{GetEffectivePoiseThreshold(component)})");
            }
            else
            {
                _adminLogger.Add(LogType.Poise,
                $"{ToPrettyString(uid):target} took {actualDamage} poise damage");
            }
        }

        if (component.PoiseDamage >= GetEffectivePoiseThreshold(component))
        {
            BreakPoise(uid, component);
            return;
        }

        Dirty(uid, component);
    }

    public void OnCombatModeChange(EntityUid uid, PoiseComponent component, ref CombatModeCheck args)
    {
        if (args.OldValue && !args.NewValue)
            OnCombatModeExited(uid, component);
    }

    public void OnCombatModeExited(EntityUid uid, PoiseComponent component)
    {
        if (component.Npc)
            return;

        if (component.PoiseDamage <= 0 || component.PoiseBroken)
            return;

        _combatStamina.Clear(uid);

        component.PoiseRecoveryBlockedUntil = _timing.CurTime + TimeSpan.FromSeconds(30);

        if (!component.PoiseBroken)
            ApplyPoiseDamage(uid, 30, component);

        if (component.PoiseBroken && component.PoiseBreakEnds < component.PoiseRecoveryBlockedUntil)
            component.PoiseBreakEnds = component.PoiseRecoveryBlockedUntil;

        EnsureComp<ActivePoiseComponent>(uid);
        Dirty(uid, component);
    }

    private TimeSpan GetRecoveryTime(EntityUid uid, PoiseComponent component, TimeSpan duration)
    {
        if (component.Npc || !TryComp<InventoryComponent>(uid, out var inventory))
            return duration;

        // Only a worn torso qualifies, using its own capacity rather than the whole set.
        var slots = _inventory.GetSlotEnumerator((uid, inventory), SlotFlags.OUTERCLOTHING);
        while (slots.NextItem(out var item))
        {
            if (TryComp<PoiseArmorComponent>(item, out var armor) &&
                armor.ProvidesArmorBonuses && armor.GetPoiseIncrease() < 9f)
                return duration / 1.5;
        }

        return duration;
    }

    // query current equipment so equipping/removing the item works during prediction.
    private float GetPoiseDamageCoefficient(EntityUid uid)
    {
        var coefficient = 1f;

        if (TryComp<PoiseArmorComponent>(uid, out var innate))
            coefficient *= Math.Clamp(innate.DamageCoefficient, 0f, 1f);

        if (!TryComp<InventoryComponent>(uid, out var inventory))
            return coefficient;

        var slots = _inventory.GetSlotEnumerator((uid, inventory), SlotFlags.WITHOUT_POCKET);
        while (slots.NextItem(out var item))
        {
            if (TryComp<PoiseArmorComponent>(item, out var resistance))
                coefficient *= Math.Clamp(resistance.DamageCoefficient, 0f, 1f);
        }

        return coefficient;
    }

    private void OnMeleeAttack(EntityUid uid, PoiseComponent component, ref MeleeAttackEvent args)
    {
        // NPC recovery depends on incoming hits, not their own attacks.
        if (component.Npc)
            return;
        if (component.PoiseBroken)
            return;

        if (component.PoiseDamage <= 0)
            return;

        if (!TryComp<PoiseDamageComponent>(args.Weapon, out var weaponPoise))
            return;

        DelayPoiseRecovery(uid, weaponPoise.PoiseRecoveryDelayAfterAttack, component);
    }

    public void DelayPoiseRecovery(EntityUid uid, TimeSpan delay, PoiseComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return;

        if (component.Npc && !_net.IsServer)
            return;

        if (component.PoiseBroken)
            return;

        // ordinary delay is armor-sensitive; the exit lock is separate.
        var recoveryStarts = _timing.CurTime + GetRecoveryTime(uid, component, delay);

        if (component.PoiseRecoveryStarts < recoveryStarts)
        {
            component.PoiseRecoveryStarts = recoveryStarts;
            component.NextPoiseRecoveryTick = recoveryStarts;
            Dirty(uid, component);
        }
    }

    public void BreakPoise(EntityUid uid, PoiseComponent component)
    {
        if (component.Npc && (!_net.IsServer || component.PoiseThreshold <= 0))
            return;
        TryComp<NpcSurvivalComponent>(uid, out var survival);
        if (component.PoiseBroken)
            return;

        component.PoiseBreakPenaltiesSuppressed = survival?.PoiseBreakImmune == true;
        if (!component.PoiseBreakPenaltiesSuppressed)
            _combatStamina.OnPoiseBroken(uid);

        component.PoiseBroken = true;
        // halve break and recovery timers for qualifying torsos.
        component.PoiseRecoveryStarts = _timing.CurTime + GetRecoveryTime(uid, component, component.PoiseRecoveryDelay);
        component.NextPoiseRecoveryTick = component.PoiseRecoveryStarts;
        component.PoiseBreakEnds = _timing.CurTime + GetRecoveryTime(uid, component, component.PoiseBreakDuration);
        // A later hit can break poise during an existing combat-exit lock.
        if (component.PoiseBreakEnds < component.PoiseRecoveryBlockedUntil)
            component.PoiseBreakEnds = component.PoiseRecoveryBlockedUntil;

        // Use the stamina-critical knockdown with the NPC's own stagger timer.
        if (component.Npc && survival?.StaggerImmune != true &&
            _stun.TryUpdateParalyzeDuration(uid, component.PoiseBreakDuration, NpcStagger))
            _stun.TrySeeingStars(uid);

        EnsureComp<ActivePoiseComponent>(uid);

        _adminLogger.Add(
        LogType.Poise,
        LogImpact.Medium,
        $"{ToPrettyString(uid):target} had their poise broken");

        Dirty(uid, component);
    }

    private void OnDamageModify(EntityUid uid, PoiseComponent component, ref DamageModifyEvent args)
    {
        // broken vulnerability persists until recovery, including outside combat.
        // NPC state remains authoritative on the server.
        if (component.Npc && (!_net.IsServer || HasComp<NpcSurvivalComponent>(uid)))
            return;

        float multiplier;

        if (component.HasPoiseBreakPenalties)
        {
            multiplier = component.BrokenHealthDamageMultiplier;
            if (multiplier == 1f)
                return;
        }
        else
        {
            if (!CanUsePoise(uid, component))
                return;

            float resistance;

            // NPC health protection is flat; player protection follows the existing armor rules.
            if (component.Npc)
            {
                resistance = component.HealthDamageReduction;
            }
            else if (component.HasPoiseArmor)
            {
                var cap = component.HealthDamageReductionCap;

                resistance = Math.Clamp(component.HealthDamageReduction * component.PoiseMultiplier, 0f, cap);
            }
            else
            {
                resistance = component.UnarmoredHealthDamageReduction;
            }

            if (resistance <= 0f)
                return;

            multiplier = 1f - resistance;
        }

        var modifiedDamage = new DamageSpecifier(args.Damage);

        foreach (var (type, value) in args.Damage.DamageDict)
        {
            if (value <= FixedPoint2.Zero)
                continue;

            modifiedDamage.DamageDict[type] = FixedPoint2.New(value.Float() * multiplier);
        }

        args.Damage = modifiedDamage;
    }

    private void OnBeforeStaminaDamage(EntityUid uid, PoiseComponent component, ref BeforeStaminaDamageEvent args)
    {

        if (!CanUsePoise(uid, component))
            return;

        if (component.HasPoiseBreakPenalties)
            return;

        if (args.With is not { } weapon)
            return;

        if (!HasComp<PoiseDamageComponent>(weapon))
            return;

        args.Cancelled = true;
    }

    // explosion damage bypasses DamageModifyEvent, so protect it separately.
    private void OnExplosionResistance(EntityUid uid, PoiseComponent component, ref GetExplosionResistanceEvent args)
    {
        if (!component.Npc || !CanUsePoise(uid, component) || component.HasPoiseBreakPenalties ||
            HasComp<NpcSurvivalComponent>(uid))
            return;

        args.DamageCoefficient *= 1f - component.ExplosionDamageReduction;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_net.IsServer)
            return;

        var poiseQuery = GetEntityQuery<PoiseComponent>();
        var query = EntityQueryEnumerator<ActivePoiseComponent>();

        while (query.MoveNext(out var uid, out _))
        {
            if (!poiseQuery.TryGetComponent(uid, out var component))
            {
                RemComp<ActivePoiseComponent>(uid);
                continue;
            }
            if (component.PoiseBroken)
            {
                // returning from a break also restores poise, so honor the lock.
                if (_timing.CurTime >= component.PoiseBreakEnds &&
                    _timing.CurTime >= component.PoiseRecoveryBlockedUntil)
                    ReturnPoise(uid, component);

                continue;
            }

            if (component.PoiseDamage <= 0)
            {
                RemComp<ActivePoiseComponent>(uid);
                continue;
            }
            // never shorten this deadline with armor or combat toggles.
            if (_timing.CurTime < component.PoiseRecoveryBlockedUntil)
                continue;
            if (_timing.CurTime < component.PoiseRecoveryStarts)
                continue;

            if (_timing.CurTime < component.NextPoiseRecoveryTick)
                continue;
            component.PoiseDamage = Math.Max(0, component.PoiseDamage - component.PoiseRecoveryPerTick);

            // low-poise torsos recover twice as often.
            component.NextPoiseRecoveryTick = _timing.CurTime + GetRecoveryTime(uid, component, component.PoiseRecoveryInterval);

            Dirty(uid, component);
        }
    }

    private void ReturnPoise(EntityUid uid, PoiseComponent component)
    {
        var recoverStamina = component.HasPoiseBreakPenalties;
        component.PoiseBroken = false;
        component.PoiseBreakPenaltiesSuppressed = false;

        // eligible NPCs recover fully as soon as their stagger ends.
        if (component.Npc)
        {
            component.PoiseDamage = 0;
            _status.TryRemoveStatusEffect(uid, NpcStagger);
        }
        else
        {
            component.PoiseDamage = (int)
                Math.Round(GetEffectivePoiseThreshold(component) * (1f - component.PoiseBreakRecoveryFraction));
        }

        component.PoiseRecoveryStarts = _timing.CurTime + GetRecoveryTime(uid, component, component.PoiseRecoveryDelay);

        component.NextPoiseRecoveryTick = component.PoiseRecoveryStarts;

        if (recoverStamina)
            _combatStamina.OnPoiseRecovered(uid);

        Dirty(uid, component);
    }

    public int GetPoiseDamage(EntityUid uid, PoiseComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return 0;

        return component.PoiseDamage;
    }

}
