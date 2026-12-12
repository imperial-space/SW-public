using System.Collections.Generic;
using System.Numerics;
using Content.Shared.Imperial.Medieval.Sectors;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.Server.Imperial.Medieval.Sectors;

public sealed class MedievalSectorSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public bool TryGetEntitySector(EntityUid uid, out int sectorId, out string sectorName)
    {
        sectorId = 0;
        sectorName = string.Empty;

        if (!TryComp<TransformComponent>(uid, out var xform))
            return false;

        if (xform.GridUid is { } gridUid && TryComp<MedievalSectorComponent>(gridUid, out var gridSector))
        {
            sectorId = gridSector.SectorId;
            sectorName = gridSector.Name;
            return true;
        }

        if (xform.MapUid is { } mapUid && TryComp<MedievalSectorComponent>(mapUid, out var mapSector))
        {
            sectorId = mapSector.SectorId;
            sectorName = mapSector.Name;
            return true;
        }

        return false;
    }

    public bool TryGetSectorName(int sectorId, out string sectorName)
    {
        var query = EntityQueryEnumerator<MedievalSectorComponent>();
        while (query.MoveNext(out _, out var comp))
        {
            if (comp.SectorId != sectorId)
                continue;

            sectorName = comp.Name;
            return true;
        }

        sectorName = string.Empty;
        return false;
    }

    public string GetLocalizedSectorName(EntityUid uid)
    {
        return TryGetEntitySector(uid, out _, out var name) && !string.IsNullOrEmpty(name)
            ? Loc.GetString(name)
            : Loc.GetString("medieval-sector-unknown");
    }

    public bool TryGetNextPortalTowardsSector(EntityUid actor, int targetSectorId, out EntityUid portalUid)
    {
        portalUid = default;

        if (!TryComp<TransformComponent>(actor, out var actorXform))
            return false;

        if (!TryGetEntitySector(actor, out var startSectorId, out _))
            return false;

        if (startSectorId == targetSectorId)
            return false;

        var adjacency = new Dictionary<int, HashSet<int>>();
        var localPortals = new List<(EntityUid Uid, int TargetSectorId, Vector2 Pos)>();

        var query = EntityQueryEnumerator<MedievalSectorPortalComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var portal, out var xform))
        {
            if (TerminatingOrDeleted(uid))
                continue;

            if (!TryGetEntitySector(uid, out var portalSectorId, out _))
                continue;

            if (!adjacency.TryGetValue(portalSectorId, out var neighbors))
            {
                neighbors = new HashSet<int>();
                adjacency[portalSectorId] = neighbors;
            }

            neighbors.Add(portal.TargetSectorId);

            if (xform.MapID == actorXform.MapID)
            {
                localPortals.Add((uid, portal.TargetSectorId, _transform.GetWorldPosition(xform)));
            }
        }

        if (!TryFindFirstHop(adjacency, startSectorId, targetSectorId, out var nextSectorId))
            return false;

        var actorPos = _transform.GetWorldPosition(actorXform);
        var bestDistSq = float.MaxValue;
        var found = false;

        foreach (var candidate in localPortals)
        {
            if (candidate.TargetSectorId != nextSectorId)
                continue;

            var distSq = Vector2.DistanceSquared(actorPos, candidate.Pos);
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                portalUid = candidate.Uid;
                found = true;
            }
        }

        return found;
    }

    private static bool TryFindFirstHop(
        Dictionary<int, HashSet<int>> adjacency,
        int startSectorId,
        int targetSectorId,
        out int firstHopSectorId)
    {
        firstHopSectorId = 0;

        var queue = new Queue<int>();
        var firstHop = new Dictionary<int, int>();

        queue.Enqueue(startSectorId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();

            if (!adjacency.TryGetValue(current, out var neighbors))
                continue;

            foreach (var next in neighbors)
            {
                if (next == startSectorId || firstHop.ContainsKey(next))
                    continue;

                var hop = current == startSectorId ? next : firstHop[current];
                firstHop[next] = hop;

                if (next == targetSectorId)
                {
                    firstHopSectorId = hop;
                    return true;
                }

                queue.Enqueue(next);
            }
        }

        return false;
    }
}
