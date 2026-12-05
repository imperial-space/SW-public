using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Magic.MedievalDismissOnUse;
using Content.Shared.Interaction.Events;

namespace Content.Server.Imperial.Medieval.Magic.MedievalDismissOnUse;

public sealed class MedievalDismissOnUseSystem : EntitySystem
{
    [Dependency] private readonly SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalDismissOnUseComponent, UseInHandEvent>(OnUseInHand);
    }

    // both fists go out together, the despawn cooldown starts as usual
    private void OnUseInHand(EntityUid uid, MedievalDismissOnUseComponent component, UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        foreach (var held in _hands.EnumerateHeld(args.User))
        {
            if (HasComp<MedievalDismissOnUseComponent>(held))
                QueueDel(held);
        }
    }
}
