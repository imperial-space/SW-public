using System.Numerics;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Spawns medieval critical mass effects at random positions around the arena center while the third ifrit phase is alive.
/// </summary>
public sealed class IfritPhase3HazardSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<IfritPhase3HazardComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            if (_mobState.IsDead(uid))
                continue;

            if (component.NextSpawnTime is not { } nextSpawn)
            {
                component.NextSpawnTime = now + TimeSpan.FromSeconds(MathF.Max(0f, component.InitialDelay));
                continue;
            }

            if (now < nextSpawn)
                continue;

            var variance = MathF.Max(0f, component.IntervalVariance);
            var nextInterval = component.Interval + _random.NextFloat(-variance, variance);
            component.NextSpawnTime = now + TimeSpan.FromSeconds(MathF.Max(component.MinInterval, nextInterval));

            var center = GetArenaCenter(uid);
            var radius = MathF.Max(0f, component.Radius);
            var distance = MathF.Sqrt(_random.NextFloat()) * radius;
            var angle = _random.NextFloat(MathF.PI * 2f);
            var offset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * distance;
            Spawn(component.EffectPrototype, new MapCoordinates(center.Position + offset, center.MapId));
        }
    }

    private MapCoordinates GetArenaCenter(EntityUid uid)
    {
        if (TryComp<BossPhaseMobComponent>(uid, out var phaseMob) &&
            Exists(phaseMob.Encounter) &&
            TryComp<BossPhaseEncounterComponent>(phaseMob.Encounter, out var encounter))
        {
            return encounter.Center;
        }

        return _transform.GetMapCoordinates(uid);
    }
}
