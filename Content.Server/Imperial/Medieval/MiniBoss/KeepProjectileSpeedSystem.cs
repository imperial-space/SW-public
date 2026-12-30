using System.Numerics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server.Imperial.Medieval.MiniBoss;

public sealed class KeepProjectileSpeedSystem : EntitySystem
{
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KeepProjectileSpeedComponent, PhysicsComponent>();

        while (query.MoveNext(out var uid, out var comp, out var physics))
        {
            // Каждый тик жестко задаем скорость, чтобы физика не могла ее погасить
            _physics.SetLinearVelocity(uid, comp.Velocity, body: physics);
        }
    }

    /// <summary>
    /// Инициализирует скорость у снаряда, чтобы система KeepProjectileSpeed поддерживала её.
    /// </summary>
    public void SetVelocity(EntityUid uid, Vector2 velocity)
    {
        var comp = EnsureComp<KeepProjectileSpeedComponent>(uid);
        comp.Velocity = velocity;
    }
}