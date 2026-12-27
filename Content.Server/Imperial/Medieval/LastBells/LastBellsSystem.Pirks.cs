using System.Linq;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.ArmorIntegrity;
using Content.Server.Imperial.Medieval.SmithingSystem;
using Content.Shared._CP14.Workbench;
using Content.Shared.Examine;
using Content.Shared.Hands;
using Content.Shared.Imperial.Medieval.ArmorIntegrity;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Imperial.Medieval.SmithingSystem;
using Content.Shared.Item;
using Content.Shared.Stacks;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class PirksMarkComponent : Component
{
    internal EntityUid Maker;
}

[RegisterComponent]
public sealed partial class PirksOrderComponent : Component
{
    internal EntityUid Requester;
    internal NetUserId Customer;
    internal EntityUid Smith;
    internal TimeSpan Until;
    internal float Before;
    internal float Required;
}

public sealed partial class LastBellsSystem
{
    private readonly HashSet<NetUserId> _smithDonors = new();
    private int _toolPairs;
    private int _returnedArmor;
    private int _brackets;
    private int _kitDonors;
    private int _clamps;
    private int _clampsUsed;

    private void InitializeWorkshop()
    {
        SubscribeLocalEvent<VowBearerComponent, CP14WorkbenchCraftedEvent>((uid, _, ev) => SignWork(uid, ev.ResultEntity));
        SubscribeLocalEvent<VowBearerComponent, SmithingProductEvent>((uid, _, ev) => SignWork(uid, ev.Product));
        SubscribeLocalEvent<PirksMarkComponent, GotEquippedHandEvent>((uid, mark, ev) => HandOver(uid, mark, ev.User));
        SubscribeLocalEvent<PirksMarkComponent, HandSelectedEvent>((uid, mark, ev) => HandOver(uid, mark, ev.User));
        SubscribeLocalEvent<PirksMarkComponent, ExaminedEvent>((uid, mark, ev) =>
        {
            if (_pilgrims.TryGetValue(mark.Maker, out var p) && p.Forged.Contains(uid))
                ev.PushText(Loc.GetString("nine-smith-mark", ("name", GuestName(p.User))));
        });
        SubscribeLocalEvent<MedievalArmorIntegrityComponent, GetVerbsEvent<AlternativeVerb>>(RequestRepair);
        SubscribeLocalEvent<VowBearerComponent, ArmorRepairedEvent>(OnArmorRepaired);
        SubscribeLocalEvent<PirksOrderComponent, GotEquippedHandEvent>((uid, order, ev) => ReturnArmor(uid, order, ev.User));
        SubscribeLocalEvent<PirksOrderComponent, HandSelectedEvent>((uid, order, ev) => ReturnArmor(uid, order, ev.User));
        SubscribeLocalEvent<PirksOrderComponent, ExaminedEvent>((_, order, ev) =>
        {
            if (order.Until > Now)
                ev.PushText(RepairNote(order));
        });
    }

    private void ResetWorkshop()
    {
        _smithDonors.Clear();
        _toolPairs = _returnedArmor = _brackets = _kitDonors = _clamps = _clampsUsed = 0;
    }

    private void WorkshopSummary(RoundEndTextAppendEvent args)
    {
        if (_smithDonors.Count + _toolPairs + _returnedArmor + _brackets + _clamps + _clampsUsed == 0)
            return;
        args.AddLine(Loc.GetString("nine-smith-results", ("pairs", _toolPairs), ("armor", _returnedArmor),
            ("brackets", _brackets), ("kits", _kitDonors), ("used", _clampsUsed), ("left", _clamps)));
    }

    private void LeaveWorkshop(Pilgrim p)
    {
        if (p.God != Patron.Pirks)
            return;
        ClearRepair(p);
        foreach (var item in p.Forged)
            if (Present(item))
                RemCompDeferred<PirksMarkComponent>(item);
        p.Forged.Clear();
    }

    private void SignWork(EntityUid smith, EntityUid item)
    {
        if (CurrentVow(smith) is not { God: Patron.Pirks, Stage: < 3 } p ||
            !Present(item) || !HasComp<ItemComponent>(item) || HasComp<SmithingWorkpieceComponent>(item) ||
            CompOrNull<StackComponent>(item)?.Unlimited == true || !p.Forged.Add(item))
            return;

        EnsureComp<PirksMarkComponent>(item).Maker = smith;
        Notice(p, Loc.GetString("nine-smith-made", ("name", GuestName(item))));
    }

    // A transfer can happen entirely between two one-second oath updates.
    private void HandOver(EntityUid item, PirksMarkComponent mark, EntityUid holder)
    {
        if (holder == mark.Maker || CurrentVow(mark.Maker) is not { God: Patron.Pirks, Stage: 0 } p ||
            !Living(holder) || !_mobs.IsAlive(holder) || Account(holder) is not { } id || id == p.Vow.Account ||
            _evacuated.Contains(id) || p.Recipients.Contains(id) || _hands.GetActiveItem(holder) != item ||
            !p.Forged.Remove(item))
            return;

        RemCompDeferred<PirksMarkComponent>(item);
        p.Recipients.Add(id);
        TellGuest(holder, Loc.GetString("nine-smith-received", ("name", GuestName(p.User))));
        if (p.Recipients.Count < 2)
        {
            Notice(p, Loc.GetString("nine-first-tool"));
            return;
        }
        _toolPairs++;
        CompleteDeed(p, holder);
    }

