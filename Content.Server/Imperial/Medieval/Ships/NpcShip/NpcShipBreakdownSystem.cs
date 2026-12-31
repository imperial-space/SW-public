using System;
using System.Collections.Generic;
using Content.Shared.Imperial.Medieval.Ships.Hull;
using Content.Shared.Imperial.Medieval.Ships.ShipDrowning;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Ships.NpcShip;

/// <summary>
/// Breaks down an NPC ship whose crew was killed: hull tiles progressively turn into broken hull tiles,
/// increasing flooding until the ship eventually sinks.
/// </summary>
public sealed class NpcShipBreakdownSystem : EntitySystem
{
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedShipHullSystem _hull = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private readonly List<Vector2i> _candidateTiles = new();
    private readonly HashSet<EntityUid> _tileContents = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        var query = EntityQueryEnumerator<NpcShipBreakdownComponent, MapGridComponent>();
        while (query.MoveNext(out var ship, out var breakdown, out var grid))
        {
            if (TerminatingOrDeleted(ship))
                continue;

            if (curTime < breakdown.NextTick)
                continue;

            breakdown.NextTick = curTime + TimeSpan.FromSeconds(MathF.Max(0.1f, breakdown.IntervalSeconds));
            DamageHull(ship, grid, breakdown);
        }
    }

    private void DamageHull(EntityUid ship, MapGridComponent grid, NpcShipBreakdownComponent breakdown)
    {
        _candidateTiles.Clear();
        foreach (var tile in _map.GetAllTiles(ship, grid))
        {
            if (!_hull.TryGetNextDamageTile(tile.Tile.TypeId, out _))
                continue;

            if (_hull.IsBreakagePrevented(tile, _tileContents))
                continue;

            _candidateTiles.Add(tile.GridIndices);
        }

        if (_candidateTiles.Count == 0)
            return;

        var tilesToDamage = Math.Clamp(breakdown.TilesPerTick, 1, _candidateTiles.Count);
        var damaged = 0;

        for (var i = 0; i < tilesToDamage; i++)
        {
            var index = _random.Next(_candidateTiles.Count);
            var indices = _candidateTiles[index];
            _candidateTiles[index] = _candidateTiles[^1];
            _candidateTiles.RemoveAt(_candidateTiles.Count - 1);

            if (!_map.TryGetTileRef(ship, grid, indices, out var tileRef) ||
                !_hull.TryGetNextDamageTile(tileRef.Tile.TypeId, out var damagedTileType))
            {
                continue;
            }

            _map.SetTile(ship, grid, indices, _hull.WithTileType(tileRef.Tile, damagedTileType));
            damaged++;
        }

        if (damaged > 0 && TryComp<ShipDrowningComponent>(ship, out var drowning))
        {
            drowning.DrownLevel += MathF.Max(0f, breakdown.FloodPerDamagedTile) * damaged;
            Dirty(ship, drowning);
        }
    }
}
