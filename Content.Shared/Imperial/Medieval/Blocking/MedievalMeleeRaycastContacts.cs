using System.Numerics;

namespace Content.Shared.Imperial.Medieval.Blocking;

/// <summary>Contact paths that may close when a defense is confirmed for the hit.</summary>
public sealed class MedievalMeleeRaycastContacts
{
    public readonly HashSet<EntityUid> Targets = new();
    public readonly Dictionary<EntityUid, EntityUid?> ParryWeapons = new();

    public readonly Dictionary<EntityUid, MedievalBlockContact> Blocks = new();

    // Transient geometry collected during one cast; discarded before confirmation.
    internal readonly Dictionary<EntityUid, (Vector2? Center, List<Vector2> Points)> RaySamples = new();

    internal void AddRaySample(EntityUid target, Vector2? center, Vector2 point)
    {
        if (!RaySamples.TryGetValue(target, out var samples))
        {
            samples = (center, new List<Vector2>());
            RaySamples.Add(target, samples);
        }
        samples.Points.Add(point);
    }

    private readonly Dictionary<EntityUid, List<EntityUid[]>> _paths = new();

    public void Add(EntityUid target, EntityUid[]? precedingDefenses)
    {
        var isNew = Targets.Add(target);
        if (precedingDefenses == null)
        {
            _paths.Remove(target);
            return;
        }

        if (isNew)
            _paths[target] = new List<EntityUid[]> { precedingDefenses };
        else if (_paths.TryGetValue(target, out var paths))
            paths.Add(precedingDefenses);
    }

    public bool CanReach(EntityUid target, HashSet<EntityUid> defenses)
    {
        if (!_paths.TryGetValue(target, out var paths))
            return true;

        foreach (var path in paths)
        {
            if (Array.TrueForAll(path, entity => entity == target || !defenses.Contains(entity)))
                return true;
        }

        return false;
    }
}
