using Content.Shared.Actions.Components;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Imperial.Medieval.SkeletonInvasion;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.SkeletonInvasion;

public sealed partial class SkeletonProgressionSystem
{
    [Dependency] private readonly SharedDoAfterSystem _rituals = default!;

    private void InitializeTransfer()
    {
        SubscribeNetworkEvent<MorbiusChooseRecipientEvent>(OnChooseRecipient);
        SubscribeNetworkEvent<MorbiusAcceptEvent>(OnAccept);
        SubscribeLocalEvent<MorbiusGiftsComponent, MorbiusTransferDoAfterEvent>(OnTransfer);
        SubscribeLocalEvent<MorbiusGiftsComponent, MoveEvent>(OnTransferMove);
        SubscribeLocalEvent<MorbiusGiftsComponent, DamageChangedEvent>(OnTransferDamage);
    }

    private bool CanSend(EntityUid sender, MorbiusGiftsComponent gifts)
    {
        return gifts.Transfer == null && gifts.Actions.TryGetValue("Pallbearer", out var action) &&
               TryComp<ActionComponent>(action, out var component) &&
               (component.Cooldown == null || component.Cooldown.Value.End <= _timing.CurTime) &&
               _mobState.IsAlive(sender) && IsAntagonist(sender) && HasComp<ActorComponent>(sender);
    }

    private bool CanReceive(EntityUid sender, EntityUid recipient)
    {
        return sender != recipient && HasComp<ActorComponent>(recipient) &&
               TryComp<MorbiusGiftsComponent>(recipient, out var gifts) && gifts.SendingFrom == null &&
               _mobState.IsAlive(recipient) && IsAntagonist(recipient) && _hands.TryGetEmptyHand(recipient, out _);
    }

    private void ChooseRecipient(EntityUid sender, MorbiusGiftsComponent gifts)
    {
        if (!CanSend(sender, gifts) || gifts.NextOffer > _timing.CurTime)
            return;

        if (!TryHeldPart(sender, out var part))
            return;

        var recipients = new Dictionary<NetEntity, string>();
        var query = EntityQueryEnumerator<MorbiusGiftsComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (CanReceive(sender, uid))
                recipients.Add(GetNetEntity(uid), Name(uid));
        }

        if (recipients.Count == 0)
        {
            _popup.PopupEntity(Loc.GetString("morbius-no-recipient"), sender, sender);
            return;
        }

        gifts.OfferedPart = part;
        gifts.Recipient = null;
        gifts.OfferExpires = _timing.CurTime + gifts.OfferDuration;
        RaiseNetworkEvent(new MorbiusRecipientsEvent(recipients), Comp<ActorComponent>(sender).PlayerSession);
    }

    private void OnChooseRecipient(MorbiusChooseRecipientEvent args, EntitySessionEventArgs session)
    {
        if (session.SenderSession.AttachedEntity is not { } sender ||
            !TryComp<MorbiusGiftsComponent>(sender, out var gifts) || !CanSend(sender, gifts) ||
            gifts.NextOffer > _timing.CurTime || gifts.OfferExpires <= _timing.CurTime ||
            gifts.Recipient != null || gifts.OfferedPart is not { } part ||
            !_hands.IsHolding(sender, part) || !Needed(part))
            return;

        var recipient = GetEntity(args.Recipient);
        if (!CanReceive(sender, recipient))
            return;

        gifts.Recipient = recipient;
        gifts.NextOffer = _timing.CurTime + gifts.OfferInterval;
        gifts.Request++;
        RaiseNetworkEvent(new MorbiusOfferEvent(GetNetEntity(sender), Name(sender), gifts.Request),
            Comp<ActorComponent>(recipient).PlayerSession);
    }

    private void OnAccept(MorbiusAcceptEvent args, EntitySessionEventArgs session)
    {
        var sender = GetEntity(args.Sender);
        if (session.SenderSession.AttachedEntity is not { } recipient ||
            !TryComp<MorbiusGiftsComponent>(sender, out var gifts) || !CanSend(sender, gifts) ||
            gifts.Request != args.Request || gifts.Recipient != recipient || gifts.OfferExpires <= _timing.CurTime ||
            !CanReceive(sender, recipient) || gifts.OfferedPart is not { } part ||
            !_hands.IsHolding(sender, part) || !Needed(part))
            return;

        var ritual = new DoAfterArgs(EntityManager, sender, gifts.TransferDuration,
            new MorbiusTransferDoAfterEvent(), sender, used: part)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };
        var other = Comp<MorbiusGiftsComponent>(recipient);
        other.SendingFrom = sender;
        if (!_rituals.TryStartDoAfter(ritual, out gifts.Transfer))
        {
            gifts.Transfer = null;
            other.SendingFrom = null;
        }
    }

    private void OnTransferMove(Entity<MorbiusGiftsComponent> ent, ref MoveEvent args)
    {
        if (args.OldPosition != args.NewPosition)
            StopTransfer(ent.Owner, ent.Comp);
    }

    private void OnTransferDamage(Entity<MorbiusGiftsComponent> ent, ref DamageChangedEvent args)
    {
        if (args.DamageIncreased)
            StopTransfer(ent.Owner, ent.Comp);
    }

    private void StopTransfer(EntityUid uid, MorbiusGiftsComponent gifts)
    {
        if (gifts.SendingFrom is { } sender && TryComp<MorbiusGiftsComponent>(sender, out var source))
        {
            if (source.Recipient == uid)
                _rituals.Cancel(source.Transfer);
            gifts.SendingFrom = null;
        }

        if (gifts.Transfer != null)
            _rituals.Cancel(gifts.Transfer);
    }

    private void OnTransfer(Entity<MorbiusGiftsComponent> ent, ref MorbiusTransferDoAfterEvent args)
    {
        var gifts = ent.Comp;
        if (gifts.Transfer != args.DoAfter.Id)
            return;

        gifts.Transfer = null;
        var target = gifts.Recipient;
        gifts.Recipient = null;
        gifts.OfferedPart = null;
        if (target is not { } recipient || !TryComp<MorbiusGiftsComponent>(recipient, out var other) ||
            other.SendingFrom != ent.Owner)
            return;

        other.SendingFrom = null;
        if (args.Cancelled || !CanSend(ent.Owner, gifts) || !CanReceive(ent.Owner, recipient) ||
            args.Used is not { } part || !Needed(part) || !_hands.IsHolding(ent.Owner, part) ||
            !_hands.TryDrop(ent.Owner, part))
            return;

        _transform.SetCoordinates(part, Transform(recipient).Coordinates);
        if (!_hands.TryPickupAnyHand(recipient, part))
        {
            _transform.SetCoordinates(part, Transform(ent.Owner).Coordinates);
            _hands.TryPickupAnyHand(ent.Owner, part);
            return;
        }

        _actions.StartUseDelay(gifts.Actions["Pallbearer"]);
    }
}