    private static bool NeedsRepair(MedievalArmorIntegrityComponent armor) =>
        armor.MaxArmorHP > 0 && armor.MaxArmorHP - armor.CurrentArmorHP >= 10;

    private void RequestRepair(Entity<MedievalArmorIntegrityComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || _hands.GetActiveItem(user) != ent.Owner ||
            Account(user) is not { } id || !Living(user) || !_mobs.IsAlive(user))
            return;
        if (TryComp<PirksOrderComponent>(ent.Owner, out var open) && open.Until > Now)
        {
            if (open.Customer == id)
                args.Verbs.Add(new AlternativeVerb
                {
                    Text = Loc.GetString("nine-smith-cancel"),
                    Act = () =>
                    {
                        if (_hands.GetActiveItem(user) == ent.Owner && Account(user) == open.Customer)
                            CancelRepair(ent.Owner, open);
                    },
                });
            return;
        }
        if (!NeedsRepair(ent.Comp) || !_pilgrims.Values.Any(p =>
            p is { God: Patron.Pirks, Stage: 1 } && p.Vow.Account != id && Eligible(p.Vow)))
            return;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("nine-smith-request"),
            Act = () =>
            {
                if (_hands.GetActiveItem(user) != ent.Owner || Account(user) != id || !Living(user) ||
                    !TryComp<MedievalArmorIntegrityComponent>(ent.Owner, out var armor) || !NeedsRepair(armor) ||
                    TryComp<PirksOrderComponent>(ent.Owner, out var existing) && existing.Until > Now)
                    return;
                var order = EnsureComp<PirksOrderComponent>(ent.Owner);
                order.Customer = id;
                order.Requester = user;
                order.Smith = default;
                order.Before = armor.CurrentArmorHP;
                order.Until = Now + Seconds(300);
                TellGuest(user, RepairNote(order));
                if (_lastInvitation.GetValueOrDefault(id) > Now)
                    return;
                _lastInvitation[id] = Now + Seconds(30);
                foreach (var p in _pilgrims.Values)
                {
                    if (p is not { God: Patron.Pirks, Stage: 1 } || p.Vow.Account == id || p.RepairOrder.Valid ||
                        !Eligible(p.Vow) || !InReach(p.User, user, 8) ||
                        !_interaction.InRangeUnobstructed(user, p.User, 8, overlapCheck: false))
                        continue;
                    _popup.PopupEntity(Loc.GetString("nine-smith-call", ("name", GuestName(user)),
                        ("item", GuestName(ent.Owner))), user, p.User);
                }
            },
        });
    }

    private string RepairNote(PirksOrderComponent order) =>
        Loc.GetString(order.Smith.Valid ? "nine-smith-return" : "nine-smith-ticket",
            ("name", GuestName(order.Requester)), ("seconds", Left(order.Until)));

    private void OnArmorRepaired(EntityUid uid, VowBearerComponent comp, ArmorRepairedEvent ev)
    {
        if (CurrentVow(uid) is not { God: Patron.Pirks, Stage: 1 } p ||
            !TryComp<PirksOrderComponent>(ev.Armor, out var order) || order.Until <= Now ||
            order.Customer == p.Vow.Account || order.Smith.Valid || p.RepairOrder.Valid ||
            !TryComp<MedievalArmorIntegrityComponent>(ev.Armor, out var armor) ||
            !InReach(uid, ev.Armor, 3))
            return;

        // A hammer wears down the maximum. At exactly ten missing points a full repair
        // can therefore restore only nine. Never credit wear itself as a repair.
        var required = Math.Min(armor.MaxArmorHP, order.Before + 10);
        if (required <= order.Before || armor.CurrentArmorHP < required ||
            ev.Amount < 10 && armor.CurrentArmorHP < armor.MaxArmorHP)
            return;
        order.Required = required;
        order.Smith = uid;
        p.RepairOrder = ev.Armor;
        Notice(p, RepairNote(order));
        TellGuest(order.Requester, Loc.GetString("nine-smith-ready", ("name", GuestName(uid))));
        ReturnArmor(ev.Armor, order, order.Requester);
    }

    private void ReturnArmor(EntityUid item, PirksOrderComponent order, EntityUid holder)
    {
        if (!order.Smith.Valid || order.Until <= Now || Account(holder) != order.Customer ||
            !Living(holder) || !_mobs.IsAlive(holder) || _hands.GetActiveItem(holder) != item ||
            CurrentVow(order.Smith) is not { God: Patron.Pirks, Stage: 1 } p || p.RepairOrder != item ||
            !TryComp<MedievalArmorIntegrityComponent>(item, out var armor) ||
            armor.CurrentArmorHP < order.Required)
            return;

        _returnedArmor++;
        TellGuest(holder, Loc.GetString("nine-smith-thanks", ("name", GuestName(p.User))));
        CompleteDeed(p, holder);
    }

    private void CancelRepair(EntityUid item, PirksOrderComponent order)
    {
        if (_pilgrims.TryGetValue(order.Smith, out var smith) && smith.RepairOrder == item)
        {
            smith.RepairOrder = default;
            Notice(smith, Loc.GetString("nine-smith-expired"));
        }
        order.Until = default;
        RemCompDeferred<PirksOrderComponent>(item);
    }

    private void ClearRepair(Pilgrim p)
    {
        p.Bracket = null;
        ClearRepairOrder(p);
    }

    private void ClearRepairOrder(Pilgrim p)
    {
        if (p.RepairOrder.Valid && TryComp<PirksOrderComponent>(p.RepairOrder, out var order) && order.Smith == p.User)
        {
            order.Until = default;
            RemCompDeferred<PirksOrderComponent>(p.RepairOrder);
        }
        p.RepairOrder = default;
    }

    private void TickWorkshop(Pilgrim p)
    {
        if (p.Bracket is { } piece && !Present(piece.Site))
            piece.Site = default;
        if (!p.RepairOrder.Valid)
            return;
        if (!TryComp<PirksOrderComponent>(p.RepairOrder, out var order) || order.Smith != p.User || order.Until <= Now)
        {
            ClearRepairOrder(p);
            Notice(p, Loc.GetString("nine-smith-expired"));
        }
    }

    private bool CanFinishOrder(Pilgrim p, EntityUid site) => Road(p, site) ||
        Present(p.Origin) && site == p.Origin && Now >= p.Started + Seconds(30) &&
        !HasDestination(_transform.GetMapCoordinates(p.Origin));

    private bool PublicOrder(Pilgrim p, EntityUid site)
    {
        if (p.Carrying && !CanFinishOrder(p, site))
            return false;
        var material = p.Carrying ? Supply.Planks : Supply.Metal;
        var count = p.Carrying ? 2 : 1;
        if (!Offer(p, material, count))
            return false;

        if (OnProject(site, out var project))
        {
            var credited = 0;
            while (credited < count && Deficit(project!, material) is { } need)
            {
                need.Remaining--;
                credited++;
            }
            if (credited > 0)
            {
                Changed(project!, p.User);
                Notice(p, Loc.GetString("nine-smith-supplied", ("count", credited)));
            }
        }
        if (p.Carrying)
            CompleteDeed(p, site);
        else
        {
            StartLoad(p, site);
            Notice(p, WorkshopText(p));
        }
        return true;
    }

    private bool CanDismantle(Pilgrim p, EntityUid item)
    {
        if (!Present(item) || !p.Forged.Contains(item) || CompOrNull<PirksMarkComponent>(item)?.Maker != p.User ||
            TryComp<PirksOrderComponent>(item, out var order) && order.Until > Now)
            return false;
        // A crafted item may have empty equipment slots. Never delete their contents with the gift.
        return !TryComp<ContainerManagerComponent>(item, out var manager) ||
            manager.Containers.Values.All(container => container.ContainedEntities.Count == 0);
    }

    internal bool SmithTrial(Pilgrim p, EntityUid site, ShrineAction action)
    {
        if (p is not { God: Patron.Pirks, Stage: 2 } || p.Vow.Passed || CurrentVow(p.User) != p ||
            !Reach(p.User, site) || !HasComp<NineShrineComponent>(site) ||
            action is not (ShrineAction.RepairKits or ShrineAction.ReliefClamps) ||
            _hands.GetActiveItem(p.User) is not { } item)
            return false;

        if (p.Forged.Contains(item) ? !CanDismantle(p, item) || !ConsumeGift(item) : !Offer(p, Supply.Metal, 2))
            return false;

        if (_smithDonors.Add(p.Vow.Account))
        {
            if (action == ShrineAction.RepairKits)
            {
                _kitDonors++;
                var at = Transform(site).Coordinates;
                _stacks.SetCount(Spawn("MedievalBlacksmithKit", at), 2);
                _stacks.SetCount(Spawn("MedievalSewingKit", at), 2);
                Notice(p, Loc.GetString("nine-smith-kits-done"));
            }
            else
            {
                if (OnProject(site, out var project))
                {
                    project!.Supplies++;
                    SpendCampaignStores(project);
                    if (_trialPlaces.Contains(p.Vow.Account))
                        Changed(project, p.User);
                }
                DonateClamps();
            }
        }
        else
            Notice(p, Loc.GetString("nine-smith-repeat"));
        LeaveWorkshop(p);
        FinishDeed(p, site);
        return true;
    }

    private void DonateClamps()
    {
        _clamps += 2;
        Announce(Loc.GetString("nine-smith-depot", ("count", _clamps)));
    }
}
