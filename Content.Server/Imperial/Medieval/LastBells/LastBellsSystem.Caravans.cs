using System.Linq;
using System.Numerics;
using Content.Server.GameTicking;
using Content.Shared.Examine;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Storage;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class VotiveLoadComponent : Component
{
    internal EntityUid Devotee;
}

[RegisterComponent]
public sealed partial class VotiveGripComponent : Component;

public sealed partial class LastBellsSystem
{
    internal sealed class Consignment(MapCoordinates from)
    {
        public readonly MapCoordinates From = from;
        public EntityUid Item;
        // A rescued person is never owned, deleted or reissued as a quest item.
        public EntityUid Patient;
        public NetUserId? PatientId;
        public bool Lured;
        public bool Working;
        public TimeSpan RecallAt;
        public bool Escort => PatientId != null;
    }

    [Dependency] private readonly PullingSystem _vowPulling = default!;
    private readonly HashSet<NetUserId> _suppliedBy = new();
    private readonly HashSet<NetUserId> _rescuedPatients = new();
    private int _parcels, _stretchers, _decoysDelivered;

    private void InitializeConsignments()
    {
        SubscribeLocalEvent<VotiveLoadComponent, ActivateInWorldEvent>((Entity<VotiveLoadComponent> target,
            ref ActivateInWorldEvent ev) =>
        {
            if (!ev.Handled)
                ev.Handled = ToggleTow(ev.User, target);
        });
        SubscribeLocalEvent<VotiveLoadComponent, PullStartedMessage>((_, _, ev) => MarkGrip(ev),
            after: [typeof(PullingSystem)]);
        SubscribeLocalEvent<VowBearerComponent, PullStartedMessage>((uid, _, ev) =>
        {
            if (uid == ev.PullerUid && CurrentVow(uid) is { } p &&
                (p.God == Patron.Soma || p.God == Patron.Kreza && p.Load != null))
                MarkGrip(ev);
        }, after: [typeof(PullingSystem)]);
        SubscribeLocalEvent<VotiveGripComponent, BeforeRangedInteractEvent>(TowInteraction,
            before: [typeof(Content.Server.Inventory.VirtualItemSystem)]);
        SubscribeLocalEvent<VotiveLoadComponent, InteractUsingEvent>((Entity<VotiveLoadComponent> target,
            ref InteractUsingEvent ev) =>
        {
            if (!ev.Handled && ev.Used == _hands.GetActiveItem(ev.User))
                ev.Handled = ToggleTow(ev.User, target);
        });
        SubscribeLocalEvent<VotiveLoadComponent, ExaminedEvent>((uid, comp, ev) =>
        {
            if (!_pilgrims.TryGetValue(comp.Devotee, out var owner) || owner.Load?.Item != uid || !Present(comp.Devotee))
                return;
            ev.PushText(Loc.GetString("nine-load-owner",
                ("name", FormattedMessage.EscapeText(MetaData(comp.Devotee).EntityName)), ("god", GodName(owner.God))));
        });
        InitializeDecoys();
    }

    private void ClearConsignments()
    {
        _suppliedBy.Clear();
        _rescuedPatients.Clear();
        _parcels = _stretchers = _decoysDelivered = 0;
        _lures.Clear();
        _trails.Clear();
    }

    private void MarkGrip(PullStartedMessage ev)
    {
        foreach (var held in _hands.EnumerateHeld(ev.PullerUid))
            if (TryComp<VirtualItemComponent>(held, out var item) && item.BlockingEntity == ev.PulledUid)
                EnsureComp<VotiveGripComponent>(held);
    }

    // The pulling system reserves a virtual hand. Its default handler absorbs the click before
    // InteractUsingEvent reaches either the sled or the receiving shrine.
    private void TowInteraction(EntityUid uid, VotiveGripComponent component, BeforeRangedInteractEvent ev)
    {
        if (ev.Handled || !ev.CanReach || ev.Target is not { } target || _hands.GetActiveItem(ev.User) != uid ||
            !TryComp<VirtualItemComponent>(uid, out var item) ||
            CompOrNull<PullerComponent>(ev.User)?.Pulling != item.BlockingEntity)
            return;
        if (target == item.BlockingEntity && TryComp<VotiveLoadComponent>(target, out var load))
            ev.Handled = ToggleTow(ev.User, (target, load));
        else if (HasComp<NineShrineComponent>(target) &&
            CurrentVow(ev.User) is { Load: not null } or { God: Patron.Soma, Stage: 1 })
            ev.Handled = Visit(target, ev.User);
    }

