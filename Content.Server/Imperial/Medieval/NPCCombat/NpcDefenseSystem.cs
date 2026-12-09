using System.Numerics;
using Content.Server.NPC.Components;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Components;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Poise.CombatAim;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Interaction;
using Content.Shared.MeleeParry;
using Content.Shared.MeleeParry.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC;
using Content.Shared.NPC.Systems;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.NPCCombat;

internal enum NpcDefenseMove
{
    Block,
    Parry,
}

[RegisterComponent]
public sealed partial class NpcDefenseRuntimeComponent : Component
{
    internal readonly Dictionary<(EntityUid Weapon, uint Id, NpcDefenseMove Move), TimeSpan> Evaluated = new();
    internal float BlockBonus;
    internal float ParryBonus;
    internal TimeSpan LastPressure;
    internal TimeSpan? LastParryRoll;
    internal TimeSpan ProjectileStanceUntil;
    internal EntityUid? ProjectileSource;
}

public sealed class NpcDefenseSystem : EntitySystem
{
    [Dependency] private readonly MedievalBlockingSystem _block = default!;
    [Dependency] private readonly MeleeParrySystem _parry = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MedievalCombatAimSystem _aim = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    private readonly List<(EntityUid Weapon, uint Id, NpcDefenseMove Move)> _expired = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<NpcDefenseComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<NpcDefenseComponent, NpcDefensivePressureEvent>(OnPressure);
        SubscribeLocalEvent<NpcDefenseComponent, NpcProjectileThreatEvent>(OnProjectile);
        SubscribeLocalEvent<NpcMeleeThreatEvent>(OnThreat);
    }

    private void OnMapInit(EntityUid uid, NpcDefenseComponent npc, MapInitEvent args)
    {
        EnsureComp<NpcDefenseRuntimeComponent>(uid);
        if (npc.ParryChance == null)
            return;
        EnsureComp<MeleeParryAbleComponent>(uid);
        EnsureComp<MeleeParryStorageComponent>(uid);
        if (HasComp<MeleeWeaponComponent>(uid))
            EnsureComp<MeleeParryComponent>(uid);
    }

    private void OnThreat(ref NpcMeleeThreatEvent threat)
    {
        TryComp<MeleeWeaponComponent>(threat.Weapon, out var weapon);
        var canBlock = weapon?.Blockable ?? true;
        var canParry = weapon?.ParryAble ?? true;
        if (!canBlock && !canParry)
            return;

        var now = _timing.CurTime;
        var impact = threat.Strikes > now ? threat.Strikes : now;
        var untilImpact = impact - now;
        var parryKey = (threat.Weapon, threat.AttackId, NpcDefenseMove.Parry);
        var blockKey = (threat.Weapon, threat.AttackId, NpcDefenseMove.Block);
        foreach (var candidate in _lookup.GetEntitiesInRange<NpcDefenseComponent>(
                     Transform(threat.Attacker).Coordinates, threat.Range))
        {
            var defender = candidate.Owner;
            var npc = candidate.Comp;
            if (defender == threat.Attacker || !TryComp<NpcDefenseRuntimeComponent>(defender, out var state))
                continue;

            var parryDue = canParry && npc.ParryChance != null &&
                (npc.ParryAttackTypes?.Contains(threat.AttackType) ?? true) &&
                !HasRolled(state, parryKey, now) && untilImpact < _parry.GetNpcParryDuration(npc);
            var blockDue = canBlock && npc.BlockProfile != null && state.LastParryRoll != now &&
                (npc.BlockAttackTypes?.Contains(threat.AttackType) ?? true) &&
                !HasRolled(state, blockKey, now) && float.IsFinite(npc.BlockWindow) &&
                untilImpact < TimeSpan.FromSeconds(npc.BlockWindow);
            if (!parryDue && !blockDue)
                continue;
            if (!HasComp<ActiveNPCComponent>(defender) || !CanDefend(defender) ||
                _factions.IsEntityFriendly(defender, threat.Attacker))
                continue;
            if (_block.GetGuard(defender, now) is { Active: true } ||
                CompOrNull<MeleeParryStorageComponent>(defender)?.VisualEnds > now)
                continue;

            var xform = Transform(defender);
            if (xform.MapID != threat.Origin.MapId)
                continue;

            var delta = _transform.GetWorldPosition(xform) - threat.Origin.Position;
            var distanceSquared = delta.LengthSquared();
            if (distanceSquared > threat.Range * threat.Range || distanceSquared > 0.000001f &&
                Math.Abs(Angle.ShortestDistance(threat.Heading, delta.ToWorldAngle()).Degrees) > threat.ArcDegrees * 0.5f)
                continue;
            if (!_interaction.InRangeUnobstructed(threat.Attacker, defender, threat.Range))
                continue;

            var sincePressure = now - state.LastPressure;
            if (parryDue && npc.ParryChance is { } parryChance && !OwnAttackPending(defender) &&
                _parry.IsNpcParryReady(defender, threat.Origin))
            {
                // A parry roll reserves this tick even when the roll or activation fails.
                RecordRoll(state, parryKey, impact, now);
                state.LastParryRoll = now;
                if (!Roll(parryChance, state.ParryBonus, sincePressure,
                        npc.ParryChanceDecayDelayOverride, npc.ParryChanceDecayPerSecondOverride) ||
                    !_parry.TryStartNpcParry(defender, threat.Origin))
                    continue;

                state.ParryBonus = 0f;
            }
            else
            {
                if (!blockDue || CompOrNull<MedievalBlockStateComponent>(defender)?.NextActiveBlockTime > now)
                    continue;
                if (!_block.CaptureMeleeContact(defender, threat.Origin).Covers)
                    continue;

                RecordRoll(state, blockKey, impact, now);
                if (!Roll(npc.BlockChance, state.BlockBonus, sincePressure,
                        npc.BlockChanceDecayDelayOverride, npc.BlockChanceDecayPerSecondOverride) ||
                    !_block.TryStartNpcBlock(defender))
                    continue;

                state.BlockBonus = 0f;
            }

            _aim.AimNpcGuard(defender, threat.Origin);
        }
    }

    private static bool HasRolled(NpcDefenseRuntimeComponent state,
        (EntityUid Weapon, uint Id, NpcDefenseMove Move) key, TimeSpan now) =>
        state.Evaluated.TryGetValue(key, out var until) && now <= until;

    private void RecordRoll(NpcDefenseRuntimeComponent state,
        (EntityUid Weapon, uint Id, NpcDefenseMove Move) key, TimeSpan impact, TimeSpan now)
    {
        _expired.Clear();
        foreach (var (roll, until) in state.Evaluated)
        {
            if (now > until)
                _expired.Add(roll);
        }
        foreach (var roll in _expired)
            state.Evaluated.Remove(roll);

        state.Evaluated[key] = impact + TimeSpan.FromSeconds(1);
    }

    private bool OwnAttackPending(EntityUid uid) =>
        _melee.TryGetWeapon(uid, out var weapon, out _) &&
        TryComp<AdvancedLightAttackComponent>(weapon, out var attack) && attack.Attacker == uid &&
        attack.Phase is AdvancedLightAttackPhase.Preparing or AdvancedLightAttackPhase.Windup;

    private bool CanDefend(EntityUid uid) =>
        _mobState.IsAlive(uid) && _combat.IsInCombatMode(uid) &&
        _actionBlocker.CanInteract(uid, null) &&
        (!TryComp<StaminaComponent>(uid, out var stamina) || !stamina.Critical) &&
        (!TryComp<PoiseComponent>(uid, out var poise) || !poise.HasPoiseBreakPenalties);

    private bool Roll(ProtoId<NpcDefensiveChancePresetPrototype> id, float bonus, TimeSpan sincePressure,
        TimeSpan? delayOverride, float? rateOverride)
    {
        var chance = _prototypes.Index(id);
        var remainingBonus = GetDecayedBonus(chance, bonus, sincePressure, delayOverride, rateOverride);
        return _random.Prob(Math.Clamp(chance.BaseChance + remainingBonus, 0f, 1f));
    }

    private static float GetDecayedBonus(NpcDefensiveChancePresetPrototype chance, float bonus, TimeSpan sincePressure,
        TimeSpan? delayOverride, float? rateOverride)
    {
        var delay = Math.Max(0d, (delayOverride ?? chance.ChanceDecayDelay).TotalSeconds);
        var rate = Math.Max(0f, rateOverride ?? chance.ChanceDecayPerSecond);
        var decaySeconds = (float)Math.Max(0d, sincePressure.TotalSeconds - delay);
        return Math.Max(0f, bonus - decaySeconds * rate);
    }

    private void OnPressure(EntityUid uid, NpcDefenseComponent npc, ref NpcDefensivePressureEvent args)
    {
        if (!TryComp<NpcDefenseRuntimeComponent>(uid, out var state))
            return;
        var now = _timing.CurTime;
        var sincePressure = now - state.LastPressure;
        if (npc.BlockProfile != null)
            Increase(npc.BlockChance, ref state.BlockBonus, sincePressure,
                npc.BlockChanceDecayDelayOverride, npc.BlockChanceDecayPerSecondOverride);
        if (npc.ParryChance is { } parry)
            Increase(parry, ref state.ParryBonus, sincePressure,
                npc.ParryChanceDecayDelayOverride, npc.ParryChanceDecayPerSecondOverride);
        state.LastPressure = now;
    }

    private void Increase(ProtoId<NpcDefensiveChancePresetPrototype> id, ref float bonus, TimeSpan sincePressure,
        TimeSpan? delayOverride, float? rateOverride)
    {
        var chance = _prototypes.Index(id);
        var remainingBonus = GetDecayedBonus(chance, bonus, sincePressure, delayOverride, rateOverride);
        bonus = Math.Min(Math.Max(0f, chance.MaximumChance - chance.BaseChance),
            remainingBonus + chance.ChanceIncreasePerHit);
    }

    private void OnProjectile(EntityUid uid, NpcDefenseComponent npc, ref NpcProjectileThreatEvent args)
    {
        if (npc.StanceProfile == null || !TryComp<NpcDefenseRuntimeComponent>(uid, out var state) ||
            args.Shooter == uid || args.Shooter is { } shooter && _factions.IsEntityFriendly(uid, shooter))
            return;
        state.ProjectileStanceUntil = _timing.CurTime + npc.ProjectileStanceDuration;
        state.ProjectileSource = args.Shooter;
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<NpcDefenseComponent, NpcDefenseRuntimeComponent, ActiveNPCComponent>();
        while (query.MoveNext(out var uid, out var npc, out var state, out _))
        {
            if (_block.GetNpcStanceShield(uid, npc) is not { } shield)
                continue;
            var raised = _block.HasStance(uid);
            var range = raised ? npc.StanceExitRange : npc.StanceEnterRange;
            TransformComponent? targetTransform = null;
            EntityUid? target = TryComp<NPCMeleeCombatComponent>(uid, out var combat) &&
                TryComp(combat.Target, out targetTransform) ? combat.Target : null;
            var inRange = targetTransform != null &&
                Transform(uid).Coordinates.TryDistance(EntityManager, targetTransform.Coordinates, out var distance) &&
                distance <= range;
            if (CanDefend(uid) && (inRange || _timing.CurTime < state.ProjectileStanceUntil))
            {
                if (!raised)
                    _block.SetStance(uid, shield, true);
                var facingTarget = target ?? state.ProjectileSource;
                if (facingTarget is { } enemy && HasComp<TransformComponent>(enemy) && !OwnAttackPending(uid))
                    _aim.AimNpcGuard(uid, _transform.GetMapCoordinates(enemy));
            }
            else if (raised)
                _block.SetStance(uid, shield, false);
        }
    }
}
