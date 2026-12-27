using System.Linq;
using System.Numerics;
using Robust.Shared.Map;

namespace Content.Server.Imperial.Medieval.LastBells;

/// <summary>
/// One search per guide request, shared by every destination. Distances within a sector
/// are estimates. Track individual exits because the same two maps may have many links.
/// </summary>
internal sealed class RescueRoutes(MapCoordinates origin, Func<IEnumerable<RescueRoutes.Passage>> passages)
{
    internal enum PassageMethod : byte { Walk, Click, Ascend, CityLift }
    internal readonly record struct Passage(MapCoordinates Entry, MapCoordinates Exit, PassageMethod Method);
    internal readonly record struct Route(MapCoordinates Waypoint, PassageMethod Method, int Crossings, float Cost);

    private const float CrossingCost = 12f;
    private Dictionary<MapCoordinates, Route>? _reachable;
    internal MapCoordinates Origin => origin;

    internal Route? To(MapCoordinates target)
    {
        if (target.MapId == MapId.Nullspace || origin.MapId == MapId.Nullspace)
            return null;
        if (origin.MapId == target.MapId)
            return new Route(target, PassageMethod.Walk, 0, Vector2.Distance(origin.Position, target.Position));

        _reachable ??= Explore();
        Route? best = null;
        foreach (var (position, route) in _reachable)
        {
            if (position.MapId != target.MapId)
                continue;
            var cost = route.Cost + Vector2.Distance(position.Position, target.Position);
            if (best == null || cost < best.Value.Cost)
                best = route with { Cost = cost };
        }
        return best;
    }

    private Dictionary<MapCoordinates, Route> Explore()
    {
        var links = passages().ToLookup(p => p.Entry.MapId);
        var reached = new Dictionary<MapCoordinates, Route> { [origin] = new(origin, PassageMethod.Walk, 0, 0) };
        var queue = new PriorityQueue<MapCoordinates, float>();
        queue.Enqueue(origin, 0);
        while (queue.TryDequeue(out var position, out var cost))
        {
            var current = reached[position];
            if (cost > current.Cost)
                continue;
            foreach (var link in links[position.MapId])
            {
                var next = cost + Vector2.Distance(position.Position, link.Entry.Position) + CrossingCost;
                if (reached.TryGetValue(link.Exit, out var previous) && previous.Cost <= next)
                    continue;
                reached[link.Exit] = current.Crossings == 0
                    ? new Route(link.Entry, link.Method, 1, next)
                    : current with { Crossings = current.Crossings + 1, Cost = next };
                queue.Enqueue(link.Exit, next);
            }
        }
        return reached;
    }
}
