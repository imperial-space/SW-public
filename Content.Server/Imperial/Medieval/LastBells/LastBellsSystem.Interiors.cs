using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private void PrepareInterior(EntityUid mapEntity, MapId map, Color light)
    {
        var gravity = EnsureComp<GravityComponent>(mapEntity);
        gravity.Enabled = gravity.Inherent = true;
        Dirty(mapEntity, gravity);
        _mapSystem.SetAmbientLight(map, light);
        var air = new float[Atmospherics.AdjustedNumberOfGases];
        air[(int) Gas.Oxygen] = 21.82f;
        air[(int) Gas.Nitrogen] = 82.1f;
        _atmosphere.SetMapAtmosphere(mapEntity, false, new GasMixture(air, Atmospherics.T20C));
    }

    // S marks the origin. Wrap the entire cutout, including inside corners, in solid walls.
    private Dictionary<Vector2i, char> LayInterior(Entity<MapGridComponent> grid, string surface,
        string[] layout, Random random)
    {
        var y0 = Array.FindIndex(layout, line => line.Contains('S'));
        var x0 = layout[y0].IndexOf('S');
        var floor = new Dictionary<Vector2i, char>();
        var edge = new HashSet<Vector2i>();
        for (var row = 0; row < layout.Length; row++)
        for (var column = 0; column < layout[row].Length; column++)
        {
            var cell = layout[row][column];
            if (cell == '-')
                continue;
            var point = new Vector2i(column - x0, y0 - row);
            floor.Add(point, cell);
            for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
                edge.Add(point + new Vector2i(x, y));
        }

        edge.ExceptWith(floor.Keys);
        var prefix = "MedievalGate" + surface;
        var tiles = new List<(Vector2i, Tile)>();
        foreach (var (point, cell) in floor)
        {
            var variant = cell switch
            {
                '=' or 'S' or 'E' => "Path",
                '@' or 'a' or 'b' or 'c' or 'd' => "Inlay",
                _ => random.Next(5) == 0 ? "Worn" : "",
            };
            tiles.Add((point, _tiles.GetVariantTile(prefix + variant, random)));
        }
        foreach (var point in edge)
            tiles.Add((point, _tiles.GetVariantTile(prefix, random)));
        _mapSystem.SetTiles(grid.Owner, grid.Comp, tiles);
        foreach (var point in edge)
            Spawn(prefix + "Wall", new EntityCoordinates(grid.Owner, point.X + 0.5f, point.Y + 0.5f));
        return floor;
    }
}
