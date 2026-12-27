using System.Linq;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Storage;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    internal sealed class ExodusRoute
    {
        public bool Probed;
        public int FreightSide;
        public bool Grounded;
        public bool Sent;
        public int Carts;
        public readonly Dictionary<string, int> Manifest = new();
    }

    private GateReport? GateChart(Project p, int station) =>
        p.Kind != RescueKind.Gate || !p.Live || !_fallen ? null :
            new GateReport(station, p.Pattern[0], p.Pattern[1], p.Step, p.Gate.FreightSide,
                p.Gate.Grounded, p.Gate.Sent, p.Next > Now, p.FreeSeats);

    private string GateStatus(Project p)
    {
        if (p.Next > Now)
            return Loc.GetString("rescue-rest", ("seconds", Left(p.Next)));
        if (p.Step < 3)
            return Loc.GetString("rescue-order", ("sequence", string.Join(" → ", p.Pattern.Select(Station))),
                ("station", Station(p.Pattern[p.Step])), ("seconds", p.Step == 0 ? 35 : Left(p.Deadline)));
        var crossing = Loc.GetString(p.FreeSeats == 0 ? "rescue-gate-full" : "rescue-cross",
            ("seconds", Left(p.Deadline)), ("count", p.FreeSeats));
        var cargo = p.Gate.Sent ? "rescue-gate-shipped" :
            p.Gate.Grounded ? "rescue-gate-haul" : "rescue-gate-ground";
        return crossing + "\n" + Loc.GetString(cargo, ("side", Station(p.Gate.FreightSide)),
            ("other", Station(2 - p.Gate.FreightSide)));
    }

    private IEnumerable<RescueAction> GateActions(Project p, int station, EntityUid user)
    {
        if (p.Next > Now || p.Step != 0 && p.Deadline <= Now)
            yield break;
        if (p.Step < 3)
        {
            yield return RescueAction.Signal;
            yield break;
        }

        if (p.FreeSeats > 0 && station == 1)
            yield return RescueAction.Enter;
        if (p.Gate.Sent)
            yield break;
        if (!p.Gate.Grounded && station == 2 - p.Gate.FreightSide)
            yield return RescueAction.Ground;
        if (p.Gate.Grounded && station == p.Gate.FreightSide && FreightCart(user) != null)
            yield return RescueAction.SendCart;
    }

    private void OpenPassage(Project p, int seconds)
    {
        p.Step = 3;
        p.Next = default;
        p.Deadline = Now + Seconds(seconds);
        p.FreeSeats = Capacity(p);
        Announce(Loc.GetString("rescue-window", ("place", Location(p)), ("seconds", seconds)));
    }

    private void SignalBeacon(Project p, int station, EntityUid user)
    {
        if (station != p.Pattern[p.Step])
        {
            if (p.Reinforced)
            {
                p.Reinforced = false;
                p.Deadline = p.Step == 0 ? default : Now + Seconds(35);
                _popup.PopupEntity(Loc.GetString("rescue-gate-stable"), user, user);
                return;
            }
            p.Step = 0;
            p.Deadline = default;
            _popup.PopupEntity(Loc.GetString("rescue-mistake"), user, user);
            return;
        }
        if (++p.Step == 3)
            OpenPassage(p, p.Branch == 0 ? 50 : 30);
        else if (p.Step == 1)
            p.Deadline = Now + Seconds(35);
    }

    private void TickPassage(Project p)
    {
        if (p.Deadline == default || p.Deadline > Now)
            return;
        if (p.Step == 3)
        {
            p.Trips++;
            p.Next = Now + Seconds(p.Branch == 1 && p.Trips % 2 == 1 ? 12 : 60);
            p.Gate.FreightSide = 2 - p.Gate.FreightSide;
            p.Gate.Grounded = p.Gate.Sent = false;
            p.FreeSeats = 0;
            // Each crossing starts at a different beacon, including the second half of a double wave.
            var first = _random.Next(1, 3);
            (p.Pattern[0], p.Pattern[first]) = (p.Pattern[first], p.Pattern[0]);
            if (_random.Next(2) == 1)
                (p.Pattern[1], p.Pattern[2]) = (p.Pattern[2], p.Pattern[1]);
        }
        else if (p.Step > 0 && p.Reinforced)
        {
            p.Reinforced = false;
            p.Deadline = Now + Seconds(35);
            p.Revision++;
            return;
        }
        p.Deadline = default;
        p.Step = 0;
        p.Revision++;
    }

    private EntityUid? FreightCart(EntityUid user)
    {
        if (!TryComp<PullerComponent>(user, out var puller) || puller.Pulling is not { } cart ||
            !MayRide(cart) || MetaData(cart).EntityPrototype?.ID != "MedievalCart" ||
            !_interaction.InRangeUnobstructed(user, cart, overlapCheck: false) ||
            !TryComp<StorageComponent>(cart, out var storage) || storage.StoredItems.Count == 0 ||
            HasStowaway(cart))
            return null;
        return cart;
    }

    // Containers can be nested. A passenger must never bypass the seat and consent checks as cargo.
    private bool HasStowaway(EntityUid item)
    {
        var children = Transform(item).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (HasComp<MobStateComponent>(child) || Account(child) != null || HasStowaway(child))
                return true;
        }
        return false;
    }

    private bool ShipCart(Project p, EntityUid user)
    {
        if (FreightCart(user) is not { } cart)
            return false;
        EnsureHaven();
        if (!TryLand(new EntityCoordinates(_haven, 0.5f, 5.5f), cart, null, out var at))
        {
            _popup.PopupEntity(Loc.GetString("rescue-gate-busy"), user, user);
            return false;
        }
        _transport.TransportUser(cart, at);
        p.Gate.Sent = true;
        p.Gate.Carts++;
        p.Cargo++;
        foreach (var item in Comp<StorageComponent>(cart).StoredItems.Keys)
            RecordFreight(p, item);
        return true;
    }

    private void RecordFreight(Project p, EntityUid item)
    {
        var name = FormattedMessage.EscapeText(MetaData(item).EntityName);
        p.Gate.Manifest[name] = p.Gate.Manifest.GetValueOrDefault(name) + 1;
    }

    private string FreightSummary(Project p)
    {
        var names = p.Gate.Manifest.OrderByDescending(pair => pair.Value).Take(8)
            .Select(pair => Loc.GetString("rescue-gate-item", ("item", pair.Key), ("count", pair.Value)));
        return Loc.GetString("rescue-gate-result", ("carts", p.Gate.Carts), ("items", string.Join(", ", names)),
            ("other", Math.Max(0, p.Gate.Manifest.Count - 8)));
    }
}
