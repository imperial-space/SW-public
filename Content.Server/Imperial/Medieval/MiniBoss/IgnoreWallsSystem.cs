using Content.Shared.Mobs.Components;
using Robust.Shared.Physics.Events;

namespace Content.Server.Imperial.Medieval.MiniBoss;

public sealed class IgnoreWallsSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<IgnoreWallsComponent, PreventCollideEvent>(OnPreventCollide);
    }

    private void OnPreventCollide(EntityUid uid, IgnoreWallsComponent comp, ref PreventCollideEvent args)
    {
        if (args.Cancelled)
            return;

        // Если объект, в который мы врезаемся — НЕ моб, отменяем коллизию.
        if (!HasComp<MobStateComponent>(args.OtherEntity))
        {
            args.Cancelled = true;
        }
    }
}