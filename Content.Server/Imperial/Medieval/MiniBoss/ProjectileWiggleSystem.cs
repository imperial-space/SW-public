using System.Numerics;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.MiniBoss;

public sealed class ProjectileWiggleSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ProjectileWiggleComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<ProjectileWiggleComponent> ent, ref MapInitEvent args)
    {
        var xform = Transform(ent);
        ent.Comp.OriginPosition = _transform.GetWorldPosition(xform);

        if (TryComp<PhysicsComponent>(ent, out var physics))
        {
            var vel = physics.LinearVelocity;
            ent.Comp.BaseDirection = vel.LengthSquared() > 0.01f
                ? Vector2.Normalize(vel)
                : new Vector2(0, -1);
        }
        else
        {
            ent.Comp.BaseDirection = new Vector2(0, -1);
        }

        ent.Comp.CurrentWiggleDir = GetPerpendicular(ent.Comp.BaseDirection);
        ent.Comp.NextWiggleTime = _timing.CurTime;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<ProjectileWiggleComponent, PhysicsComponent, FixturesComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var comp, out var physics, out var fixtures, out var xform))
        {
            if (now >= comp.NextWiggleTime)
            {
                comp.NextWiggleTime = now + TimeSpan.FromSeconds(comp.WiggleInterval);

                var perp = GetPerpendicular(comp.BaseDirection);
                var sign = _random.Prob(0.5f) ? 1f : -1f;
                comp.CurrentWiggleDir = perp * sign;
            }

            var pos = _transform.GetWorldPosition(xform);

            var delta = pos - comp.OriginPosition;
            var along = Vector2.Dot(delta, comp.BaseDirection);
            var perpendicular = delta - comp.BaseDirection * along;

            var perpLen = perpendicular.Length();

            if (perpLen > comp.MicroRadius)
            {
                var pullDir = -Vector2.Normalize(perpendicular);
                var pullStrength = (perpLen - comp.MicroRadius) * 10f;
                _physics.ApplyLinearImpulse(uid, pullDir * pullStrength * frameTime, fixtures);
            }

            var wiggleImpulse = comp.CurrentWiggleDir * comp.WiggleStrength * frameTime;
            _physics.ApplyLinearImpulse(uid, wiggleImpulse, fixtures);
        }
    }

    private static Vector2 GetPerpendicular(Vector2 v)
    {
        return new Vector2(-v.Y, v.X);
    }
}