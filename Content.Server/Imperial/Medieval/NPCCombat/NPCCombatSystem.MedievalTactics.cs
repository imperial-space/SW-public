using System.Numerics;
using Content.Server.Imperial.Medieval.NPCCombat;
using Content.Server.NPC.Components;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCCombatSystem
{
    [Dependency] private readonly IPrototypeManager _medievalPresets = default!;
    [Dependency] private readonly MedievalBlockingSystem _medievalBlock = default!;

    private bool IsMedievalManeuver(EntityUid uid, NPCSteeringComponent steering)
    {
        return TryComp<NpcTacticsComponent>(uid, out var tactics) &&
        tactics.ManeuverDestination is { } destination && destination.Equals(steering.Coordinates);
    }


    private bool PositionMedievalMelee(EntityUid uid, NPCMeleeCombatComponent combat, EntityUid weaponUid,
        MeleeWeaponComponent weapon, NPCSteeringComponent? steering, float distance, TimeSpan now, bool retreatOnly = false)
    {
        if (!TryComp<NpcTacticsComponent>(uid, out var tactics))
        {
            if (!retreatOnly)
                _steering.Register(uid, new EntityCoordinates(combat.Target, Vector2.Zero), steering);
            return false;
        }

        if (tactics.MovementTarget != combat.Target)
        {
            tactics.MovementTarget = combat.Target;
            tactics.ManeuverDestination = null;
            tactics.RetreatStart = null;
            tactics.ConsideredFlank = false;
        }

        var engagement = _medievalPresets.Index(tactics.Engagement);
        var maximum = weapon.Range * engagement.MaximumRangeMultiplier;
        var minimum = weapon.Range * engagement.MinimumRangeMultiplier;
        var target = Transform(combat.Target);
        var map = _transform.GetMapCoordinates(uid);
        var targetPosition = _transform.GetWorldPosition(target);
        var away = map.Position - targetPosition;
        if (away.LengthSquared() > 0.000001f)
            away = Vector2.Normalize(away);

        if (TryComp<AdvancedLightAttackComponent>(weaponUid, out var attack) &&
            attack.Attacker == uid && attack.Phase == AdvancedLightAttackPhase.Recovery &&
            tactics.LastRecovery != (weaponUid, attack.AttackId))
        {
            tactics.LastRecovery = (weaponUid, attack.AttackId);
            tactics.ConsideredFlank = false;
            tactics.ManeuverDestination = null;
            tactics.RetreatStart = null;
            var retreat = _medievalPresets.Index(tactics.Retreat);
            if ((retreatOnly || distance <= maximum) && away != Vector2.Zero && weapon.NextAttack > now &&
                _random.Prob(retreat.Chance))
            {
                var retreatDistance = tactics.RetreatDistanceOverride ?? _medievalPresets.Index(tactics.RetreatDistance).Distance;
                var maximumRetreatRange = maximum + retreatDistance;
                if (float.IsFinite(retreatDistance) && retreatDistance > 0f && distance < maximumRetreatRange)
                {
                    TryManeuver(targetPosition + away * maximumRetreatRange,
                        now + TimeSpan.FromTicks((long)((weapon.NextAttack - now).Ticks * retreat.RecoveryFraction)));
                    if (tactics.ManeuverDestination != null)
                        tactics.RetreatStart = (targetPosition, away, maximumRetreatRange);
                }
            }
        }

        if (tactics.FlankingDuration > TimeSpan.Zero && weapon.NextAttack <= now && !tactics.ConsideredFlank &&
            distance > maximum && distance <= weapon.Range * 2f)
        {
            tactics.ConsideredFlank = true;
            var flank = _medievalPresets.Index(tactics.Flanking);
            var chance = 0f;
            if (flank.Enabled)
            {
                chance = flank.Chance;
                var shieldBonus = tactics.ShieldFlankingChanceBonus;
                if (shieldBonus != 0f && _medievalBlock.HasStance(combat.Target))
                    chance += shieldBonus;
            }

            if (chance > 0f && _random.Prob(Math.Min(chance, 1f)))
            {
                var minimumAngle = Math.Clamp(tactics.FlankingMinimumAngle, 0f, 180f);
                var maximumAngle = Math.Clamp(tactics.FlankingMaximumAngle, minimumAngle, 180f);
                var side = _random.Prob(0.5f) ? 1f : -1f;
                var angle = side * _random.NextFloat(minimumAngle, maximumAngle);
                var heading = _transform.GetWorldRotation(target) + Angle.FromDegrees(angle);
                TryManeuver(targetPosition + heading.ToWorldVec() * maximum, now + tactics.FlankingDuration);
            }
        }

        if (tactics.ManeuverDestination is { } destination)
        {
            var stopped = steering is { Status: SteeringStatus.InRange or SteeringStatus.NoPath } &&
                steering.Coordinates.Equals(destination);
            var endRetreat = tactics.RetreatStart is { } retreat &&
                (distance >= retreat.MaximumDistance ||
                 !retreatOnly && Vector2.Dot(targetPosition - retreat.TargetPosition, retreat.Direction) < -0.2f);
            if (now < tactics.ManeuverEnds && !stopped && !endRetreat)
            {
                _steering.Register(uid, destination, steering).Range = 0.2f;
                return true;
            }
            tactics.ManeuverDestination = null;
            tactics.RetreatStart = null;
        }

        if (retreatOnly)
            return false;

        if (tactics.MaintainDistance && weapon.NextAttack > now && distance < minimum && away != Vector2.Zero)
        {
            var spacingEnds = now + TimeSpan.FromSeconds(0.5);
            TryManeuver(targetPosition + away * minimum, spacingEnds < weapon.NextAttack ? spacingEnds : weapon.NextAttack);
            if (tactics.ManeuverDestination is { } spacing)
            {
                _steering.Register(uid, spacing, steering).Range = 0.2f;
                return true;
            }
        }

        _steering.Register(uid, new EntityCoordinates(combat.Target, Vector2.Zero), steering).Range = maximum;
        return false;

        void TryManeuver(Vector2 position, TimeSpan ends)
        {
            var point = new MapCoordinates(position, map.MapId);
            if (!_interaction.InRangeUnobstructed(uid, point, weapon.Range * 4f))
                return;
            var grid = Transform(uid).GridUid;
            tactics.ManeuverDestination = grid is { } gridUid
                ? _transform.ToCoordinates(gridUid, point) : _transform.ToCoordinates(point);
            tactics.ManeuverEnds = ends;
        }
    }
}
