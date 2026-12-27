using System.Linq;
using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Content.Shared.Imperial.Medieval.CollegiumGate;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Server.Imperial.Medieval.CollegiumGate;

public sealed partial class CollegiumGateSystem
{
    [Dependency] private readonly IMapManager _maps = default!;
    [Dependency] private readonly SharedMapSystem _mapSystem = default!;
    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;
    [Dependency] private readonly ITileDefinitionManager _tiles = default!;

    private GateOffer[] RollOffers(int level)
    {
        var biomes = _prototypes.EnumeratePrototypes<CollegiumBiomePrototype>()
            .Where(biome => biome.Enemies.Count > 0 &&
                biome.Enemies.All(enemy => enemy.Id.StartsWith("MedievalMob", StringComparison.Ordinal)))
            .OrderBy(_ => _random.Next()).Take(3).ToArray();
        var modifiers = Enum.GetValues<GateModifier>();
        return biomes.Select((biome, index) =>
        {
            var size = index + 3;
            var danger = index == 0 ? Math.Min(3, 1 + (level - 1) / 2) : Math.Min(5, index + level);
            var effects = modifiers.OrderBy(_ => _random.Next()).Take(level >= 3 || index == 2 ? 2 : 1).ToArray();
            var minutes = 6 + index * 3 - (effects.Contains(GateModifier.ShortFuse) ? 2 : 0);
            return new GateOffer(biome.ID, size, danger, minutes * 60, effects);
        }).ToArray();
    }

