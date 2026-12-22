using Content.Shared.Explosion;
using Content.Shared.Imperial.Medieval.Boss;
using Robust.Shared.Map;

namespace Content.Server.Explosion.EntitySystems;

public sealed partial class ExplosionSystem
{
    private bool TryCombineQueuedExplosion(MapCoordinates epicenter, ExplosionPrototype type, float totalIntensity,
        EntityUid? cause, SharedBossArenaRulesSystem.SpellSource? arenaSource)
    {
        if (!type.CanCombine)
            return false;

        foreach (var queued in _queuedExplosions)
        {
            if (!queued.AllowCombine || queued.Proto.ID != type.ID)
                continue;

            if (queued.ArenaSource != arenaSource || queued.Epicenter.MapId != epicenter.MapId)
                continue;

            var maxDistanceSquared = queued.Proto.MaxCombineDistance * queued.Proto.MaxCombineDistance;
            var offset = queued.Epicenter.Position - epicenter.Position;
            if (offset.LengthSquared() > maxDistanceSquared)
                continue;

            queued.TotalIntensity += totalIntensity;
            queued.Predictions.AddRange(CapturePrediction(cause)); // Combining retains every shot identity.
            return true;
        }

        return false;
    }
}

public sealed partial class QueuedExplosion
{
    public bool AllowCombine;
}
