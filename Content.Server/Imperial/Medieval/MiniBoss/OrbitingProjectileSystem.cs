using System.Numerics;
using Content.Shared.Imperial.Medieval.Additions;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.RotatingProjectiles;

public sealed class OrbitingProjectileSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly ReleasedProjectileSystem _released = default!;

    // Refresh velocity/rotation every tick to keep the orbit smooth.
    // Dirty is applied by SetLinearVelocity (physics) so we don't call it manually.
    private const int VelocityRefreshTicks = 1;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<OrbitingProjectileComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<OrbitingProjectileComponent> ent, ref MapInitEvent args)
    {
        var comp = ent.Comp;
        comp.CurrentAngle = comp.StartAngle ?? _random.NextFloat(0f, MathF.PI * 2f);

        if (comp.Center is { } center && !Deleted(center))
        {
            var centerPos = _transform.GetWorldPosition(center);
            comp.LastCenterPos = centerPos;
            comp.HasLastCenterPos = true;
            comp.SmoothedCenterPos = centerPos;
            comp.HasSmoothedCenter = true;
        }
    }

    public void InitializeOrbit(
        EntityUid proj,
        EntityUid center,
        float radius,
        float angularSpeed,
        float startAngle,
        bool despawnWithCenter,
        float maxCenterStepPerTick,
        float spawnDuration,
        Vector2 spawnStartPos,
        float centerFollowLerp)
    {
        var orbit = EnsureComp<OrbitingProjectileComponent>(proj);
        orbit.Center = center;
        orbit.Radius = radius;
        orbit.AngularSpeed = angularSpeed;
        orbit.StartAngle = startAngle;
        orbit.DespawnWithCenter = despawnWithCenter;
        orbit.MaxCenterStepPerTick = maxCenterStepPerTick;
        orbit.SpawnDuration = spawnDuration;
        orbit.SpawnStartPos = spawnStartPos;
        orbit.CenterFollowLerp = Math.Clamp(centerFollowLerp, 0f, 1f);

        orbit.CurrentAngle = startAngle;
        orbit.SpawnElapsed = 0f;
        orbit.HasSmoothedCenter = false;
        orbit.HasLastCenterPos = false;
        orbit.VelocityRefreshCounter = 0;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<OrbitingProjectileComponent, TransformComponent, PhysicsComponent>();

        while (query.MoveNext(out var uid, out var comp, out var xform, out var physics))
        {
            if (comp.Center is not { } center || Deleted(center))
            {
                if (comp.DespawnWithCenter)
                    QueueDel(uid);
                continue;
            }

            var centerXform = Transform(center);
            var realCenterPos = _transform.GetWorldPosition(centerXform);

            if (comp.MaxCenterStepPerTick > 0f && comp.HasLastCenterPos)
            {
                var step = (realCenterPos - comp.LastCenterPos).Length();
                if (step > comp.MaxCenterStepPerTick)
                {
                    ReleaseProjectile(uid, comp);
                    continue;
                }
            }

            comp.LastCenterPos = realCenterPos;
            comp.HasLastCenterPos = true;

            if (!comp.HasSmoothedCenter)
            {
                comp.SmoothedCenterPos = realCenterPos;
                comp.HasSmoothedCenter = true;
            }
            else
            {
                var follow = 1f - MathF.Exp(-Math.Clamp(comp.CenterFollowLerp, 0f, 1f) * 10f * frameTime);
                comp.SmoothedCenterPos = Vector2.Lerp(comp.SmoothedCenterPos, realCenterPos, follow);
            }

            comp.CurrentAngle += comp.AngularSpeed * frameTime;

            var orbitDir = new Vector2(MathF.Cos(comp.CurrentAngle), MathF.Sin(comp.CurrentAngle));
            var orbitPos = comp.SmoothedCenterPos + orbitDir * comp.Radius;

            var tangent = new Vector2(-MathF.Sin(comp.CurrentAngle), MathF.Cos(comp.CurrentAngle))
                          * comp.AngularSpeed * comp.Radius;

            Vector2 finalPos;
            Vector2 targetVelocity;

            if (comp.SpawnElapsed < comp.SpawnDuration && comp.SpawnDuration > 0f)
            {
                comp.SpawnElapsed += frameTime;
                var t = Math.Clamp(comp.SpawnElapsed / comp.SpawnDuration, 0f, 1f);
                var eased = EaseOutCubic(t);
                finalPos = Vector2.Lerp(comp.SpawnStartPos, orbitPos, eased);

                var outward = orbitPos - comp.SpawnStartPos;
                if (outward.LengthSquared() > 0.0001f)
                    outward = Vector2.Normalize(outward);

                var blend = Vector2.Lerp(outward, tangent, eased);
                targetVelocity = blend;
            }
            else
            {
                finalPos = orbitPos;
                targetVelocity = tangent;
            }

            // Position every tick — makes the orbit move. No manual Dirty;
            // the physics update below will dirty the transform via SetLinearVelocity.
            _transform.SetWorldPosition(uid, finalPos);

            comp.VelocityRefreshCounter++;
            if (comp.VelocityRefreshCounter >= VelocityRefreshTicks)
            {
                comp.VelocityRefreshCounter = 0;

                _physics.SetLinearVelocity(uid, targetVelocity, body: physics);

                if (targetVelocity.LengthSquared() > 0.0001f)
                    _transform.SetWorldRotation(uid, targetVelocity.ToWorldAngle());
            }
        }
    }

    private static float EaseOutCubic(float t)
    {
        var inv = 1f - t;
        return 1f - inv * inv * inv;
    }

    private void ReleaseProjectile(EntityUid uid, OrbitingProjectileComponent comp)
    {
        var tangent = new Vector2(-MathF.Sin(comp.CurrentAngle), MathF.Cos(comp.CurrentAngle))
                      * comp.AngularSpeed * comp.Radius;

        float remaining = 0f;
        if (TryComp<MedievalTimedDespawnComponent>(uid, out var despawn))
            remaining = despawn.Lifetime;

        RemComp<OrbitingProjectileComponent>(uid);
        _released.Release(uid, tangent, remaining);
    }
}