    private CollegiumGateRun BuildRun(EntityUid gate, int revision, GateOffer offer, EntityCoordinates returns)
    {
        var biome = _prototypes.Index<CollegiumBiomePrototype>(offer.Biome);
        var random = new Random(_random.Next());
        var layout = new CollegiumLabyrinth(offer.Size, random);
        var mapEntity = _mapSystem.CreateMap(out var map, runMapInit: false);
        try
        {
            var gravity = EnsureComp<GravityComponent>(mapEntity);
            gravity.Enabled = true;
            gravity.Inherent = true;
            Dirty(mapEntity, gravity);
            var lit = !offer.Modifiers.Contains(GateModifier.Blackout);
            _mapSystem.SetAmbientLight(map, lit
                ? Color.InterpolateBetween(biome.Color, Color.White, 0.48f)
                : Color.FromHex("#22202B"));

            var moles = new float[Atmospherics.AdjustedNumberOfGases];
            moles[(int) Gas.Oxygen] = 21.82f;
            moles[(int) Gas.Nitrogen] = 82.1f;
            _atmosphere.SetMapAtmosphere(mapEntity, false, new GasMixture(moles, Atmospherics.T20C));

            var grid = _maps.CreateGridEntity(map);
            var run = new CollegiumGateRun(offer, layout, map, mapEntity, grid.Owner, returns, _timing.CurTime + EntryDuration);
            var floor = new HashSet<Vector2i>();
            var paths = new HashSet<Vector2i>();
            var centers = new List<Vector2i>();
            var accents = new HashSet<Vector2i>();
            foreach (var (room, neighbors) in layout.Passages)
            {
                var center = CollegiumLabyrinth.Center(room);
                var shape = room == layout.Entrance || room == layout.Exit ? 0 : random.Next(7);
                for (var x = -4; x <= 4; x++)
                for (var y = -4; y <= 4; y++)
                {
                    var dx = Math.Abs(x);
                    var dy = Math.Abs(y);
                    var inside = shape switch
                    {
                        0 => dx + dy <= 5,
                        1 => dx <= 1 || dy <= 1,
                        2 => dy <= 2 || (x >= 1 && x <= 3),
                        3 => dx <= 2 || (dy <= 1 && y >= 0),
                        4 => dx + dy <= 6 && !(dx == 2 && dy == 2),
                        5 => dy <= 2 || (y > 0 && dx + dy <= 5),
                        _ => dx + dy <= 4 || (x < 0 && y < 0 && dx + dy <= 6),
                    };
                    if (!inside)
                        continue;

                    var tile = center + new Vector2i(x, y);
                    floor.Add(tile);
                    if (shape switch
                        {
                            0 or 4 => dx + dy == 2,
                            1 or 3 => dx == 1 && dy == 1,
                            _ => dx == 2 && dy <= 1,
                        })
                        accents.Add(tile);
                }

                centers.Add(center);
                accents.Add(center);
                foreach (var neighbor in neighbors)
                    paths.UnionWith(layout.HalfCorridor(room, neighbor));
            }
            floor.UnionWith(paths);

            var walls = new HashSet<Vector2i>();
            foreach (var tile in floor)
                for (var x = -1; x <= 1; x++)
                for (var y = -1; y <= 1; y++)
                {
                    var near = tile + new Vector2i(x, y);
                    if (!floor.Contains(near))
                        walls.Add(near);
                }

            var tiles = floor.Concat(walls).OrderBy(tile => tile.Y).ThenBy(tile => tile.X)
                .Select(tile =>
                {
                    var material = paths.Contains(tile) ? "Path" : accents.Contains(tile) ? "Inlay" :
                        random.Next(4) == 0 ? "Worn" : "";
                    return (tile, _tiles.GetVariantTile(biome.Floor + material, random));
                }).ToList();
            _mapSystem.SetTiles(grid.Owner, grid.Comp, tiles);
            foreach (var tile in walls)
            {
                var local = tile - CollegiumLabyrinth.Center(CollegiumLabyrinth.Cell(tile));
                var radius = Math.Max(Math.Abs(local.X), Math.Abs(local.Y));
                // Paired posts at passage mouths and a band around the corridor midpoint.
                var accent = radius == 5 && Math.Min(Math.Abs(local.X), Math.Abs(local.Y)) == 1 ||
                    radius == CollegiumLabyrinth.Stride / 2;
                Spawn(accent ? biome.AccentWall.Id : biome.Floor + "Wall", At(run.Grid, tile));
            }

            if (lit)
            {
                foreach (var (room, neighbors) in layout.Passages)
                {
                    Spawn("MedievalGateRoomLight", Room(run, room));
                    foreach (var other in neighbors)
                    {
                        // Each passage is shared by two rooms. Place one light at its actual bend.
                        if (room.X < other.X || room.Y < other.Y)
                            Spawn("MedievalGatePassageLight", At(run.Grid,
                                layout.CorridorTile(room, other, CollegiumLabyrinth.Stride / 2)));
                    }
                }
            }

            foreach (var center in centers)
            {
                var corners = new List<Vector2i>();
                var walkable = new HashSet<Vector2i>();
                for (var x = -4; x <= 4; x++)
                for (var y = -4; y <= 4; y++)
                {
                    var tile = center + new Vector2i(x, y);
                    if (!floor.Contains(tile))
                        continue;
                    walkable.Add(tile);

                    // Keep the central 5x5, the four approaches and every routed passage clear.
                    if (x == 0 || y == 0 || Math.Max(Math.Abs(x), Math.Abs(y)) < 3 || paths.Contains(tile))
                        continue;
                    if (walls.Contains(tile + new Vector2i(Math.Sign(x), 0)) ||
                        walls.Contains(tile + new Vector2i(0, Math.Sign(y))))
                        corners.Add(tile);
                }

                // Mount the sconce on the north edge of an alcove, away from doorways.
                if (lit)
                {
                    var mounts = corners.Where(t => walls.Contains(t + new Vector2i(0, 1))).ToArray();
                    if (mounts.Length > 0)
                    {
                        var mount = mounts[random.Next(mounts.Length)];
                        corners.Remove(mount);
                        Spawn("CandleWall1", At(run.Grid, mount));
                    }
                }

                // Separate the work areas across the room. Consecutive entries in the biome
                // list form sets, e.g. a desk with scrolls or a rack with ore and coal.
                var groups = Math.Clamp(walkable.Count / 15, 3, 4);
                var first = 2 * random.Next((biome.Scenery.Count + 1) / 2);
                for (var group = 0; group < groups && corners.Count > 0; group++)
                {
                    var anchor = corners[random.Next(corners.Count)];
                    var cluster = corners.Where(t => (t - anchor).LengthSquared <= 4)
                        .OrderBy(t => (t - anchor).LengthSquared).Take(3).ToArray();
                    corners.RemoveAll(t => (t - anchor).LengthSquared <= 9);
                    for (var i = 0; i < cluster.Length; i++)
                    {
                        var tile = cluster[i];
                        walkable.Remove(tile);
                        if (!RoomConnected(center, walkable))
                        {
                            walkable.Add(tile);
                            continue;
                        }

                        var prop = i == 2 ? (random.Next(2) == 0 ? "MedievalGateStones" : "MedievalGateRubble")
                            : biome.Scenery[(first + group * 2 + i) % biome.Scenery.Count].Id;
                        Spawn(prop, At(run.Grid, tile));
                    }
                }
            }

            Populate(run, gate, revision, biome, random);
            _mapSystem.InitializeMap(map);
            return run;
        }
        catch
        {
            _mapSystem.DeleteMap(map);
            throw;
        }
    }