    private bool ToggleTow(EntityUid user, Entity<VotiveLoadComponent> target)
    {
        if (!Reach(user, target.Owner) || !TryComp<PullableComponent>(target, out var tow) ||
            !TryComp<PullerComponent>(user, out var driver) ||
            !_pilgrims.TryGetValue(target.Comp.Devotee, out var owner) || owner.God == Patron.Kreza ||
            owner.Load?.Item != target.Owner)
            return false;
        return driver.Pulling == target.Owner
            ? _vowPulling.TryStopPull(target, tow, user)
            : !tow.BeingPulled && driver.Pulling == null && _vowPulling.TryStartPull(user, target);
    }

    private bool Beyond(MapCoordinates from, EntityUid site, float steps)
    {
        var to = _transform.GetMapCoordinates(site);
        return from.MapId == to.MapId && Vector2.DistanceSquared(from.Position, to.Position) > steps * steps;
    }

    private bool HasDestination(MapCoordinates from) =>
        Actors<NineShrineComponent>().Any(s => Present(s.Uid) && Beyond(from, s.Uid, 12));

    private bool DispatchLoad(Pilgrim p, EntityUid site, EntityUid payment = default)
    {
        var from = _transform.GetMapCoordinates(site);
        if (!HasDestination(from))
        {
            Notice(p, Loc.GetString("nine-no-road"));
            return false;
        }
        if (p.God == Patron.Kreza && !ConsumeGift(payment, 2) ||
            p.God == Patron.Zaigo && !Offer(p, Supply.Food))
            return false;
        StartLoad(p, site);
        var order = p.Load = new Consignment(from);
        IssueLoad(p, order);
        return true;
    }

    private void IssueLoad(Pilgrim p, Consignment order)
    {
        var prototype = p.God switch
        {
            Patron.Kreza => "MedievalKrezaParcel",
            Patron.Soma => "MedievalSomaStretcher",
            Patron.Zaigo => "MedievalZaigoDecoy",
            _ => throw new InvalidOperationException(),
        };
        order.RecallAt = Now + Seconds(45);
        var item = order.Item = Spawn(prototype, Transform(p.User).Coordinates);
        Comp<VotiveLoadComponent>(item).Devotee = p.User;
        if (p.God == Patron.Kreza && _hands.TryGetEmptyHand(p.User, out _))
            _hands.TryPickup(p.User, item);
        Notice(p, StepText(p));
        GuidedShrine(p.User);
    }

    private void RetireLoad(Consignment? order)
    {
        if (order == null || order.Escort || !Present(order.Item))
            return;
        if (TryComp<PullableComponent>(order.Item, out var tow) && tow.BeingPulled)
            _vowPulling.TryStopPull(order.Item, tow);
        QueueDel(order.Item);
    }

    private bool CanReissue(Pilgrim p, EntityUid site) =>
        p.Load is { Escort: false, Working: false } order &&
        (site == p.Origin || !Present(p.Origin)) &&
        (!Present(order.Item) || Now >= order.RecallAt) && HasDestination(_transform.GetMapCoordinates(site));

    internal bool Reissue(Pilgrim p, EntityUid site)
    {
        if (CurrentVow(p.User) != p || !Reach(p.User, site) || !HasComp<NineShrineComponent>(site) ||
            !CanReissue(p, site))
            return false;
        var old = p.Load!;
        RetireLoad(old);
        StartLoad(p, site);
        var replacement = p.Load = new Consignment(_transform.GetMapCoordinates(site)) { Lured = old.Lured };
        IssueLoad(p, replacement);
        return true;
    }

