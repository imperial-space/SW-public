using System.Numerics;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server.Imperial.Medieval.TeleportToOpenArea;

public sealed class TeleportToOpenAreaSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMapSystem _mapSystem = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly IMapManager _mapManager = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;

    private static readonly Vector2i[] BfsDirections =
    {
        new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
    };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TeleportToOpenAreaComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<TeleportToOpenAreaComponent> ent, ref MapInitEvent args)
    {
        Timer.Spawn(TimeSpan.Zero, () =>
        {
            if (Deleted(ent.Owner))
                return;
            Teleport(ent);
        });
    }

    private void Teleport(Entity<TeleportToOpenAreaComponent> ent)
    {
        var comp = ent.Comp;
        var xform = Transform(ent.Owner);
        var spawnPos = _transform.GetWorldPosition(xform);
        var mapId = xform.MapID;

        // --- НОВАЯ ЛОГИКА: ПОИСК ЦЕНТРА ПО ПРОТОТИПАМ ---
        if (comp.TargetProto != null)
        {
            // Берем строковый ID, чтобы избежать nullable-ошибок
            var targetProtoId = comp.TargetProto.Value.Id;
            var foundPositions = new List<Vector2>();
            var searchRadiusSq = comp.SearchRadius * comp.SearchRadius;

            var query = EntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var meta, out var tXform))
            {
                if (uid == ent.Owner) continue;
                if (meta.EntityPrototype?.ID != targetProtoId) continue;
                if (tXform.MapID != mapId) continue;

                var pos = _transform.GetWorldPosition(tXform);
                if ((pos - spawnPos).LengthSquared() <= searchRadiusSq)
                {
                    foundPositions.Add(pos);
                }
            }

            if (foundPositions.Count > 0)
            {
                var sum = Vector2.Zero;
                foreach (var p in foundPositions)
                    sum += p;
                
                var centerPos = sum / foundPositions.Count;
                var centerCoords = new EntityCoordinates(xform.MapUid ?? default, centerPos);
                
                Log.Debug($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: found {foundPositions.Count} TargetProto objects, center at {centerPos}.");
                
                PerformTeleport(ent, comp, xform, centerCoords);
                return;
            }
            else
            {
                if (comp.WarnIfNoTile)
                    Log.Warning($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: no TargetProto {targetProtoId} found within {comp.SearchRadius} tiles.");
                    
                SpawnAfterTeleport(comp, xform.Coordinates);
                if (!comp.FallbackToSpawn)
                    QueueDel(ent.Owner);
                return;
            }
        }

        // --- СТАРАЯ ЛОГИКА (ПОИСК ГРИДА И BFS) ---
        EntityUid gridUid = default;
        MapGridComponent? grid = null;
        Vector2 searchCenterPos;

        if (_mapManager.TryFindGridAt(new MapCoordinates(spawnPos, mapId), out var foundGrid, out var foundGridComp))
        {
            gridUid = foundGrid;
            grid = foundGridComp;
            searchCenterPos = spawnPos;
        }
        else
        {
            if (!comp.RequireGrid)
            {
                if (comp.WarnIfNoTile)
                    Log.Warning($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: no grid at spawn position.");
                
                SpawnAfterTeleport(comp, xform.Coordinates);
                return;
            }

            var gridQuery = EntityQueryEnumerator<MapGridComponent, TransformComponent>();
            var bestDist = float.MaxValue;

            while (gridQuery.MoveNext(out var gUid, out var gComp, out var gXform))
            {
                if (gXform.MapID != mapId)
                    continue;

                var gPos = _transform.GetWorldPosition(gXform);
                var dist = (gPos - spawnPos).LengthSquared();
                if (dist < bestDist)
                {
                    bestDist = dist;
                    gridUid = gUid;
                    grid = gComp;
                }
            }

            if (grid == null)
            {
                if (comp.WarnIfNoTile)
                    Log.Warning($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: no grid found on map.");
                
                SpawnAfterTeleport(comp, xform.Coordinates);
                return;
            }

            searchCenterPos = spawnPos;
        }

        if (grid == null)
            return;

        var gridXform = Transform(gridUid);
        var tileSize = grid.TileSize;

        var (gridWorldPos, gridWorldRot) = _transform.GetWorldPositionRotation(gridXform);
        var localPos = (-gridWorldRot).RotateVec(searchCenterPos - gridWorldPos);

        var centerTile = new Vector2i(
            (int) MathF.Floor(localPos.X / tileSize),
            (int) MathF.Floor(localPos.Y / tileSize));

        var searchRadiusTiles = (int) MathF.Ceiling(comp.SearchRadius);
        var blockCache = new Dictionary<Vector2i, bool>();

        bool IsBlocked(Vector2i indices)
        {
            if (blockCache.TryGetValue(indices, out var cached))
                return cached;

            bool blocked;
            if (!_mapSystem.TryGetTileRef(gridUid, grid, indices, out var tileRef))
                blocked = true;
            else if (_turf.IsSpace(tileRef))
                blocked = true;
            else
                blocked = _turf.IsTileBlocked(tileRef, comp.CollisionMask);

            blockCache[indices] = blocked;
            return blocked;
        }

        bool IsAreaClear(Vector2i indices)
        {
            var r = comp.MinClearance;
            for (var dx = -r; dx <= r; dx++)
                for (var dy = -r; dy <= r; dy++)
                    if (IsBlocked(new Vector2i(indices.X + dx, indices.Y + dy)))
                        return false;
            return true;
        }

        var visited = new HashSet<Vector2i> { centerTile };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(centerTile);

        Vector2i? chosen = null;

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var dx = current.X - centerTile.X;
            var dy = current.Y - centerTile.Y;
            if (dx * dx + dy * dy > searchRadiusTiles * searchRadiusTiles)
                continue;

            if (!IsBlocked(current) && IsAreaClear(current))
            {
                chosen = current;
                break;
            }

            foreach (var dir in BfsDirections)
            {
                var next = new Vector2i(current.X + dir.X, current.Y + dir.Y);
                if (visited.Add(next))
                    queue.Enqueue(next);
            }
        }

        if (chosen is not { } chosenTile)
        {
            if (comp.WarnIfNoTile)
                Log.Warning($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: no valid open area found within {comp.SearchRadius} tiles.");

            SpawnAfterTeleport(comp, xform.Coordinates);

            if (!comp.FallbackToSpawn)
                QueueDel(ent.Owner);
            return;
        }

        if (!_mapSystem.TryGetTileRef(gridUid, grid, chosenTile, out var chosenRef))
        {
            if (comp.WarnIfNoTile)
                Log.Warning($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: chosen tile ref is invalid.");

            SpawnAfterTeleport(comp, xform.Coordinates);
            return;
        }

        var targetCoords = _turf.GetTileCenter(chosenRef);
        PerformTeleport(ent, comp, xform, targetCoords);
    }

    private void PerformTeleport(Entity<TeleportToOpenAreaComponent> ent, TeleportToOpenAreaComponent comp, TransformComponent xform, EntityCoordinates targetCoords)
    {
        if (comp.TeleportEffectProto == null)
        {
            _transform.SetCoordinates(ent.Owner, targetCoords);
            SpawnAfterTeleport(comp, targetCoords);
            Log.Debug($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: teleported instantly to {targetCoords}.");
            return;
        }

        var originalCoords = _transform.GetMapCoordinates(ent.Owner);
        _transform.DetachEntity(ent.Owner, xform);

        var effect = Spawn(comp.TeleportEffectProto, originalCoords);
        var targetMapCoords = _transform.ToMapCoordinates(targetCoords);
        var direction = targetMapCoords.Position - originalCoords.Position;
        var distance = direction.Length();

        if (distance < 0.1f)
        {
            QueueDel(effect);
            _transform.SetCoordinates(ent.Owner, targetCoords);
            SpawnAfterTeleport(comp, targetCoords);
            return;
        }

        direction = Vector2.Normalize(direction);

        if (TryComp<PhysicsComponent>(effect, out var physics))
        {
            _physics.SetLinearVelocity(effect, direction * comp.EffectSpeed);
            _physics.SetLinearDamping(effect, physics, 0f);
            _physics.SetAngularDamping(effect, physics, 0f);
        }

        var flyTime = distance / comp.EffectSpeed;
        flyTime = Math.Clamp(flyTime, comp.MinEffectDuration, comp.MaxEffectDuration);

        Timer.Spawn(TimeSpan.FromSeconds(flyTime), () =>
        {
            if (!Deleted(effect))
                QueueDel(effect);

            if (Deleted(ent.Owner))
                return;

            _transform.SetCoordinates(ent.Owner, targetCoords);
            SpawnAfterTeleport(comp, targetCoords);
            
            Log.Debug($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: teleported with effect to {targetCoords}.");
        });
    }

    private void SpawnAfterTeleport(TeleportToOpenAreaComponent comp, EntityCoordinates coords)
    {
        if (comp.SpawnAfterTeleportProto != null)
        {
            Spawn(comp.SpawnAfterTeleportProto.Value, coords);
        }
    }
}