    private static bool RoomConnected(Vector2i center, HashSet<Vector2i> walkable)
    {
        var seen = new HashSet<Vector2i> { center };
        var pending = new Queue<Vector2i>();
        pending.Enqueue(center);
        while (pending.TryDequeue(out var tile))
        {
            Visit(tile + new Vector2i(1, 0));
            Visit(tile + new Vector2i(-1, 0));
            Visit(tile + new Vector2i(0, 1));
            Visit(tile + new Vector2i(0, -1));
        }
        return seen.Count == walkable.Count;

        void Visit(Vector2i next)
        {
            if (walkable.Contains(next) && seen.Add(next))
                pending.Enqueue(next);
        }
    }

    private void Populate(CollegiumGateRun run, EntityUid gate, int revision, CollegiumBiomePrototype biome, Random random)
    {
        var layout = run.Layout;
        var exit = Spawn("MedievalCollegiumGateExit", Room(run, layout.Exit));
        var endpoint = Comp<CollegiumGateEndpointComponent>(exit);
        endpoint.Gate = gate;
        endpoint.Revision = revision;

        var keyChest = Spawn("MedievalChest", Room(run, layout.Key));
        var exitKey = SpawnInContainerOrDrop("MedievalCollegiumGateExitKey", keyChest, "entity_storage");
        var key = Comp<CollegiumGateExitKeyComponent>(exitKey);
        key.Gate = gate;
        key.Revision = revision;
        run.Treasure.Add(layout.Key);

        var rooms = layout.Passages.Keys.Where(cell => cell != layout.Entrance).OrderBy(_ => random.Next()).ToArray();
        var lootCount = run.Offer.Size + (Has(run, GateModifier.Plentiful) ? 3 : 0);
        foreach (var cell in rooms.Where(cell => cell != layout.Exit && cell != layout.Key).Take(lootCount))
        {
            var chest = Spawn("MedievalChest", At(run.Grid, CollegiumLabyrinth.Center(cell) + new Vector2i(-1, -1)));
            run.Treasure.Add(cell);
            var count = Has(run, GateModifier.Plentiful) ? 3 : 2;
            for (var i = 0; i < count; i++)
                SpawnInContainerOrDrop(biome.Loot[random.Next(biome.Loot.Count)], chest, "entity_storage");
        }

        foreach (var cell in rooms)
        {
            var count = 1 + (run.Offer.Danger >= 3 && random.Next(3) == 0 ? 1 : 0);
            if (Has(run, GateModifier.Reinforcements) && random.Next(2) == 0)
                count++;
            for (var i = 0; i < count; i++)
                Spawn(biome.Enemies[random.Next(Math.Min(biome.Enemies.Count, run.Offer.Danger + 1))],
                    At(run.Grid, CollegiumLabyrinth.Center(cell) + new Vector2i(i - 1, 1)));
        }

        var edges = layout.Passages.SelectMany(pair => pair.Value
            .Where(other => pair.Key.X < other.X || pair.Key.Y < other.Y)
            .Select(other => (Room: pair.Key, Other: other)))
            .Where(edge => edge.Room != layout.Entrance && edge.Other != layout.Entrance && !layout.Shortcuts.Contains(edge))
            .OrderBy(_ => random.Next()).ToArray();

        var seals = Has(run, GateModifier.Warded) ? 3 : 1;
        var relays = Has(run, GateModifier.Relays) ? 3 : 1;
        for (var i = 0; i < Math.Min(edges.Length, seals + relays); i++)
            AddDoor(run, gate, revision, edges[i], i < seals ? GateMechanismKind.Seal : GateMechanismKind.Relay, random);

        for (var i = 0; i < layout.Shortcuts.Count; i++)
            AddDoor(run, gate, revision, layout.Shortcuts[i], i % 2 == 0 ? GateMechanismKind.Cipher : GateMechanismKind.Shutter, random);

        var poisonRoom = rooms.Where(cell => cell != layout.Exit && cell != layout.Key && run.Treasure.Contains(cell))
            .OrderBy(cell => layout.Passages[cell].Count)
            .First();
        PlaceDevice(run, gate, revision, GateMechanismKind.Vent, poisonRoom, CollegiumLabyrinth.Center(poisonRoom), random);

        GateMechanismKind[] trapKinds = [GateMechanismKind.Trap, GateMechanismKind.Alarm, GateMechanismKind.Mine, GateMechanismKind.Arc];
        var traps = run.Offer.Size + 1 + (Has(run, GateModifier.Trapped) ? 4 : 0);
        // The middle two tiles are always single-file, even in the widest halls.
        var corridors = edges.Skip(seals + relays).Concat(edges.Take(seals + relays)).Take(traps).ToArray();
        for (var i = 0; i < corridors.Length; i++)
        {
            var (cell, other) = corridors[i];
            var kind = i < trapKinds.Length ? trapKinds[i] : trapKinds[random.Next(trapKinds.Length)];
            var tile = layout.CorridorTile(cell, other, CollegiumLabyrinth.Stride / 2);
            var device = PlaceDevice(run, gate, revision, kind, cell, tile, random);
            device.OtherSide = other;
        }
    }

