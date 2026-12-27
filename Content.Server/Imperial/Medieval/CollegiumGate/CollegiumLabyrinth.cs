using System.Linq;
using Robust.Shared.Maths;

namespace Content.Server.Imperial.Medieval.CollegiumGate;

public sealed class CollegiumLabyrinth
{
    public const int Stride = 15;
    private readonly Dictionary<(Vector2i, Vector2i), Vector2i> _bends = new();

    private static readonly Vector2i[] Directions = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    public readonly Dictionary<Vector2i, List<Vector2i>> Passages = new();
    public readonly Vector2i Entrance;
    public readonly Vector2i Exit;
    public readonly Vector2i Key;
    public readonly List<(Vector2i Room, Vector2i Other)> Shortcuts = new();

    public CollegiumLabyrinth(int size, Random random)
    {
        // Stagger the wings while keeping at least two links between adjacent rows.
        var offsets = new int[size];
        var bend = random.Next(1, size);
        for (var y = 0; y < size; y++)
            offsets[y] = y == bend ? 1 : y == 0 ? 0 : random.Next(2);
        Entrance = new Vector2i(random.Next(size), 0);
        var visited = new HashSet<Vector2i> { Entrance };
        var path = new Stack<Vector2i>();
        var distances = new Dictionary<Vector2i, int> { [Entrance] = 0 };
        var tree = new Dictionary<Vector2i, Vector2i>();
        path.Push(Entrance);

        while (path.TryPeek(out var room))
        {
            Passages.TryAdd(room, new List<Vector2i>());
            var candidates = Directions.Select(offset => room + offset)
                .Where(cell => cell.Y >= 0 && cell.Y < size && cell.X >= offsets[cell.Y] &&
                    cell.X < offsets[cell.Y] + size && !visited.Contains(cell))
                .ToArray();
            if (candidates.Length == 0)
            {
                path.Pop();
                continue;
            }

            var next = candidates[random.Next(candidates.Length)];
            visited.Add(next);
            Passages.Add(next, new List<Vector2i>());
            Connect(room, next);
            tree.Add(next, room);
            distances.Add(next, distances[room] + 1);
            path.Push(next);
        }

        Exit = distances.MaxBy(entry => entry.Value).Key;
        var directRoute = new HashSet<Vector2i> { Exit };
        for (var room = Exit; tree.TryGetValue(room, out var previous); room = previous)
            directRoute.Add(previous);
        var branches = distances.Where(entry => !directRoute.Contains(entry.Key)).OrderByDescending(entry => entry.Value).ToArray();
        Key = branches.Length > 0
            ? branches[random.Next(Math.Min(3, branches.Length))].Key
            : distances.Where(entry => entry.Key != Entrance && entry.Key != Exit).MaxBy(entry => entry.Value).Key;

        var loops = from room in Passages.Keys
            from offset in Directions.Take(1).Append(new Vector2i(0, 1))
            let next = room + offset
            where Passages.ContainsKey(next) && !Passages[room].Contains(next)
            select (room, next);
        Shortcuts.AddRange(loops.OrderBy(_ => random.Next()).Take(size - 1));
        foreach (var (room, next) in Shortcuts)
            Connect(room, next);

        foreach (var (cell, neighbors) in Passages)
        foreach (var other in neighbors)
        {
            if (_bends.ContainsKey((cell, other)))
                continue;
            var shift = random.Next(-2, 3);
            _bends[(cell, other)] = _bends[(other, cell)] = cell.X == other.X
                ? new Vector2i(shift, 0) : new Vector2i(0, shift);
        }
    }

    // Both halves use the same world-space offset across the cell boundary.
    public Vector2i CorridorTile(Vector2i from, Vector2i to, int distance) =>
        Center(from) + (to - from) * distance +
        (distance is >= 6 and <= Stride - 6 ? _bends[(from, to)] : Vector2i.Zero);

    public IEnumerable<Vector2i> HalfCorridor(Vector2i from, Vector2i to)
    {
        for (var i = 1; i <= Stride / 2; i++)
        {
            var tile = CorridorTile(from, to, i);
            yield return tile;
            if (i != 5)
                continue;

            var bend = _bends[(from, to)];
            var step = new Vector2i(Math.Sign(bend.X), Math.Sign(bend.Y));
            for (var offset = step; offset != bend + step; offset += step)
                yield return tile + offset;
        }
    }

    public Vector2i? FindNextStep(Vector2i start, Vector2i destination, IReadOnlySet<Vector2i> discovered,
        Func<Vector2i, Vector2i, bool> isBlocked)
    {
        if (start == destination)
            return start;
        if (!Passages.ContainsKey(start) || !discovered.Contains(destination))
            return null;

        var visited = new HashSet<Vector2i> { start };
        var frontier = new Queue<(Vector2i Room, Vector2i? FirstStep)>();
        frontier.Enqueue((start, null));
        while (frontier.TryDequeue(out var route))
        {
            foreach (var next in Passages[route.Room])
            {
                if (!discovered.Contains(next) || isBlocked(route.Room, next) || !visited.Add(next))
                    continue;

                var first = route.FirstStep ?? next;
                if (next == destination)
                    return first;

                frontier.Enqueue((next, first));
            }
        }

        return null;
    }

    private void Connect(Vector2i first, Vector2i second)
    {
        Passages[first].Add(second);
        Passages[second].Add(first);
    }

    public static Vector2i Center(Vector2i cell) => cell * Stride + new Vector2i(Stride / 2, Stride / 2);

    public static Vector2i Cell(Vector2i tile) => new(tile.X / Stride, tile.Y / Stride);
}