    // Only loose cargo, a parcel in a hand or the top level of a real cart can be handed in.
    // A hidden packet inside somebody's backpack is not a delivery.
    private EntityUid? PresentedLoad(Consignment order)
    {
        if (order.Escort)
            return PatientValid(order) ? order.Patient : null;
        var item = order.Item;
        if (!Present(item))
            return null;
        var containers = EntityManager.System<SharedContainerSystem>();
        if (!containers.IsEntityInContainer(item))
            return item;
        var holder = Transform(item).ParentUid;
        if (!Present(holder) || containers.IsEntityInContainer(holder))
            return null;
        if (Living(holder) && _hands.IsHolding(holder, item))
            return holder;
        return MetaData(holder).EntityPrototype?.ID == "MedievalCart" &&
            TryComp<StorageComponent>(holder, out var cart) && cart.StoredItems.ContainsKey(item) ? holder : null;
    }

    private bool AtDelivery(Pilgrim p, EntityUid site) =>
        p.Load is { } order && Road(p, site) && (p.God != Patron.Zaigo || order.Lured) &&
        PresentedLoad(order) is { } cargo && _interaction.InRangeUnobstructed(site, cargo, 3f, overlapCheck: false);

    private bool DeliverLoad(Pilgrim p, EntityUid site)
    {
        if (!AtDelivery(p, site))
            return false;
        switch (p.God)
        {
            case Patron.Kreza:
                _parcels++;
                if (OnProject(site, out var project) && _suppliedBy.Add(p.Vow.Account))
                {
                    if (project!.Needs == null || project.Needs.SelectMany(row => row).Any(n => n.Remaining > 0))
                    {
                        project.Supplies++;
                        SpendCampaignStores(project);
                        Notice(p, Loc.GetString("nine-parcel-supplies"));
                    }
                    else
                    {
                        SingleDressing(Transform(site).Coordinates);
                        Notice(p, Loc.GetString("nine-parcel-aid"));
                    }
                    Changed(project, p.User);
                }
                break;
            case Patron.Soma:
                if (p.Load!.PatientId is { } patient)
                {
                    if (!_rescuedPatients.Add(patient))
                        return false;
                    SingleDressing(Transform(site).Coordinates);
                    Notice(p, Loc.GetString("nine-escort-safe"));
                }
                else
                    _stretchers++;
                break;
            case Patron.Zaigo:
                _decoysDelivered++;
                break;
        }
        return true;
    }

    private ShrineDelivery DeliveryReport(Pilgrim p, EntityUid site)
    {
        var order = p.Load!;
        var nearby = PresentedLoad(order) is { } cargo &&
            _interaction.InRangeUnobstructed(site, cargo, 3f, overlapCheck: false);
        var name = Loc.GetString(order.Escort ? "nine-escort-patient" : p.God switch
        {
            Patron.Kreza => "ent-MedievalKrezaParcel",
            Patron.Soma => "ent-MedievalSomaStretcher",
            _ => "ent-MedievalZaigoDecoy",
        });
        var missing = !order.Escort && !Present(order.Item);
        var ready = AtDelivery(p, site);
        var status = Loc.GetString(missing ? "nine-load-lost" : !nearby ?
            order.Escort ? "nine-escort-away" : "nine-load-away" :
            p.God == Patron.Zaigo && !order.Lured ? "nine-load-bait" : "nine-load-here");
        string destination;
        if (missing)
            destination = Loc.GetString("nine-load-return");
        else if (Road(p, site))
            destination = Loc.GetString(ready ? "nine-load-arrived" :
                order.Escort ? "nine-escort-goal" : "nine-load-goal");
        else
        {
            var origin = _transform.GetMapCoordinates(p.User);
            var target = Actors<NineShrineComponent>().Where(s => Road(p, s.Uid))
                .Select(s => _transform.GetMapCoordinates(s.Uid))
                .OrderBy(pos => Vector2.DistanceSquared(pos.Position, origin.Position))
                .FirstOrDefault();
            destination = target.MapId == MapId.Nullspace ? Loc.GetString("nine-load-no-goal") :
                DirectionsTo(origin, RoutesFrom(p.User).To(target));
        }
        return new ShrineDelivery(name, status, destination, nearby, ready);
    }

    private void ConsignmentSummary(RoundEndTextAppendEvent args)
    {
        if (_parcels + _stretchers + _decoysDelivered + _rescuedPatients.Count > 0)
            args.AddLine(Loc.GetString("nine-convoy-summary", ("parcels", _parcels), ("litters", _stretchers),
                ("patients", _rescuedPatients.Count), ("decoys", _decoysDelivered)));
    }
}
