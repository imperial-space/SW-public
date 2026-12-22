using System.Numerics;
using Content.Shared.Imperial.Medieval.Boss;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Content.Shared.Physics;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Serialization;
using Robust.Shared.Spawners;

namespace Content.Server.Imperial.Medieval.NPCCombat;

public sealed partial class NpcRangedAttackSystem
{
    [Dependency] private readonly IMapManager _maps = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedBossArenaRulesSystem _arena = default!;
    [Dependency] private readonly SharedMapSystem _mapSystem = default!;

    private static bool IsValidChain(NpcRangedExplosionChainSettings? chain)
    {
        if (chain == null)
            return true;

        if (!Enum.IsDefined(chain.Pattern) || chain.Steps is not (> 0 and <= 32))
            return false;

        return chain.Spacing is > 0f and <= 30f && IsPositiveDuration(chain.StepInterval);
    }

    private bool ScheduleBlastPattern(MapCoordinates origin, Vector2 direction, EntityUid? shooter, RangedBlast blast,
        NpcSpawnedExplosionSettings? source = null, SoundSpecifier? releaseSound = null)
    {
        if (blast.Chain is not { } chain)
        {
            if (source == null)
            {
                Detonate(origin, shooter, blast, releaseSound);
                return true;
            }

            return ScheduleBlast(origin, TimeSpan.Zero, shooter, blast, source, releaseSound);
        }

        var bidirectional = chain.Pattern == NpcRangedExplosionChainPattern.Bidirectional;
        var count = chain.Steps * (bidirectional ? 2 : 1) + (chain.IncludeOrigin ? 1 : 0);
        var segmentBlast = blast.Divide(count);
        var scheduled = chain.IncludeOrigin && ScheduleBlast(origin, TimeSpan.Zero, shooter, segmentBlast, source, releaseSound);
        for (var step = 1; step <= chain.Steps; step++)
        {
            var delay = TimeSpan.FromSeconds(chain.StepInterval * step);
            var offset = direction * (chain.Spacing * step);
            if (ScheduleBlast(new MapCoordinates(origin.Position + offset, origin.MapId),
                    delay, shooter, segmentBlast, source, releaseSound))
                scheduled = true;

            if (bidirectional && ScheduleBlast(new MapCoordinates(origin.Position - offset, origin.MapId),
                    delay, shooter, segmentBlast, source, releaseSound))
                scheduled = true;
        }

        return scheduled;
    }

    private bool ScheduleBlast(MapCoordinates point, TimeSpan delay, EntityUid? shooter, RangedBlast blast,
        NpcSpawnedExplosionSettings? source, SoundSpecifier? releaseSound)
    {
        if (!CanPlaceBlast(point, source))
            return false;

        if (!_mapSystem.TryGetMap(point.MapId, out var map))
            return false;

        var coords = GroundCoordinates(point);
        var scheduled = new ScheduledBlast(coords, shooter, blast, source, releaseSound);
        var schedule = EnsureComp<NpcBlastScheduleComponent>(map.Value);
        if (delay > TimeSpan.Zero)
            schedule.Pending.Enqueue(scheduled, _timing.CurTime - schedule.PausedTime + delay);
        else
            RunScheduledBlast(schedule, scheduled);

        return true;
    }

    private void UpdateBlastSchedule()
    {
        var query = EntityQueryEnumerator<NpcBlastScheduleComponent>();
        while (query.MoveNext(out var schedule))
        {
            var mapTime = _timing.CurTime - schedule.PausedTime;
            while (schedule.Pending.TryPeek(out _, out var time) && time <= mapTime)
                RunScheduledBlast(schedule, schedule.Pending.Dequeue());
        }
    }

    private void RunScheduledBlast(NpcBlastScheduleComponent schedule, ScheduledBlast pending)
    {
        if (pending.Marker is { } marker)
        {
            if (TerminatingOrDeleted(marker))
                return;

            var markerPoint = _transform.GetMapCoordinates(marker);
            if (IsClearPlacement(markerPoint))
                Detonate(markerPoint, pending.Shooter, pending.Blast, pending.ReleaseSound, canCreateVacuum: false);

            QueueDel(marker);
            return;
        }

        if (!pending.Coordinates.IsValid(EntityManager))
            return;

        var point = _transform.ToMapCoordinates(pending.Coordinates);
        if (!CanPlaceBlast(point, pending.Source))
            return;

        if (pending.Source is not { } source)
        {
            Detonate(point, pending.Shooter, pending.Blast, pending.ReleaseSound);
            return;
        }

        var spawned = Spawn(source.SpawnedEntity, pending.Coordinates);
        EnsureComp<TimedDespawnComponent>(spawned).Lifetime = source.DetonationDelay + 1f;
        _audio.PlayPvs(source.SpawnSound, spawned);
        var blastTime = _timing.CurTime - schedule.PausedTime + TimeSpan.FromSeconds(source.DetonationDelay);
        schedule.Pending.Enqueue(pending with { Source = null, Marker = spawned }, blastTime);
    }

    private bool CanPlaceBlast(MapCoordinates point, NpcSpawnedExplosionSettings? source)
    {
        if (!IsClearPlacement(point))
            return false;

        return source == null || _arena.CanSpawn(source.SpawnedEntity, point);
    }

    private void Detonate(MapCoordinates point, EntityUid? shooter, RangedBlast blast, SoundSpecifier? releaseSound,
        bool canCreateVacuum = true)
    {
        var origin = GroundCoordinates(point);
        _audio.PlayPvs(releaseSound, origin);
        _explosions.QueueExplosion(point, blast.Type, blast.Intensity, blast.Slope, blast.Peak, shooter,
            canCreateVacuum: canCreateVacuum, allowCombine: blast.Chain == null);
    }

    private EntityCoordinates GroundCoordinates(MapCoordinates point)
        => _maps.TryFindGridAt(point, out var grid, out _) ? _transform.ToCoordinates(grid, point) : _transform.ToCoordinates(point);

    private bool IsClearPlacement(MapCoordinates point)
    {
        if (point.MapId == MapId.Nullspace || !_maps.MapExists(point.MapId))
            return false;

        const int blocked = (int)(CollisionGroup.Impassable | CollisionGroup.InteractImpassable);
        foreach (var entity in _lookup.GetEntitiesInRange(point, 0.15f, LookupFlags.Static))
        {
            if (!HasComp<PhysicsComponent>(entity))
                continue;

            var (layer, _) = _physics.GetHardCollision(entity);
            if ((layer & blocked) != 0)
                return false;
        }

        return true;
    }

    internal readonly record struct ScheduledBlast(EntityCoordinates Coordinates, EntityUid? Shooter, RangedBlast Blast,
        NpcSpawnedExplosionSettings? Source, SoundSpecifier? ReleaseSound, EntityUid? Marker = null);
}

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class NpcBlastScheduleComponent : Component
{
    [AutoPausedField] public TimeSpan PausedTime;
    internal readonly PriorityQueue<NpcRangedAttackSystem.ScheduledBlast, TimeSpan> Pending = new();
}
