using System.Linq;
using System.Numerics;
using Content.Server.Botany.Components;
using Content.Server.Station.Components;
using Content.Server.Imperial.Medieval.CollegiumGate;
using Content.Server.Imperial.Medieval.Mine;
using Content.Server.MagicBarrier.Components;
using Content.Server.MedievalJobSpawn.Components;
using Content.Shared.Imperial.Medieval.Boss;
using Content.Shared.Chasm;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private static readonly Vector2[] Directions = [Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY];

    private IEnumerable<(EntityUid Uid, T Comp)> Actors<T>() where T : Component
    {
        var query = EntityQueryEnumerator<T>();
        while (query.MoveNext(out var uid, out var comp))
            yield return (uid, comp);
    }

    private static bool HiddenSpawn(MedievalJobPointComponent spawn) =>
        spawn.SpawnType is "Cult" or "Insurgency" or "Band" or "Tribe" or "Kayot";

    // The barrier can be underground. Follow the main settlement's public spawns across maps.
    private MapId SettlementMap(EntityUid barrier)
    {
        foreach (var (uid, spawn) in Actors<MedievalJobPointComponent>())
        {
            if (!spawn.Enabled || HiddenSpawn(spawn))
                continue;
            var transform = Transform(uid);
            if (transform.GridUid is { } grid && HasComp<BecomesStationComponent>(grid))
                return transform.MapID;
        }
        return Transform(barrier).MapID;
    }

    internal List<Site> FindSites(EntityUid barrier, Random random, bool forProjects = false)
    {
        var map = SettlementMap(barrier);
        var sites = new List<Site>();
        var anchors = new List<EntityCoordinates>();
        var publicStarts = new List<EntityCoordinates>();
        var fields = new List<EntityUid>();
        var reserved = new List<MapCoordinates>();
        var hidden = new List<MapCoordinates>();

        EntityCoordinates? OnSurface(EntityUid uid)
        {
            var xform = Transform(uid);
            if (xform.MapID != map || xform.GridUid is not { } grid)
                return null;
            return _transform.ToCoordinates(grid, _transform.GetMapCoordinates(uid));
        }

        void Reserve(EntityUid uid)
        {
            if (OnSurface(uid) is { } pos)
                reserved.Add(_transform.ToMapCoordinates(pos));
        }

        Reserve(barrier);
        foreach (var (uid, spawn) in Actors<MedievalJobPointComponent>())
        {
            if (OnSurface(uid) is not { } pos)
                continue;
            Reserve(uid);
            if (HiddenSpawn(spawn))
            {
                hidden.Add(_transform.ToMapCoordinates(pos));
                continue;
            }
            if (!spawn.Enabled)
                continue;
            publicStarts.Add(pos);
            if (!anchors.Any(a => a.EntityId == pos.EntityId &&
                    Vector2.DistanceSquared(a.Position, pos.Position) < 225))
                anchors.Add(pos);
        }
        foreach (var (uid, _) in Actors<DeepMineBoardComponent>())
            Reserve(uid);
        foreach (var (uid, _) in Actors<CollegiumGateComponent>())
            Reserve(uid);
        foreach (var (uid, stone) in Actors<WaystoneComponent>())
        {
            if (OnSurface(uid) is not { } pos)
                continue;
            Reserve(uid);
            if (stone.Faction.Id is "Cult" or "Insurgency" or "Bandit")
                hidden.Add(_transform.ToMapCoordinates(pos));
            else
            {
                publicStarts.Add(pos);
                anchors.Add(pos);
            }
        }

        foreach (var (uid, plant) in Actors<PlantHolderComponent>())
            if (plant.Seed != null && !plant.Dead && OnSurface(uid) != null)
                fields.Add(uid);

        if (OnSurface(barrier) is { } center)
        {
            anchors.Insert(0, center);
            if (publicStarts.Count == 0)
                publicStarts.Add(center);
        }

        // All candidates in this selection share the same search. Never use a candidate itself
        // as a starting point: level grass can continue beyond the ring of chasms.
        var reachable = new Dictionary<EntityUid, HashSet<Vector2i>>();
        bool Accessible(EntityCoordinates pos)
        {
            if (!reachable.TryGetValue(pos.EntityId, out var cells))
                reachable[pos.EntityId] = cells = SettlementGround(pos.EntityId, publicStarts);
            return cells.Contains(pos.Position.Floored());
        }

        bool TrySite(EntityCoordinates raw, bool lowland = false)
        {
            var pos = new EntityCoordinates(raw.EntityId, MathF.Floor(raw.X) + 0.5f, MathF.Floor(raw.Y) + 0.5f);
            if (!Accessible(pos))
                return false;
            var world = _transform.ToMapCoordinates(pos);
            if (!forProjects && _projects.Any(p => _transform.ToMapCoordinates(p.Center).InRange(world, 18)) ||
                reserved.Any(p => p.InRange(world, 11)) || hidden.Any(p => p.InRange(world, 35)) ||
                sites.Any(s => _transform.ToMapCoordinates(s.Position).InRange(world, 21)) ||
                !Safe(pos))
                return false;

            var nearby = _lookup.GetEntitiesInRange(pos, 9);
            lowland |= nearby.Any(u => MetaData(u).EntityPrototype?.ID is "FloorWaterEntity" or "FloorWaterEntityNoSound");
            if (!lowland)
                lowland = Directions.Any(dir => _turf.TryGetTileRef(pos.Offset(dir * 8), out var tile) &&
                    !tile.Value.Tile.IsEmpty && IsWater(tile.Value.Tile));
            EntityUid? field = null;
            if (fields.Count > 1)
                field = fields.Where(nearby.Contains).Cast<EntityUid?>().FirstOrDefault();
            sites.Add(new Site(pos, lowland, field));
            return true;
        }

        foreach (var (uid, point) in Actors<LastBellSiteComponent>())
            if (OnSurface(uid) is { } pos && TrySite(pos, point.Lowland))
                sites[^1].DisasterAnchor = true;

        if (forProjects)
            foreach (var (uid, _) in Actors<RescueSiteComponent>())
                if (OnSurface(uid) is { } pos && TrySite(pos))
                    sites[^1].ProjectAnchor = true;

        if (fields.Count > 1)
        {
            foreach (var uid in fields.Take(24))
            {
                if (OnSurface(uid) is not { } field)
                    continue;
                foreach (var dir in Directions)
                    if (TrySite(field.Offset(dir * 4)))
                        break;
            }
        }

        foreach (var (uid, star) in Actors<StarFallComponent>())
            if (star.Active && OnSurface(uid) is { } pos)
                TrySite(pos);

        // Only use permanent public landmarks. Never aim at a player, even as a fallback.
        foreach (var anchor in anchors.OrderBy(_ => random.Next()).Take(48))
        {
            foreach (var radius in new[] { 18, 30, 45 })
            foreach (var dir in Directions)
            {
                if (sites.Count >= 12)
                    break;
                TrySite(anchor.Offset(dir * radius));
            }
        }

        // A short second pass off the axes helps towns with a wall or a river beside the landmark.
        var target = forProjects ? 7 : 3;
        if (sites.Count < target)
        {
            foreach (var origin in anchors.Take(8))
            {
                foreach (var step in new[] { 14, 21, 28, 36 })
                foreach (var dir in Directions)
                {
                    if (sites.Count >= target)
                        break;
                    TrySite(origin.Offset(new Vector2(dir.X + dir.Y, dir.Y - dir.X) * step));
                }
            }
        }

        // Dense towns can have very few clearings along the axes and diagonals.
        // Keep the full safety checks, including distances from hidden factions.
        if (sites.Count < target)
        {
            foreach (var anchor in anchors.Take(24))
            foreach (var length in new[] { 16, 26, 32, 38 })
            foreach (var side in new[] { 7, -7, 13, -13, 4, -4 })
            foreach (var dir in Directions)
            {
                if (sites.Count >= target)
                    return sites.OrderBy(_ => random.Next()).ToList();
                TrySite(anchor.Offset(dir * length + new Vector2(-dir.Y, dir.X) * side));
            }
        }

        return sites.OrderBy(_ => random.Next()).ToList();
    }

    // Test permanent terrain, not players or movable cargo. A chasm is a step trigger
    // above an ordinary tile and does not have to block the player's collision mask.
    private HashSet<Vector2i> SettlementGround(EntityUid uid, List<EntityCoordinates> starts)
    {
        var ground = new HashSet<Vector2i>();
        if (!TryComp<MapGridComponent>(uid, out var grid))
            return ground;

        var seen = new HashSet<Vector2i>();
        var frontier = new Queue<Vector2i>();
        var bodies = GetEntityQuery<PhysicsComponent>();
        var chasms = GetEntityQuery<ChasmComponent>();
        void Visit(Vector2i point)
        {
            if (!seen.Add(point))
                return;
            var tile = _mapSystem.GetTileRef(uid, grid, point).Tile;
            if (tile.IsEmpty || IsWater(tile))
                return;
            var occupants = _mapSystem.GetAnchoredEntitiesEnumerator(uid, grid, point);
            while (occupants.MoveNext(out var entry))
            {
                if (chasms.HasComponent(entry.Value) ||
                    bodies.TryGetComponent(entry.Value, out var body) && body.CanCollide && body.Hard &&
                    (body.CollisionLayer & (int) CollisionGroup.MobMask) != 0)
                    return;
            }
            ground.Add(point);
            frontier.Enqueue(point);
        }

        foreach (var start in starts)
        {
            if (start.EntityId != uid)
                continue;
            // A waystone or the barrier itself can occupy its own tile.
            Visit(start.Position.Floored());
            foreach (var dir in Directions)
                Visit((start.Position + dir).Floored());
        }

        // Permit detours around buildings while bounding the work on large grids.
        for (var depth = 0; depth < 90 && frontier.Count != 0; depth++)
        {
            for (var count = frontier.Count; count > 0; count--)
            {
                var cell = frontier.Dequeue();
                Visit(cell + new Vector2i(1, 0));
                Visit(cell + new Vector2i(-1, 0));
                Visit(cell + new Vector2i(0, 1));
                Visit(cell + new Vector2i(0, -1));
            }
        }
        return ground;
    }

    private bool IsWater(Tile tile) =>
        _turf.GetContentTileDefinition(tile).ID.Contains("Water", StringComparison.OrdinalIgnoreCase);

    private bool Open(EntityCoordinates pos) => _turf.TryGetTileRef(pos, out var tile) &&
        !tile.Value.Tile.IsEmpty && !_turf.IsTileBlocked(tile.Value, CollisionGroup.MobMask) && !IsWater(tile.Value.Tile);

    private bool Safe(EntityCoordinates pos)
    {
        // Both approaches remain walkable. All placed scenery has a non-solid fixture.
        if (!Open(pos))
            return false;
        foreach (var dir in Directions)
        for (var n = 1; n <= 5; n++)
            if (!Open(pos.Offset(dir * n)))
                return false;

        foreach (var uid in _lookup.GetEntitiesInRange(pos, 10))
        {
            if (HasComp<ChasmComponent>(uid) && _transform.GetMapCoordinates(uid).InRange(_transform.ToMapCoordinates(pos), 5) ||
                HasComp<BossActorComponent>(uid) || HasComp<CollegiumGateComponent>(uid) ||
                HasComp<DeepMineBoardComponent>(uid) || HasComp<MedievalJobPointComponent>(uid) ||
                TryComp<StarFallComponent>(uid, out var star) && !star.Active)
                return false;
        }
        return true;
    }

    private void ClearSigns(Focus f)
    {
        foreach (var uid in f.Signs)
            if (Present(uid))
                QueueDel(uid);
        f.Signs.Clear();
    }

    private void Mark(Focus f, bool warning)
    {
        ClearSigns(f);
        var proto = warning ? "MedievalMineDanger" : f.Kind switch
        {
            Disaster.Ash => "MedievalMineHeat",
            Disaster.Storm => "MedievalMineShock",
            Disaster.Flood => "MedievalMineWater",
            Disaster.Blight => "MedievalMineGas",
            _ => "MedievalMineDust",
        };
        var radius = f.Kind == Disaster.Flood && !f.Deep ? 4 : 7;
        foreach (var dir in Directions)
        for (var i = -4; i <= 4; i += 2)
        {
            var pos = f.Site.Position.Offset(dir * radius + new Vector2(dir.Y, dir.X) * i);
            if (Open(pos))
                f.Signs.Add(Spawn(proto, pos));
        }
    }
}
