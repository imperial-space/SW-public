using System.Linq;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Server.Imperial.Medieval.Mine;

public sealed partial class DeepMineSystem
{
    [Dependency] private readonly IMapManager _maps = default!;
    [Dependency] private readonly SharedMapSystem _mapSystem = default!;
    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;
    [Dependency] private readonly ITileDefinitionManager _tiles = default!;
    private static readonly string[] Surfaces = ["", "Mines", "Forge", "Grove", "Forge", "Archive"];
    private static readonly string[] Loot = ["MedievalStone", "SteelOre1", "MedievalCoal", "MedievalSilverOre",
        "MedievalGoldOre", "MedievalTopaz", "MedievalFireSerdolick", "MedievalAdam", "MedievalAstrolitPiece"];

    private EntityUid Device(Level l, Vector2i pos, MineDevice kind, int index = 0)
    {
        var uid = Spawn("MedievalMine" + kind, l.At(pos));
        var device = Comp<DeepMineDeviceComponent>(uid);
        device.Kind = kind;
        device.Index = index;
        return uid;
    }

    internal EntityUid Stop(int depth)
    {
        if (depth == 0)
            return _shift.Entrance;
        if (!_shift.Levels.TryGetValue(depth, out var l))
        {
            l = Generate(depth);
            _shift.Levels.Add(depth, l);
        }
        if (!Exists(l.Board))
        {
            l.Board = Spawn("MedievalMineHeadframe", l.At(default));
            Comp<DeepMineBoardComponent>(l.Board).Depth = depth;
        }
        return l.Board;
    }

