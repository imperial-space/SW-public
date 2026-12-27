using System.Linq;
using Robust.Shared.Maths;

namespace Content.Server.Imperial.Medieval.Mine;

public enum MineOre : byte { Stone, Iron, Coal, Silver, Gold, Topaz, Serd, Adam, Astrolit }
public enum MineBoon : byte { Seam, Timber, Echo, Rails, Moss, Journal }
public enum MineThreat : byte { Gas, Hollow, Water, Ants, Web, FalseEcho, Shock, Heat }

/// Layout and deposits are rolled once per shift, independently of the order of excavation.
public sealed class MinePlan
{
    private static readonly int[][] Quotas =
    [
        [50,23,19,3,2,3,0,0,0],
        [50,14,30,3,1,1,1,0,0],
        [56,12,11,10,6,4,1,0,0],
        [63,8,9,3,2,5,7,3,0],
        [74,5,6,2,2,1,2,5,3],
    ];
    public static readonly MineOre[] Primary = [MineOre.Stone, MineOre.Iron, MineOre.Coal, MineOre.Silver, MineOre.Serd, MineOre.Adam];
    public readonly int Depth;
    public readonly HashSet<Vector2i> Floor = new();
    public readonly HashSet<Vector2i> Road = new();
    public readonly Dictionary<Vector2i, MineOre> Deposits = new();
    public readonly HashSet<Vector2i> Bearing = new();
    public readonly MineBoon[] Benefits;
    public readonly List<MineThreat>[] Risks = [new(), new()];
    public readonly Vector2i[] Chambers = new Vector2i[2];
    public readonly Vector2i[] SideRooms = new Vector2i[2];
    public readonly Vector2i Heart;
    public static int Side(Vector2i p) => p.X < 0 ? 0 : 1;
    public static int Sign(int side) => side == 0 ? -1 : 1;
    public static int[] Budget(int depth) => (int[]) Quotas[depth - 1].Clone();

