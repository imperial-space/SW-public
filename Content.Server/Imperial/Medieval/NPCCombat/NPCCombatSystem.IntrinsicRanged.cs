using System.Numerics;
using Content.Server.Imperial.Medieval.NPCCombat;
using Content.Server.NPC.Components;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCCombatSystem
{
    [Dependency] private readonly NPCUtilitySystem _rangedUtility = default!;
    [Dependency] private readonly MobStateSystem _rangedMobState = default!;

    public bool WantsIntrinsicRangedAttack(EntityUid owner, EntityUid target)
    {
        if (!TryComp<NpcRangedAttackComponent>(owner, out var ranged))
            return true;

        var readiness = _advancedAttack.GetNpcRangedReadiness((owner, ranged));
        if (readiness == NpcRangedReadiness.Unavailable)
            return false;

        if (!_melee.TryGetWeapon(owner, out _, out var melee))
            return true;

        var distance = (_transform.GetWorldPosition(owner) - _transform.GetWorldPosition(target)).Length();
        if (distance < ranged.Ai.MinimumShootDistance && distance <= melee.Range)
            return false;

        if (readiness == NpcRangedReadiness.Depleted && distance <= melee.Range)
            return false;

        if (readiness != NpcRangedReadiness.Ready)
            return ranged.Ai.Priority == NpcAttackPriority.Ranged;

        return RollRangedPreference(owner, target, ranged.Ai);
    }

    private bool RollRangedPreference(EntityUid owner, EntityUid target, NpcRangedAiSettings settings)
    {
        if (settings.Priority == NpcAttackPriority.Ranged)
            return true;

        if (HasComp<ActorComponent>(target) &&
            _rangedUtility.CountOtherNpcsTargetingPlayer(owner, target) >= settings.SaturationThreshold)
            return true;

        return _random.Prob(settings.RangedAttackChance);
    }

    private bool IsIntrinsicHybridCombat(EntityUid uid)
        => CompOrNull<NPCRangedCombatComponent>(uid)?.IntrinsicHybrid == true;

    internal void SetIntrinsicHybridTarget(EntityUid uid, NPCRangedCombatComponent combat, EntityUid target)
    {
        if (combat.Target == target || _advancedAttack.IsRangedWindingUp(uid))
            return;
        if (TryComp<NPCMeleeCombatComponent>(uid, out var melee) && HasCommittedMeleeAttack(uid, melee))
            return;

        combat.Target = target;
        combat.Status = CombatStatus.Normal;
        combat.LOSAccumulator = 0f;
        combat.IntrinsicRangedChoice = null;
    }

    private void UpdateIntrinsicHybrid(EntityUid uid, NPCRangedCombatComponent combat, TransformComponent transform,
        NpcRangedAttackComponent attack, float frameTime)
    {
        if (HasComp<ActorComponent>(uid))
            return;

        if (!_combat.IsInCombatMode(uid) || !TryGetRangedTarget(uid, combat.Target, out var target))
        {
            combat.Status = CombatStatus.TargetUnreachable;
            return;
        }

        var now = _timing.CurTime;
        var distance = Vector2.Distance(_transform.GetWorldPosition(transform), _transform.GetWorldPosition(target));
        var inMeleeRange = _melee.TryGetWeapon(uid, out var weaponUid, out var weapon) && distance <= weapon.Range;
        if (TryComp<NPCMeleeCombatComponent>(uid, out var melee) && weapon != null)
        {
            if (HasCommittedMeleeAttack(uid, melee))
            {
                combat.IntrinsicRangedChoice = null;
                Attack(uid, melee, now, physicsQuery: _physicsQuery, xformQuery: _xformQuery);
                return;
            }

            if (weapon.NextAttack > now)
            {
                melee.Target = combat.Target;
                _steeringQuery.TryGetComponent(uid, out var steering);
                if (PositionMedievalMelee(uid, melee, weaponUid, weapon, steering, distance, now, retreatOnly: true))
                    return;

                if (inMeleeRange)
                {
                    _steering.Unregister(uid);
                    return;
                }
            }
        }

        if (combat.IntrinsicShotCompleted)
        {
            combat.IntrinsicShotCompleted = false;
            combat.IntrinsicRangedChoice = null;
        }

        if (_advancedAttack.IsRangedWindingUp(uid))
        {
            if (distance >= attack.Ai.MinimumShootDistance && distance <= attack.Ai.MaximumShootDistance)
            {
                UpdateIntrinsicRanged(uid, combat, transform, attack, frameTime);
                return;
            }

            _advancedAttack.CancelRangedWindup(uid);
            combat.LOSAccumulator = 0f;
        }

        if (weapon != null && ChooseHybridMelee((uid, attack), combat, distance, inMeleeRange, melee != null))
        {
            melee ??= AddComp<NPCMeleeCombatComponent>(uid);
            melee.Target = combat.Target;
            Attack(uid, melee, now, physicsQuery: _physicsQuery, xformQuery: _xformQuery);
            if (melee.Status == CombatStatus.TargetUnreachable)
                combat.Status = melee.Status;
            return;
        }

        if (melee != null)
        {
            RemComp(uid, melee);
            combat.LOSAccumulator = 0f;
            combat.IntrinsicRangedChoice = true;
        }

        UpdateIntrinsicRanged(uid, combat, transform, attack, frameTime);
    }

    private bool ChooseHybridMelee(Entity<NpcRangedAttackComponent> npc, NPCRangedCombatComponent combat,
        float distance, bool inMeleeRange, bool alreadyMelee)
    {
        var settings = npc.Comp.Ai;
        var prefersRanged = settings.Priority == NpcAttackPriority.Ranged;
        var belowShootingRange = distance < settings.MinimumShootDistance;
        var inShootingRange = !belowShootingRange && distance <= settings.MaximumShootDistance;
        var shotReady = inShootingRange && _advancedAttack.GetNpcRangedReadiness(npc) == NpcRangedReadiness.Ready;

        // A ranged specialist returns to firing distance after a melee pursuit, even while reloading.
        if (prefersRanged && inShootingRange && (!inMeleeRange || shotReady))
            return false;

        if (alreadyMelee && !inMeleeRange && combat.IntrinsicRangedChoice == false)
            return true;

        if (!alreadyMelee && belowShootingRange &&
            TryComp<NPCSteeringComponent>(npc, out var steering) && steering.Status == SteeringStatus.NoPath)
        {
            // Discard the failed backoff route before pursuing the target in melee.
            _steering.Unregister(npc, steering);
            combat.IntrinsicRangedChoice = false;
            return true;
        }

        if (!shotReady)
            return !prefersRanged || inMeleeRange;

        combat.IntrinsicRangedChoice ??= RollRangedPreference(npc, combat.Target, settings);
        return !combat.IntrinsicRangedChoice.Value;
    }

    private void UpdateIntrinsicRanged(EntityUid uid, NPCRangedCombatComponent combat, TransformComponent transform,
        NpcRangedAttackComponent attack, float frameTime)
    {
        if (HasComp<ActorComponent>(uid) || combat.IntrinsicShotCompleted)
            return;

        var windingUp = _advancedAttack.IsRangedWindingUp(uid);
        var target = windingUp ? attack.AimTarget : combat.Target;
        if (target is not { } current || !TryGetRangedTarget(uid, current, out var targetTransform))
        {
            combat.Status = CombatStatus.TargetUnreachable;
            _advancedAttack.CancelRangedWindup(uid);
            return;
        }

        combat.Status = CombatStatus.Normal;
        if (windingUp)
        {
            var heading = _advancedAttack.GetNpcRangedAim((uid, attack), (current, targetTransform));
            _rotate.TryRotateTo(uid, heading, frameTime, combat.AccuracyThreshold,
                combat.RotationSpeed?.Theta ?? double.MaxValue, transform);
            return;
        }

        var from = _transform.GetWorldPosition(transform);
        var destination = _transform.GetWorldPosition(targetTransform);
        var distance = Vector2.Distance(from, destination);
        combat.LOSAccumulator -= frameTime;
        var updatePosition = combat.LOSAccumulator <= 0f;
        if (updatePosition)
        {
            combat.LOSAccumulator = UnoccludedCooldown;
            combat.TargetInLOS = distance <= attack.Ai.MaximumShootDistance && HasRangedSight(uid, current, distance, combat);
        }
        var canReach = distance <= attack.Ai.MaximumShootDistance && combat.TargetInLOS;

        if (distance < attack.Ai.MinimumShootDistance && _melee.TryGetWeapon(uid, out _, out var melee) &&
            distance <= melee.Range)
        {
            combat.Status = CombatStatus.TargetUnreachable;
            return;
        }

        if (updatePosition)
            MaintainRangedDistance(uid, current, from, destination, distance, canReach, attack.Ai);
        if (!Enabled || !canReach || distance < attack.Ai.MinimumShootDistance)
            return;

        var aim = _advancedAttack.GetNpcRangedAim((uid, attack), (current, targetTransform));
        if (!_rotate.TryRotateTo(uid, aim, frameTime, combat.AccuracyThreshold,
                combat.RotationSpeed?.Theta ?? double.MaxValue, transform))
            return;

        var point = new MapCoordinates(attack.UsesTravellingProjectile ? from + aim.ToWorldVec() : destination, transform.MapID);
        var coordinates = _transform.ToCoordinates(uid, point);
        if (!_advancedAttack.TryStartNpcRangedShot(uid, coordinates, _timing.CurTick, current))
            return;

        if (attack.WindupMovementMultiplier <= 0f)
            _steering.Unregister(uid);
    }

    private void MaintainRangedDistance(EntityUid uid, EntityUid target, Vector2 from, Vector2 destination, float distance,
        bool hasSight, NpcRangedAiSettings settings)
    {
        const float tolerance = 0.5f;
        var belowShootingRange = distance < settings.MinimumShootDistance;
        if (!belowShootingRange && (!hasSight || distance > settings.MaintainDistance + tolerance))
        {
            _steering.Register(uid, new EntityCoordinates(target, Vector2.Zero)).Range =
                hasSight ? settings.MaintainDistance : settings.MinimumShootDistance;
        }
        else if (!belowShootingRange && distance >= settings.MaintainDistance - tolerance)
        {
            _steering.Unregister(uid);
        }
        else
        {
            // A short backoff puts the NPC into firing range even when there isn't room to reach its preferred distance.
            var backoffDistance = belowShootingRange
                ? Math.Min(settings.MinimumShootDistance + tolerance, settings.MaximumShootDistance)
                : settings.MaintainDistance;
            var away = distance > 0.001f ? (from - destination) / distance : -Vector2.UnitX;
            var xform = Transform(uid);
            var point = new MapCoordinates(destination + away * backoffDistance, xform.MapID);
            var coordinates = _transform.ToCoordinates(xform.GridUid ?? xform.MapUid!.Value, point);
            _steering.Register(uid, coordinates).Range = belowShootingRange
                ? Math.Max(backoffDistance - settings.MinimumShootDistance, 0f) * 0.5f
                : tolerance;
        }
    }

    private void OnIntrinsicRangedRelease(Entity<NPCRangedCombatComponent> combat, ref NpcRangedReleaseEvent args)
    {
        if (!TryComp<NpcRangedAttackComponent>(combat, out var attack) || HasComp<ActorComponent>(combat))
            return;

        if (!Enabled || args.Target is not { } target || !TryGetRangedTarget(combat, target, out var targetTransform))
        {
            args.Cancelled = true;
            return;
        }

        var distance = (_transform.GetWorldPosition(combat.Owner) - _transform.GetWorldPosition(targetTransform)).Length();
        args.Cancelled = distance < attack.Ai.MinimumShootDistance || distance > attack.Ai.MaximumShootDistance ||
            !HasRangedSight(combat, target, distance, combat.Comp);
        if (!args.Cancelled)
            args.Aim = _advancedAttack.GetNpcRangedAim((combat.Owner, attack), (target, targetTransform));
    }

    private void OnIntrinsicRangedFinished(Entity<NPCRangedCombatComponent> combat, ref RangedWindupFinishedEvent args)
    {
        if (args.Released)
            combat.Comp.IntrinsicShotCompleted = true;
    }

    private bool TryGetRangedTarget(EntityUid uid, EntityUid target, out TransformComponent transform)
        => _xformQuery.TryGetComponent(target, out transform!) && transform.MapID == Transform(uid).MapID &&
           !_rangedMobState.IsIncapacitated(target);

    private bool HasRangedSight(EntityUid uid, EntityUid target, float distance, NPCRangedCombatComponent combat)
    {
        var mask = combat.UseOpaqueForLOSChecks ? CollisionGroup.Opaque : CollisionGroup.Impassable | CollisionGroup.InteractImpassable;
        return _interaction.InRangeUnobstructed(uid, target, distance + 0.1f, mask);
    }

}