    private Level Generate(int depth)
    {
        var rng = new Random(unchecked(_shift.Seed + depth * 7919));
        var plan = new MinePlan(depth, rng.Next());
        var mapEntity = _mapSystem.CreateMap(out var map, runMapInit: false);
        try
        {
            var gravity = EnsureComp<GravityComponent>(mapEntity);
            gravity.Enabled = gravity.Inherent = true;
            Dirty(mapEntity, gravity);
            _mapSystem.SetAmbientLight(map, Color.FromHex(depth >= 4 ? "#39303D" : "#413D39"));
            var moles = new float[Atmospherics.AdjustedNumberOfGases];
            moles[(int) Gas.Oxygen] = 21.82f;
            moles[(int) Gas.Nitrogen] = 82.1f;
            _atmosphere.SetMapAtmosphere(mapEntity, false, new GasMixture(moles, Atmospherics.T20C));
            var grid = _maps.CreateGridEntity(map);
            var l = new Level(plan, map, grid.Owner);
            var rim = new HashSet<Vector2i>();
            foreach (var cell in plan.Floor)
            for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
            {
                var next = cell + new Vector2i(x, y);
                if (!plan.Floor.Contains(next))
                    rim.Add(next);
            }
            var tiles = plan.Floor.Concat(rim).Select(p =>
            {
                var variant = plan.Road.Contains(p) ? "Path" : Dist(p, default) <= 3 ? "Inlay" :
                    rng.Next(4) == 0 ? "Worn" : "";
                return (p, _tiles.GetVariantTile("MedievalGate" + Surfaces[depth] + variant, rng));
            }).ToList();
            _mapSystem.SetTiles(grid.Owner, grid.Comp, tiles);
            foreach (var p in rim)
                Spawn("MedievalGateMinesWall", l.At(p));
            foreach (var (p, ore) in plan.Deposits)
            {
                if (depth == 5 && p == plan.Heart)
                {
                    l.Heart = Device(l, p, MineDevice.Heart);
                    continue;
                }
                var visible = depth == 1 && p.X * p.X + p.Y * p.Y <= 64 && ore is MineOre.Iron or MineOre.Coal;
                PlaceRock(l, p, visible);
            }

            Spawn("MedievalGateRoomLight", l.At(default));
            Spawn("MedievalGateRoomLight", l.At(new Vector2i(0, 19)));
            Spawn("MedievalGlowStone", l.At(new Vector2i(1, 2)));
            Spawn("MedievalMineLadder", l.At(new Vector2i(0, -2)));
            if (depth == 3)
                Drop("MaterialWoodPlank1", l.At(new Vector2i(-2, 2)), 8);
            if (depth == 4)
            {
                l.Pattern = Enumerable.Range(0, 3).OrderBy(_ => rng.Next()).ToArray();
                Device(l, new Vector2i(0, 10), MineDevice.Rune, 2);
            }
            for (var i = 0; i < 2; i++)
            {
                var wing = l.Wings[i];
                var sign = MinePlan.Sign(i);
                var chamber = plan.Chambers[i];
                var side = plan.SideRooms[i];
                var other = chamber + (chamber - side);
                var boon = plan.Benefits[i];
                wing.Zone = plan.Deposits.Keys.Where(p => MinePlan.Side(p) == i)
                    .MinBy(p => Math.Abs(Math.Abs(p.X) - 9) + Math.Abs(p.Y));
                foreach (var p in new[] { chamber, side, other, new Vector2i(sign * 12, 0), new Vector2i(sign * 36, side.Y + Math.Sign(side.Y) * 2) })
                    Spawn("MedievalGatePassageLight", l.At(p));
                Spawn("MedievalMineCamp" + depth, l.At(other + new Vector2i(sign, 1)));
                Spawn("MedievalMineSupplies", l.At(side + new Vector2i(-sign, 1)));
                Drop("MaterialWoodPlank1", l.At(other), 4);
                if (boon == MineBoon.Moss)
                    foreach (var p in plan.Deposits.Keys.Where(p => MinePlan.Side(p) == i && Math.Abs(p.X) % 4 == 0 && p.Y % 4 == 0))
                        Spawn("MedievalGatePassageLight", l.At(p));
                if (boon == MineBoon.Journal)
                    Device(l, chamber + new Vector2i(0, 2), MineDevice.Journal, i);
                if (boon == MineBoon.Rails)
                    foreach (var x in new[] { 14, 15 })
                        Rubble(l, new Vector2i(sign * x, chamber.Y), true);
                wing.Sealed = true;
                var gateY = Math.Sign(side.Y) * 7;
                wing.Gate.Add(Spawn("MedievalGateMinesWall", l.At(new Vector2i(sign * 5, gateY))));
                wing.Gate.Add(Spawn("MedievalGateMinesWall", l.At(new Vector2i(sign * 4, gateY))));
                Device(l, new Vector2i(sign * 4, Math.Sign(side.Y) * 8), MineDevice.Shortcut, i);
                var risks = plan.Risks[i];
                var edge = new Vector2i(sign * 11, wing.Zone.Y);
                if (risks.Contains(MineThreat.Gas) || risks.Contains(MineThreat.Heat))
                    Device(l, edge, MineDevice.Vent, i);
                if (risks.Contains(MineThreat.Shock))
                    Device(l, edge + new Vector2i(0, Math.Sign(edge.Y)), MineDevice.Ground, i);
                if (risks.Contains(MineThreat.Web))
                    Device(l, other + new Vector2i(1, -1), MineDevice.Cocoon, i);
                if (risks.Contains(MineThreat.Ants))
                    Spawn("MedievalMineNest", l.At(wing.Zone + new Vector2i(2 * sign, 0)));
                foreach (var hazard in risks)
                    MarkZone(l, i, hazard);
                switch (depth)
                {
                    case 1 when i == Math.Abs(_shift.Seed % 2):
                        Device(l, side, MineDevice.Capstan);
                        Rubble(l, side + new Vector2i(0, -Math.Sign(side.Y)), true);
                        break;
                    case 2:
                        l.Weights[i] = Drop("MedievalMineCounterweight", l.At(side));
                        break;
                    case 3: Device(l, side, MineDevice.Sluice, i); break;
                    case 4: Device(l, side, MineDevice.Rune, i); break;
                    case 5: Device(l, side, MineDevice.Seal, i); break;
                }
            }
            _mapSystem.InitializeMap(map);
            return l;
        }
        catch
        {
            _mapSystem.DeleteMap(map);
            throw;
        }
    }

    private void PlaceRock(Level l, Vector2i p, bool vein)
    {
        var proto = vein ? "MedievalMineVein" + l.Plan.Deposits[p] :
            l.Plan.Bearing.Contains(p) ? "MedievalMineBearing" : "MedievalMineRock";
        var uid = Spawn(proto, l.At(p));
        var rock = Comp<DeepMineRockComponent>(uid);
        rock.Cell = p;
        rock.Vein = vein;
        l.Rocks[p] = uid;
    }
}