    public MinePlan(int depth, int seed)
    {
        Depth = depth;
        var rng = new Random(seed);
        Benefits = Enum.GetValues<MineBoon>().Where(b => depth < 5 || b != MineBoon.Seam)
            .OrderBy(_ => rng.Next()).Take(2).ToArray();
        var harder = rng.Next(2);
        var cells = new HashSet<Vector2i>[] { new(), new() };
        Rect(Floor, 0, 0, 5, 6);
        for (var side = 0; side < 2; side++)
        {
            var direction = Sign(side);
            var risks = Risks[side];
            var count = depth == 1 ? 0 : depth >= 4 && harder == side ? 2 : 1;
            foreach (var t in Enum.GetValues<MineThreat>().OrderBy(_ => rng.Next()))
            {
                if (risks.Count == count)
                    break;
                if (depth < 3 && t == MineThreat.Water || depth < 4 && t is MineThreat.Shock or MineThreat.Heat)
                    continue;
                if (risks.Any(other => !Compatible(other, t)))
                    continue;
                risks.Add(t);
            }

            // Two irregular loops join a three-wide cart road. The working faces are never on the road.
            var end = rng.Next(22, 27);
            var bend = rng.Next(-1, 2);
            var skew = rng.Next(2) == 0 ? 1 : -1;
            for (var x = 0; x <= end; x++)
            {
                var y = x < 5 ? 0 : bend;
                Rect(Road, direction * x, y, 1, 1);
                var edge = x > 15 ? 1 : 0;
                Rect(Floor, direction * x, y + skew * (10 + edge), 1, 1);
                Rect(Floor, direction * x, y - skew * (10 - edge), 1, 1);
            }
            foreach (var x in new[] { 4, 12, end })
                Rect(Floor, x * direction, bend, 1, 11);
            Chambers[side] = new Vector2i(direction * end, bend);
            SideRooms[side] = Chambers[side] + new Vector2i(0, skew * 9);
            foreach (var center in new[] { Chambers[side], SideRooms[side], Chambers[side] - new Vector2i(0, skew * 9) })
            {
                var radius = rng.Next(4, 6);
                for (var dx = -4; dx <= 4; dx++)
                for (var dy = -4; dy <= 4; dy++)
                    if (Math.Abs(dx) + Math.Abs(dy) <= radius)
                        Floor.Add(center + new Vector2i(dx, dy));
            }

            // The survey galleries must reach even a 45-tile return objective.
            for (var x = end; x <= 46; x++)
            {
                var y = SideRooms[side].Y + (x > 34 ? skew * 2 : 0);
                Rect(Floor, direction * x, y, 1, 1);
            }
            Rect(Floor, direction * 46, SideRooms[side].Y + skew * 2, 2, 2);

            for (var vein = 0; vein < 2; vein++)
            {
                var start = vein == 0 ? 6 : rng.Next(14, 17);
                var y = (vein == 0 ? skew : -skew) * 5 + bend;
                Rect(cells[side], direction * (start + 2), y, 2, 2);
                Rect(Floor, direction * (start + 2), y, 3, 3);
            }
            Floor.UnionWith(cells[side]);
            foreach (var pos in cells[side].OrderBy(_ => rng.Next()).Take(3))
                Bearing.Add(pos);
        }
        Floor.UnionWith(Road);
        Rect(Floor, 0, 0, 3, 11);
        // Keep battle summons clear of the landing, the emergency ladder and the wagon road.
        Rect(Floor, 0, 13, 1, 3);
        Rect(Floor, 0, 19, 4, 4);
        var budget = Budget(depth);
        var rich = Array.IndexOf(Benefits, MineBoon.Seam);
        var bonus = rich >= 0;
        if (rich < 0)
            rich = rng.Next(2);
        var main = (int) Primary[depth];
        var share = Math.Min(budget[main] * 3 / 4, (int) Math.Round(budget[main] * 0.65) + (bonus ? 5 : 0));
        if (depth == 1)
        {
            foreach (var i in new[] { 0, 1 })
            {
                var point = cells[i].MinBy(p => p.X * p.X + p.Y * p.Y);
                var ore = i == rich ? MineOre.Iron : MineOre.Coal;
                Put(i, point, ore);
                if (i == rich)
                    share--;
            }
        }
        Place(rich, Primary[depth], share);
        Place(1 - rich, Primary[depth], budget[main]);
        foreach (var ore in Enum.GetValues<MineOre>().Skip(1).OrderBy(_ => rng.Next()))
        {
            var total = budget[(int) ore];
            var first = Math.Clamp(total / 2 + rng.Next(2), Math.Max(0, total - cells[1].Count), Math.Min(total, cells[0].Count));
            Place(0, ore, first);
            Place(1, ore, total - first);
        }
        for (var i = 0; i < 2; i++)
            foreach (var p in cells[i].ToArray())
                Put(i, p, MineOre.Stone);
        if (depth == 5)
        {
            // Reserve a star in each observation chamber, swapping the former host rock.
            var stars = Deposits.Where(pair => pair.Value == MineOre.Astrolit).Select(pair => pair.Key).ToArray();
            Heart = stars[0];
            for (var i = 0; i < 2; i++)
            {
                var old = stars[i + 1];
                var slot = SideRooms[i] + new Vector2i(0, 1);
                Deposits.Remove(old);
                Bearing.Remove(old);
                if (Side(slot) != Side(old))
                {
                    var swap = Deposits.First(p => Side(p.Key) == i && p.Value == MineOre.Stone).Key;
                    Deposits.Remove(swap);
                    Bearing.Remove(swap);
                    Deposits[old] = MineOre.Stone;
                }
                Deposits[slot] = MineOre.Astrolit;
            }
        }

        void Put(int side, Vector2i p, MineOre ore)
        {
            cells[side].Remove(p);
            Deposits.Add(p, ore);
            budget[(int) ore]--;
        }

        void Place(int side, MineOre ore, int left)
        {
            var free = cells[side];
            while (left > 0)
            {
                var p = free.ElementAt(rng.Next(free.Count));
                var size = Math.Min(left, ore is MineOre.Coal or MineOre.Iron ? rng.Next(3, 8) : rng.Next(1, 4));
                for (var n = 0; n < size; n++)
                {
                    Put(side, p, ore);
                    left--;
                    var adjacent = free.Where(q => Math.Abs(q.X - p.X) + Math.Abs(q.Y - p.Y) == 1).ToArray();
                    if (adjacent.Length == 0)
                        break;
                    p = adjacent[rng.Next(adjacent.Length)];
                }
            }
        }
    }

    private static void Rect(HashSet<Vector2i> set, int x, int y, int w, int h)
    {
        for (var a = -w; a <= w; a++)
        for (var b = -h; b <= h; b++)
            set.Add(new Vector2i(x + a, y + b));
    }

    public static bool Compatible(MineThreat a, MineThreat b)
    {
        if (a > b)
            (a, b) = (b, a);
        return (a, b) switch
        {
            (MineThreat.Gas, MineThreat.Heat or MineThreat.Shock) => false,
            (MineThreat.Water, MineThreat.Shock) => false,
            (MineThreat.Ants, MineThreat.Web) => false,
            _ => a != b,
        };
    }
}
