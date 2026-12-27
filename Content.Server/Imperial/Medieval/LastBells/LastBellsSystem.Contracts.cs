using System.Linq;
using Content.Shared.Damage;
using Content.Server.Imperial.Medieval.Factions;
using Content.Server.Imperial.Medieval.Trading;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Imperial.Medieval.Trading;
using Content.Shared.Verbs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Utility;
using static Content.Shared.Imperial.Medieval.LastBells.RoadAction;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private readonly Dictionary<EntityUid, NetUserId> _readers = new();
    private readonly Dictionary<int, TradingMarketOffer?> _bestSavings = new();
    private readonly Dictionary<EntityUid, TimeSpan> _roadInput = new();
    private readonly Dictionary<NetUserId, int> _credits = new();
    private readonly Dictionary<NetUserId, List<string>> _receipts = new();
    private readonly Dictionary<EntityUid, (NetUserId Owner, Blockade Road, MapId Map)> _roadGuides = new();
    internal int ReventsDue(NetUserId user) => _credits.GetValueOrDefault(user);
    private bool RoadBusiness => _roads.Count > 0 || _credits.Count > 0 || _receipts.Count > 0;

    private void InitializeContracts()
    {
        SubscribeNetworkEvent<RoadCommand>(OnRoadCommand);
        SubscribeLocalEvent<TradingComponent, GetVerbsEvent<AlternativeVerb>>(OnPitContracts);
        SubscribeLocalEvent<LastBellGuideComponent, DamageChangedEvent>(OnRoadHeal, before: [typeof(MobThresholdSystem)]);
    }

    private void ResetContracts()
    {
        _readers.Clear();
        _bestSavings.Clear();
        _roadInput.Clear();
        _credits.Clear();
        _receipts.Clear();
        _roadGuides.Clear();
    }

    private void OnPitContracts(Entity<TradingComponent> entity, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (args.CanInteract && args.CanAccess)
            AddContractVerb(args.User, ref args);
    }

    private void AddContractVerb(EntityUid user, ref GetVerbsEvent<AlternativeVerb> args)
    {
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("road-title"),
            Act = () => ReadContracts(user),
        });
    }

    internal void ReadContracts(EntityUid user)
    {
        if (!Living(user) || !_players.TryGetSessionByEntity(user, out var session))
            return;
        _readers[user] = session.UserId;
        SendContracts(user, session, true);
    }

    private string? Occupation(EntityUid user) =>
        _mind.TryGetMind(user, out var mind, out _) && _job.MindTryGetJob(mind, out var job) ? job.ID : null;

    internal static bool MaySponsor(string? job) =>
        job is "MedievalTrader" or "MedievalTraderN" or "MedievalLegionTreasurer";

    private bool IsWorkerHere(NetUserId id) => _players.TryGetSessionById(id, out var session) &&
        session.AttachedEntity is { } actor && Living(actor);

    private void OnRoadHeal(EntityUid uid, LastBellGuideComponent component, DamageChangedEvent ev)
    {
        if (_roads.Count == 0 || ev.Origin is not { } healer || healer == uid || ev.DamageDelta is not { } delta || delta.GetTotal() >= 0 ||
            !_players.TryGetSessionByEntity(uid, out var patient))
            return;
        foreach (var b in _roads.Values)
            if (b.Enemies.Count > 0 && b.Contract.Crew.ContainsKey(patient.UserId) && CloseTo(b, uid, 20))
                CreditRoad(b, healer);
    }

    private void CreditRoad(Blockade b, EntityUid user)
    {
        if (!CloseTo(b, user, 20) || !_players.TryGetSessionByEntity(user, out var session))
            return;
        Observe(user, b.Kind.ID, RoadName(b));
        if (CurrentVow(user) is { } pilgrim)
            b.Helpers.Add(pilgrim.Vow);
        if (b.Contract.Crew.TryGetValue(session.UserId, out var worker) && !worker.Helped)
        {
            worker.Helped = true;
            b.Revision++;
            _messages.DispatchServerMessage(session, Loc.GetString("road-contributed", ("name", RoadName(b))));
        }
    }

    private void Receipt(NetUserId id, string line)
    {
        if (!_receipts.TryGetValue(id, out var list))
            _receipts[id] = list = new();
        list.Add(line);
        if (list.Count > 8)
            list.RemoveAt(0);
        if (_players.TryGetSessionById(id, out var session))
            _messages.DispatchServerMessage(session, line);
    }

    private void SettleRoad(Blockade b, bool cleared)
    {
        foreach (var (id, amount) in b.Contract.Settle(cleared))
        {
            _credits[id] = _credits.GetValueOrDefault(id) + amount;
            Receipt(id, Loc.GetString(b.Contract.Payments.ContainsKey(id) ? "road-refund" : "road-earned",
                ("name", RoadName(b)), ("amount", amount)));
        }
        foreach (var id in b.Contract.Crew.Keys)
            if (!cleared || !b.Contract.Crew[id].Helped)
                Receipt(id, Loc.GetString("road-no-pay", ("name", RoadName(b))));
    }

    private void OnRoadCommand(RoadCommand msg, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        var id = session.UserId;
        if (session.AttachedEntity is not { } user || !Living(user) ||
            !_readers.TryGetValue(user, out var reader) || reader != id)
            return;
        if (msg.Action == Close)
        {
            _readers.Remove(user);
            return;
        }

        if (_roadInput.GetValueOrDefault(user) > Now)
            return;
        _roadInput[user] = Now + TimeSpan.FromMilliseconds(200);
        if (msg.Action == Claim && _credits.Remove(id, out var amount))
        {
            Market.DeliverRevents(user, amount);
            Receipt(id, Loc.GetString("road-claimed", ("amount", amount)));
        }
        else if (_roads.TryGetValue(msg.Id, out var b) && b.Deadline > Now && b.Revision == msg.Revision &&
                 Present(b.Center.EntityId))
        {
            if (msg.Action == RoadAction.Guide)
                TrackRoad(user, session, b);
            else if (ContractAction(b, user, id, msg.Action))
            {
                b.Revision++;
                _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", user);
            }
        }
        SendContracts(user, session);
    }

    private bool ContractAction(Blockade b, EntityUid user, NetUserId id, RoadAction action)
    {
        var contract = b.Contract;
        var role = Occupation(user);
        var name = FormattedMessage.EscapeText(MetaData(user).EntityName);
        switch (action)
        {
            case PayOne or PayTwo or PayThree or Add:
                var slots = action switch { PayOne => 1, PayTwo => 2, PayThree => 3, _ => 0 };
                var travellers = People().Any(u => u != user && Occupation(u) == "MedievalTraveller");
                if (!contract.Fund(id, name, slots, MaySponsor(role), Now, travellers, cost =>
                {
                    if (Market.ReserveRevents(user, cost))
                        return true;
                    _popup.PopupEntity(Loc.GetString("road-short", ("amount", cost)), user, user);
                    return false;
                }))
                    return false;
                Receipt(id, Loc.GetString("road-deposit", ("name", RoadName(b)),
                    ("amount", contract.Slots * (slots == 0 ? RoadContract.Supplement : RoadContract.BaseShare))));
                if (slots > 0)
                    Announce(Loc.GetString("road-hiring", ("name", RoadName(b)), ("slots", slots),
                        ("share", contract.Share)));
                return true;
            case Cancel when contract.Sponsor == id && !contract.Signed:
                SettleRoad(b, false);
                b.Contract = new RoadContract();
                return true;
            case Join:
                if (!contract.Join(id, name, role == "MedievalTraveller", Now))
                    return false;
                Receipt(id, Loc.GetString("road-signed", ("name", RoadName(b)), ("amount", contract.Share)));
                return true;
            case Leave:
                return contract.Crew.Remove(id);
            default:
                return false;
        }
    }

    private string RoadHint(Blockade b)
    {
        var hint = Loc.GetString("road-tactic-" + b.Kind.ID);
        if (b.Prepared)
            return Loc.GetString("road-prepared", ("hint", hint));
        if (b.Wake != default && Now >= b.Wake)
            return Loc.GetString("road-fight");
        return Loc.GetString("road-prepare", ("hint", hint), ("side", Station(b.Side * 2)),
            ("seconds", b.Wake == default ? b.Warning : Left(b.Wake)));
    }

    private RoadCard MakeCard(Blockade b, EntityUid user, NetUserId id, RescueRoutes routes)
    {
        var c = b.Contract;
        var actions = new Dictionary<RoadAction, string> { [RoadAction.Guide] = Loc.GetString("road-guide") };
        var job = Occupation(user);
        if (c.Sponsor == null && MaySponsor(job))
        {
            foreach (var (action, n) in new[] { (PayOne, 1), (PayTwo, 2), (PayThree, 3) })
                actions.Add(action, Loc.GetString("road-pay", ("n", n), ("cost", n * RoadContract.BaseShare)));
        }
        if (c.Sponsor != null && !c.Signed)
        {
            if (c.Share + RoadContract.Supplement <= 300)
                actions.Add(Add, Loc.GetString("road-add", ("cost", c.Slots * RoadContract.Supplement)));
            if (c.Sponsor == id)
                actions.Add(Cancel, Loc.GetString("road-cancel"));
        }
        if (c.CanJoin(id, job == "MedievalTraveller", Now))
            actions.Add(Join, Loc.GetString("road-join", ("amount", c.Share)));
        if (c.Crew.ContainsKey(id))
            actions.Add(Leave, Loc.GetString("road-leave"));

        var contract = c.Sponsor == null ? Loc.GetString("road-free") :
            Loc.GetString("road-terms", ("sum", c.Total), ("share", c.Share), ("taken", c.Crew.Count), ("slots", c.Slots));
        if (c.ExclusiveUntil > Now)
            contract += "\n" + Loc.GetString("road-exclusive", ("seconds", Left(c.ExclusiveUntil)));
        if (b.Aid != null)
            contract += "\n" + Loc.GetString("tavern-aid-" + b.Aid);
        var lines = c.Payments.Values.Select(p => Loc.GetString("road-sponsor", ("player", p.Name),
            ("amount", p.Share * c.Slots))).Concat(c.Crew.Values.Select(w =>
                Loc.GetString(w.Helped ? "road-helped" : "road-worker", ("player", w.Name)))).ToList();
        var market = Market.RoadMarket;
        if (market != null)
        {
            // The book can hold thousands of offers. Share one scan per camp across all open windows.
            if (!_bestSavings.TryGetValue(b.Id, out var offer))
            {
                offer = market.Offers.Values.Where(o => o.ParticipantKind == TradingParticipantKind.Guild &&
                    o.Side == TradingOfferSide.Sell && b.Kind.Products.Contains(o.Product) && o.Quote > o.Price)
                    .MaxBy(o => o.Quote - o.Price);
                _bestSavings[b.Id] = offer;
            }
            if (offer != null && market.Commodities.TryGetValue(offer.CommodityId, out var item))
            {
                var factions = EntityManager.System<MedievalFactionsSystem>();
                int NetPrice(int gross) => gross - factions.GetGuildPurchaseRebate(user, gross);
                var cost = c.Total == 0 ? RoadContract.BaseShare : c.Total;
                var savings = NetPrice(offer.Quote) - NetPrice(offer.Price);
                if (savings > 0)
                    lines.Add(Loc.GetString("road-example", ("item", item.DisplayName), ("base", NetPrice(offer.Price)),
                        ("current", NetPrice(offer.Quote)), ("n", (int) Math.Ceiling((double) cost / savings))));
            }
        }

        var path = routes.To(b.Center.ToMap(EntityManager, _transform));
        return new RoadCard(b.Id, b.Revision, RoadName(b),
            Loc.GetString("road-rate", ("rate", b.Kind.Percent), ("goods", RoadGoods(b))),
            Loc.GetString("road-progress", ("done", b.Kills), ("count", b.Count), ("minutes", Left(b.Deadline) / 60),
                ("seconds", Left(b.Deadline) % 60), ("direction", DirectionsTo(routes.Origin, path))),
            contract, string.Join("\n", lines), RoadHint(b), actions);
    }

    private void SendContracts(EntityUid user, ICommonSession session, bool open = false)
    {
        var routes = RoutesFrom(user);
        var cards = _roads.Values.Where(b => Present(b.Center.EntityId))
            .Select(b => MakeCard(b, user, session.UserId, routes)).ToList();
        var history = _receipts.TryGetValue(session.UserId, out var entries)
            ? string.Join("\n", entries.AsEnumerable().Reverse()) : "";
        RaiseNetworkEvent(new RoadReport(GetNetEntity(user), cards, ReventsDue(session.UserId), history, open), session);
    }

    private void TrackRoad(EntityUid user, ICommonSession session, Blockade road)
    {
        StopRoute(user);
        var routes = RoutesFrom(user);
        var path = routes.To(road.Center.ToMap(EntityManager, _transform));
        _roadGuides[user] = (session.UserId, road, routes.Origin.MapId);
        RaiseNetworkEvent(new FactionWaypointEvent(GetNetEntity(user), path?.Waypoint), session);
        _messages.DispatchServerMessage(session, Loc.GetString("road-path", ("name", RoadName(road)),
            ("direction", DirectionsTo(routes.Origin, path))));
    }

    private void UpdateContracts()
    {
        _bestSavings.Clear();
        if (_readers.Count == 0 && _roadGuides.Count == 0 && _roadInput.Count == 0)
            return;
        foreach (var (user, current) in _roadGuides.ToArray())
        {
            if (!Living(user) || !_players.TryGetSessionByEntity(user, out var session) ||
                session.UserId != current.Owner || !_roads.ContainsKey(current.Road.Id))
                StopRoute(user);
            else if (Transform(user).MapID != current.Map)
                TrackRoad(user, session, current.Road);
        }
        foreach (var (user, owner) in _readers.ToArray())
        {
            if (Living(user) && _players.TryGetSessionByEntity(user, out var session) && owner == session.UserId)
                SendContracts(user, session);
            else
                _readers.Remove(user);
        }
        foreach (var user in _roadInput.Keys.Where(k => _roadInput[k] <= Now).ToArray())
            _roadInput.Remove(user);
    }
}