    private void AddDoor(CollegiumGateRun run, EntityUid gate, int revision, (Vector2i Cell, Vector2i Other) edge,
        GateMechanismKind kind, Random random)
    {
        var (cell, other) = edge;
        var front = run.Layout.CorridorTile(cell, other, 6);
        var back = run.Layout.CorridorTile(other, cell, 6);
        var mechanism = PlaceDevice(run, gate, revision, kind, cell, front, random);
        mechanism.OtherSide = other;
        mechanism.Blocker = Spawn("MedievalCollegiumGateBarrier", BarrierCoordinates(run, mechanism));
        SpawnClue(run, run.Mechanisms[mechanism.Id], back);

        // A closed grille can shadow either control, especially at a bend.
        if (!Has(run, GateModifier.Blackout))
        {
            Spawn("MedievalGateDoorLight", At(run.Grid, front));
            Spawn("MedievalGateDoorLight", At(run.Grid, back));
        }
    }

    private static EntityCoordinates BarrierCoordinates(CollegiumGateRun run, CollegiumGateMechanismComponent mechanism) =>
        At(run.Grid, run.Layout.CorridorTile(mechanism.Cell, mechanism.OtherSide!.Value, 8));

    private CollegiumGateMechanismComponent PlaceDevice(CollegiumGateRun run, EntityUid gate, int revision,
        GateMechanismKind kind, Vector2i cell, Vector2i tile, Random random)
    {
        var prototype = kind switch
        {
            GateMechanismKind.Seal => "MedievalCollegiumGateDial",
            GateMechanismKind.Relay => "MedievalCollegiumGateRelay",
            GateMechanismKind.Cipher => "MedievalCollegiumGateCipher",
            GateMechanismKind.Shutter => "MedievalCollegiumGateShutter",
            GateMechanismKind.Alarm => "MedievalCollegiumGateAlarm",
            GateMechanismKind.Mine => "MedievalCollegiumGateMine",
            GateMechanismKind.Arc => "MedievalCollegiumGateArc",
            GateMechanismKind.Vent => "MedievalCollegiumGateHiddenVent",
            _ => "MedievalCollegiumGateTrap",
        };
        var device = Spawn(prototype, At(run.Grid, tile));
        var mechanism = Comp<CollegiumGateMechanismComponent>(device);
        mechanism.Gate = gate;
        mechanism.Revision = revision;
        mechanism.Id = run.Mechanisms.Count;
        mechanism.Cell = cell;
        var runeLimit = Has(run, GateModifier.Cryptic) ? 7 : 5;
        if (kind == GateMechanismKind.Seal)
            mechanism.Rune = random.Next(1, runeLimit);
        if (kind == GateMechanismKind.Cipher)
            mechanism.Code = [random.Next(1, runeLimit), random.Next(1, runeLimit), random.Next(1, runeLimit)];
        run.Mechanisms.Add(mechanism.Id, device);
        return mechanism;
    }

    private void SpawnClue(CollegiumGateRun run, EntityUid mechanism, Vector2i tile)
    {
        var device = Comp<CollegiumGateMechanismComponent>(mechanism);
        var prototype = device.Kind == GateMechanismKind.Cipher
            ? "MedievalCollegiumGateCipherClue" : "MedievalCollegiumGateClue";
        var clue = Spawn(prototype, At(run.Grid, tile));
        Comp<CollegiumGateClueComponent>(clue).Mechanism = mechanism;
        device.BackDial = clue;
    }

    private static bool Has(CollegiumGateRun run, GateModifier modifier) => run.Offer.Modifiers.Contains(modifier);
    private static EntityCoordinates At(EntityUid grid, Vector2i tile) => new(grid, new Vector2(tile.X + 0.5f, tile.Y + 0.5f));
    private static EntityCoordinates Room(CollegiumGateRun run, Vector2i cell) => At(run.Grid, CollegiumLabyrinth.Center(cell));
}
