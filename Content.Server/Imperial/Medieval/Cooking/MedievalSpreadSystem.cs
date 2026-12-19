using Content.Server.Popups;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Cooking;
using Content.Shared.Interaction;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;

namespace Content.Server.Imperial.Medieval.Cooking;

public sealed class MedievalSpreadSystem : EntitySystem
{
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalSpreadComponent, AfterInteractEvent>(OnAfterInteract);
    }

    private void OnAfterInteract(EntityUid uid, MedievalSpreadComponent spread, AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || TerminatingOrDeleted(target))
            return;

        var targetId = MetaData(target).EntityPrototype?.ID;
        if (targetId == null || !spread.Results.TryGetValue(targetId, out var resultId))
            return;

        var held = _hands.IsHolding(args.User, target);
        // not on bread in someone else's hands or a bag
        if (!held && _container.IsEntityInContainer(target))
            return;

        args.Handled = true;

        var result = Spawn(resultId, Transform(target).Coordinates);
        // delete now so the hand is free for the result
        Del(target);
        QueueDel(uid);

        if (held)
            _hands.PickupOrDrop(args.User, result);

        _popup.PopupEntity(Loc.GetString(spread.Message, ("target", result)), args.User, args.User);
        if (spread.Sound != null)
            _audio.PlayPvs(spread.Sound, args.User);
    }
}
