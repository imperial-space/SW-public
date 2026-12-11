using Content.Shared.Containers;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.ItemChoiceKit;
using Content.Shared.Popups;
using Content.Shared.UserInterface;
using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.ItemChoiceKit;

public sealed class ItemChoiceKitSystem : EntitySystem
{
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ItemChoiceKitComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
        Subs.BuiEvents<ItemChoiceKitComponent>(ItemChoiceKitUiKey.Key, subs =>
        {
            subs.Event<ItemChoiceKitSelectMessage>(OnOptionSelected);
        });
    }

    private void OnOpenAttempt(EntityUid uid, ItemChoiceKitComponent comp, ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        if (comp.Redeemed)
        {
            args.Cancel();
            return;
        }

        if (!_whitelist.IsWhitelistPassOrNull(comp.UserWhitelist, args.User))
        {
            args.Cancel();
            if (!string.IsNullOrEmpty(comp.WhitelistDeniedLocId))
                _popup.PopupEntity(Loc.GetString(comp.WhitelistDeniedLocId), uid, args.User);
        }
    }

    private void OnOptionSelected(Entity<ItemChoiceKitComponent> ent, ref ItemChoiceKitSelectMessage args)
    {
        var (uid, comp) = ent;
        if (comp.Redeemed || TerminatingOrDeleted(uid))
            return;

        var user = args.Actor;
        if (TerminatingOrDeleted(user))
            return;

        if (!_whitelist.IsWhitelistPassOrNull(comp.UserWhitelist, user))
        {
            if (!string.IsNullOrEmpty(comp.WhitelistDeniedLocId))
                _popup.PopupEntity(Loc.GetString(comp.WhitelistDeniedLocId), uid, user);
            return;
        }

        ItemChoiceKitOption? chosen = null;
        foreach (var option in comp.Options)
        {
            if (option.Id == args.OptionId)
            {
                chosen = option;
                break;
            }
        }

        if (chosen == null || chosen.Items.Count == 0)
            return;

        if (comp.ConsumeOnSelect)
            comp.Redeemed = true;

        _ui.CloseUi(uid, ItemChoiceKitUiKey.Key);

        if (comp.ConsumeOnSelect)
            _container.TryRemoveFromContainer(uid, force: true);

        var coords = _transform.GetMapCoordinates(user);
        foreach (var itemProto in chosen.Items)
        {
            var spawned = Spawn(itemProto, coords);
            _hands.PickupOrDrop(user, spawned);
        }

        if (comp.SelectSound != null)
            _audio.PlayGlobal(comp.SelectSound, Filter.Entities(user), false, AudioParams.Default.WithVolume(-2f));

        if (!string.IsNullOrEmpty(comp.ClaimedLocId))
            _popup.PopupEntity(Loc.GetString(comp.ClaimedLocId), user, user);

        if (comp.ConsumeOnSelect)
            QueueDel(uid);
    }
}
