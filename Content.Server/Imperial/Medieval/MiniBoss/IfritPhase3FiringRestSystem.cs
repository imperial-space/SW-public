using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Alternates the third-phase ifrit boss between shooting for a while and resting.
/// </summary>
public sealed class IfritPhase3FiringRestSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<IfritPhase3FiringRestComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<IfritPhase3FiringRestComponent, ShotAttemptedEvent>(OnShotAttempted);
    }

    private void OnMapInit(Entity<IfritPhase3FiringRestComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.Resting = false;
        ent.Comp.NextToggleTime = _timing.CurTime +
                                   TimeSpan.FromSeconds(MathF.Max(0.1f, ent.Comp.FireDuration));
    }

    private void OnShotAttempted(Entity<IfritPhase3FiringRestComponent> ent, ref ShotAttemptedEvent args)
    {
        if (ent.Comp.Resting)
            args.Cancel();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<IfritPhase3FiringRestComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            if (component.NextToggleTime is not { } nextToggle)
            {
                component.NextToggleTime = now +
                                           TimeSpan.FromSeconds(MathF.Max(0.1f, component.FireDuration));
                continue;
            }

            if (now < nextToggle)
                continue;

            component.Resting = !component.Resting;
            var duration = component.Resting ? component.RestDuration : component.FireDuration;
            component.NextToggleTime = now + TimeSpan.FromSeconds(MathF.Max(0.1f, duration));
        }
    }
}
