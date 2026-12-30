using System.Numerics;
using Content.Shared.Imperial.Medieval.Additions;
using Content.Shared.Mobs.Systems;
using Content.Shared.Projectiles;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.RotatingProjectiles;

public sealed class RotatingProjectileSpawnerSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly OrbitingProjectileSystem _orbiting = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RotatingProjectileSpawnerComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<RotatingProjectileSpawnerComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnMapInit(Entity<RotatingProjectileSpawnerComponent> ent, ref MapInitEvent args)
    {
        var comp = ent.Comp;
        comp.LayerStates.Clear();
        comp.SpawnedProjectiles.Clear();

        var now = _timing.CurTime;

        for (var i = 0; i < comp.Layers.Count; i++)
        {
            var layer = comp.Layers[i];
            var interval = GetRandomInterval(layer);
            var initial = layer.InitialDelay
                          + TimeSpan.FromTicks((long) (_random.NextFloat() * interval.Ticks))
                          + interval;

            comp.LayerStates[i] = new OrbitLayerState
            {
                NextSpawn = now + initial,
                AliveCount = 0,
            };
        }
    }

    private void OnShutdown(Entity<RotatingProjectileSpawnerComponent> ent, ref ComponentShutdown args)
    {
        // Spread deletion over a few ticks to avoid a despawn spike.
        var delay = TimeSpan.Zero;
        foreach (var (proj, _) in ent.Comp.SpawnedProjectiles)
        {
            if (Deleted(proj))
                continue;

            var target = proj;
            Timer.Spawn(delay, () => QueueDel(target));
            delay += TimeSpan.FromMilliseconds(16);
        }
        ent.Comp.SpawnedProjectiles.Clear();
        ent.Comp.LayerStates.Clear();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<RotatingProjectileSpawnerComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (comp.RequireAlive && !_mobState.IsAlive(uid))
                continue;

            // Recompute alive counts per layer and prune dead entries.
            RecomputeAliveCounts(comp);

            for (var i = 0; i < comp.Layers.Count; i++)
            {
                if (!comp.LayerStates.TryGetValue(i, out var state))
                {
                    state = new OrbitLayerState { NextSpawn = now };
                    comp.LayerStates[i] = state;
                }

                if (state.NextSpawn > now)
                    continue;

                var layer = comp.Layers[i];

                // Schedule the next spawn BEFORE spawning so a failed spawn doesn't stall the layer.
                state.NextSpawn = now + GetRandomInterval(layer);

                if (layer.MaxAliveProjectiles > 0 && state.AliveCount >= layer.MaxAliveProjectiles)
                    continue;

                if (layer.SpawnSound != null)
                    _audio.PlayPvs(layer.SpawnSound, uid);

                if (!string.IsNullOrEmpty(layer.SpawnEffect))
                    Spawn(layer.SpawnEffect, Transform(uid).Coordinates);

                var perSpawn = Math.Max(1, layer.ProjectilesPerSpawn);
                var layerMax = layer.MaxAliveProjectiles > 0 ? layer.MaxAliveProjectiles : int.MaxValue;

                for (var p = 0; p < perSpawn; p++)
                {
                    if (state.AliveCount >= layerMax)
                        break;

                    var proj = SpawnProjectile(uid, comp, layer, xform, p, perSpawn);
                    if (proj is { } spawned)
                    {
                        comp.SpawnedProjectiles.Add((spawned, i));
                        state.AliveCount++;
                    }
                }
            }
        }
    }

    private void RecomputeAliveCounts(RotatingProjectileSpawnerComponent comp)
    {
        foreach (var state in comp.LayerStates.Values)
            state.AliveCount = 0;

        for (var i = comp.SpawnedProjectiles.Count - 1; i >= 0; i--)
        {
            var (proj, layerIndex) = comp.SpawnedProjectiles[i];

            if (Deleted(proj))
            {
                comp.SpawnedProjectiles.RemoveAt(i);
                continue;
            }

            if (comp.LayerStates.TryGetValue(layerIndex, out var state))
                state.AliveCount++;
        }
    }

    private EntityUid? SpawnProjectile(
        EntityUid owner,
        RotatingProjectileSpawnerComponent comp,
        OrbitLayer layer,
        TransformComponent xform,
        int index,
        int total)
    {
        var ownerPos = _transform.GetWorldPosition(xform);
        var ownerRot = _transform.GetWorldRotation(xform);

        var radius = _random.NextFloat(layer.MinRadius, layer.MaxRadius);

        float angle;
        if (layer.RandomizeAngles)
        {
            angle = _random.NextFloat(0f, MathF.PI * 2f);
        }
        else
        {
            angle = MathF.PI * 2f * index / total;
        }

        angle += (float) ownerRot.Theta;

        var offset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
        var spawnPos = ownerPos + offset;

        var mapCoords = new MapCoordinates(spawnPos, xform.MapID);
        var spawnCoords = _transform.ToCoordinates(mapCoords);

        var proj = Spawn(layer.ProjectilePrototype, spawnCoords);

        if (!HasComp<ProjectileComponent>(proj))
        {
            Log.Error($"Projectile prototype {layer.ProjectilePrototype} has no ProjectileComponent; aborting spawn.");
            QueueDel(proj);
            return null;
        }

        if (!TryComp<PhysicsComponent>(proj, out var physics))
        {
            Log.Error($"Projectile prototype {layer.ProjectilePrototype} has no PhysicsComponent; aborting spawn.");
            QueueDel(proj);
            return null;
        }

        var speed = _random.NextFloat(layer.MinSpeed, layer.MaxSpeed);
        var angularSpeed = speed / MathF.Max(radius, 0.01f) * Math.Sign(layer.Direction);

        // Spawn slightly offset from the center so the projectile doesn't instantly
        // collide with the owner's hitbox.
        var startPos = ownerPos + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * 0.15f;

        if (TryComp<ProjectileComponent>(proj, out var projectile))
        {
            projectile.Shooter = owner;
            projectile.IgnoreShooter = true;
        }

        _orbiting.InitializeOrbit(
            proj,
            owner,
            radius,
            angularSpeed,
            angle,
            despawnWithCenter: true,
            maxCenterStepPerTick: comp.MaxCenterStepPerTick,
            spawnDuration: comp.SpawnDuration,
            spawnStartPos: startPos,
            centerFollowLerp: comp.CenterFollowLerp);

        _transform.SetWorldPosition(proj, startPos);

        if (layer.ProjectileLifetime > TimeSpan.Zero)
        {
            var jitter = _random.NextFloat(0.9f, 1.1f);
            var despawn = EnsureComp<MedievalTimedDespawnComponent>(proj);
            despawn.Lifetime = (float) layer.ProjectileLifetime.TotalSeconds * jitter;
            despawn.OriginalLifeTime = despawn.Lifetime;
        }

        return proj;
    }

    private TimeSpan GetRandomInterval(OrbitLayer layer)
    {
        var min = layer.MinSpawnInterval;
        var max = layer.MaxSpawnInterval;

        if (max <= min)
            return min;

        var ms = _random.Next((int) min.TotalMilliseconds, (int) max.TotalMilliseconds);
        return TimeSpan.FromMilliseconds(ms);
    }
}