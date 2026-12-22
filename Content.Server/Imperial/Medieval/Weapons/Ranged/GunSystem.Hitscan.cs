using System.Linq;
using System.Numerics;
using Content.Shared.Damage.Components;
using Content.Shared.Imperial.Medieval.Boss;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Reflect;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Server.Weapons.Ranged.Systems;

public sealed partial class GunSystem
{
    [Dependency] private readonly SharedContainerSystem _container = default!;

    private (EntityUid? Hit, EntityUid LastUser, MapCoordinates? ReflectionOrigin) TraceGunHitscan(EntityUid gunUid, GunComponent gun, EntityUid? user,
        EntityCoordinates fromCoordinates, MapCoordinates fromMap, Vector2 mapDirection, HitscanPrototype hitscan)
    {
        var shooter = user ?? gunUid;
        var distance = mapDirection.Length();
        if (distance is not (> 0f and <= float.MaxValue))
            return (null, shooter, null);

        var direction = mapDirection / distance;
        var dealsDamage = hitscan.Damage?.AnyPositive() == true || hitscan.StaminaDamage > 0;
        var segments = TraceHitscan(fromMap, direction, shooter, gunUid, user, gun.Target, hitscan, dealsDamage);
        var fromEffect = fromCoordinates;
        foreach (var segment in segments)
        {
            FireEffects(fromEffect, segment.Distance, segment.Direction.ToAngle(), hitscan);
            if (segment.Reflected && segment.Hit is { } reflector && !TerminatingOrDeleted(reflector))
                fromEffect = Transform(reflector).Coordinates;
        }

        var last = segments[^1];
        return (last.Reflected ? null : last.Hit, last.Ignored, segments.Count > 1 ? last.Origin : null);
    }

    internal List<HitscanSegment> TraceHitscan(MapCoordinates origin, Vector2 direction, EntityUid ignored,
        EntityUid weapon, EntityUid? shooter, EntityUid? intendedTarget, HitscanPrototype hitscan, bool dealsDamage)
    {
        var segments = new List<HitscanSegment>(3);
        var arena = EntityManager.System<SharedBossArenaRulesSystem>();
        using var scope = arena.WithSource(shooter ?? weapon, BossArenaDamageKind.Projectiles);
        var arenaSource = dealsDamage ? arena.ResolveSource(shooter ?? weapon, BossArenaDamageKind.Projectiles) : null;
        for (var i = 0; i < 3; i++)
        {
            var ray = new CollisionRay(origin.Position, direction, hitscan.CollisionMask);
            var hits = Physics.IntersectRay(origin.MapId, ray, hitscan.MaxLength, ignored, false).ToList();
            if (arenaSource is { Arena: not null } source)
            {
                hits.RemoveAll(hit => arena.IsArena(hit.HitEntity) &&
                    (HasComp<BossArenaCenterBlockerComponent>(hit.HitEntity) || arena.BlocksFriendlyEffect(hit.HitEntity, source)));
            }

            if (!_container.IsEntityOrParentInContainer(ignored))
            {
                hits.RemoveAll(hit => hit.HitEntity != intendedTarget &&
                    CompOrNull<RequireProjectileTargetComponent>(hit.HitEntity)?.Active == true);
            }

            if (hits.Count == 0)
            {
                segments.Add(new HitscanSegment(origin, direction, hitscan.MaxLength, ignored, null, false));
                break;
            }

            var result = hits[0];
            var reflect = new HitScanReflectAttemptEvent(shooter, weapon, hitscan.Reflective, direction, false);
            if (hitscan.Reflective != ReflectType.None)
                RaiseLocalEvent(result.HitEntity, ref reflect);

            segments.Add(new HitscanSegment(origin, direction, result.Distance, ignored, result.HitEntity, reflect.Reflected));
            if (!reflect.Reflected || TerminatingOrDeleted(result.HitEntity))
                break;

            var reflectedLength = reflect.Direction.Length();
            if (reflectedLength is not (> 0f and <= float.MaxValue))
                break;

            origin = TransformSystem.GetMapCoordinates(result.HitEntity);
            if (origin.MapId == MapId.Nullspace)
                break;

            direction = reflect.Direction / reflectedLength;
            ignored = result.HitEntity;
        }

        return segments;
    }

    internal readonly record struct HitscanSegment(MapCoordinates Origin, Vector2 Direction, float Distance,
        EntityUid Ignored, EntityUid? Hit, bool Reflected)
    {
        public MapCoordinates End => new(Origin.Position + Direction * Distance, Origin.MapId);
    }
}
