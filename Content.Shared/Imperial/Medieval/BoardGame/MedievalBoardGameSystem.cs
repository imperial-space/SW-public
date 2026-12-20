using Content.Shared.Item;
using Content.Shared.Popups;
using Content.Shared.UserInterface;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Utility;

namespace Content.Shared.Imperial.Medieval.BoardGame;

/// <summary>
/// Lays a board out on the ground and keeps it from being pocketed while a match can be opened.
/// </summary>
public sealed class MedievalBoardGameSystem : EntitySystem
{
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalBoardGameComponent, GetVerbsEvent<AlternativeVerb>>(OnVerb);
        SubscribeLocalEvent<MedievalBoardGameComponent, GettingPickedUpAttemptEvent>(OnPickup);
        SubscribeLocalEvent<MedievalBoardGameComponent, ContainerGettingInsertedAttemptEvent>(OnInsert);
        SubscribeLocalEvent<MedievalBoardGameComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
    }

    private void OnVerb(Entity<MedievalBoardGameComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null)
            return;

        if (_containers.IsEntityInContainer(ent))
            return;

        var laidOut = ent.Comp.LaidOut;
        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(laidOut ? "medieval-board-game-fold" : "medieval-board-game-unfold"),
            Icon = new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/fold.svg.192dpi.png")),
            Priority = 2,
            Act = () => Toggle(ent, user),
        });
    }

    private void Toggle(Entity<MedievalBoardGameComponent> ent, EntityUid user)
    {
        if (_containers.IsEntityInContainer(ent))
            return;

        ent.Comp.LaidOut = !ent.Comp.LaidOut;
        Dirty(ent);

        if (!ent.Comp.LaidOut)
            _ui.CloseUi(ent.Owner, MedievalBoardGameUiKey.Key);

        var message = ent.Comp.LaidOut ? "medieval-board-game-laid-out" : "medieval-board-game-folded";
        _popup.PopupPredicted(Loc.GetString(message, ("item", ent.Owner)), ent, user);
    }

    private void OnPickup(Entity<MedievalBoardGameComponent> ent, ref GettingPickedUpAttemptEvent args)
    {
        if (ent.Comp.LaidOut)
            args.Cancel();
    }

    private void OnInsert(Entity<MedievalBoardGameComponent> ent, ref ContainerGettingInsertedAttemptEvent args)
    {
        if (ent.Comp.LaidOut)
            args.Cancel();
    }

    private void OnOpenAttempt(Entity<MedievalBoardGameComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (!ent.Comp.LaidOut)
            args.Cancel();
    }
}
