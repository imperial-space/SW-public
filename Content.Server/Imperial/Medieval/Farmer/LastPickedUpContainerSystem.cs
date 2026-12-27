using Content.Shared.Hands;

namespace Content.Server.Imperial.Medieval.Farmer;

// remembers who last held a food container, used by cooking transforms
public sealed class LastPickedUpContainerSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LastPickedUpContainerComponent, GotEquippedHandEvent>(OnPickup);
        SubscribeLocalEvent<LastPickedUpContainerComponent, BeforeMicrowavedEvent>(OnBeforeMicrowaved);
    }

    private void OnPickup(EntityUid uid, LastPickedUpContainerComponent comp, GotEquippedHandEvent args)
    {
        comp.Ent = args.User;
    }

    private void OnBeforeMicrowaved(EntityUid uid, LastPickedUpContainerComponent comp, ref BeforeMicrowavedEvent args)
    {
        if (comp.Ent.HasValue)
            args.Users.Add(comp.Ent.Value);
    }
}
