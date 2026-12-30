using System.Numerics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.RotatingProjectiles;

public sealed class ReleasedProjectileSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;

    /// <summary>
    /// Switches an entity to straight-line movement handled by this system.
    /// Called by other systems so they don't need write access to the component.
    /// </summary>
    public void Release(EntityUid uid, Vector2 velocity, float lifetime)
    {
        var released = EnsureComp<ReleasedProjectileComponent>(uid);
        released.Velocity = velocity;
        released.Lifetime = lifetime;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<ReleasedProjectileComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            var pos = _transform.GetWorldPosition(xform);
            var newPos = pos + comp.Velocity * frameTime;
            _transform.SetWorldPosition(uid, newPos);

            if (TryComp<PhysicsComponent>(uid, out var physics))
                _physics.SetLinearVelocity(uid, comp.Velocity, body: physics);

            if (comp.Velocity.LengthSquared() > 0.001f)
                _transform.SetWorldRotation(uid, comp.Velocity.ToWorldAngle());

            if (comp.Lifetime > 0f)
            {
                comp.Lifetime -= frameTime;
                if (comp.Lifetime <= 0f)
                    QueueDel(uid);
            }
        }
    }
}