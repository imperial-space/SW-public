using System.Linq;
using System.Numerics;
using Content.Shared.DoAfter;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private static readonly string[] PostIds = ["MedievalTavernWest", "MedievalTavernCentre", "MedievalTavernEast"];
    private readonly Dictionary<EntityUid, (NetUserId Owner, TavernOrder Order, MapId Map)> _errandGuides = new();

    private bool ErrandNearby(MapCoordinates at) => Errands.Any(o => o.Sites.Any(p =>
        Present(p.EntityId) && p.ToMap(EntityManager, _transform).InRange(at, 16)));

    private bool PlanErrand(TavernOrder o)
    {
        var book = o.Ledger.Book;
        var origin = _transform.GetMapCoordinates(book);
        var road = OpenRoads.FirstOrDefault(b => b.Kind.ID == o.Kind.District.Id);
        var goal = road?.Center.ToMap(EntityManager, _transform) ?? origin;
        var sites = FindSites(book, new Random(_random.Next()))
            .Select(s => s.Position)
            .Where(p =>
            {
                var world = p.ToMap(EntityManager, _transform);
                return world.MapId == origin.MapId && !origin.InRange(world, 12) && !ErrandNearby(world) &&
                       !RoadInDanger(world) && !OpenRoads.Any(b => b.Center.ToMap(EntityManager, _transform).InRange(world, 20));
            })
            .OrderBy(p => Vector2.DistanceSquared(p.ToMap(EntityManager, _transform).Position, goal.Position))
            .Take(o.Kind.Stages.Count).ToList();
        if (sites.Count == 0)
            return false;
        // A small map can reuse a clearing after the previous station has been removed.
        for (var i = 0; i < o.Kind.Stages.Count; i++)
            o.Sites.Add(sites[i % sites.Count]);
        return true;
    }

    internal bool PostErrand(TavernOrder o)
    {
        var t = o.Ledger;
        if (!t.Ideas.Contains(o) || !t.Fits(o) || !AvailableErrand(o.Kind) || !PlanErrand(o))
            return false;
        o.Deadline = Now + Seconds(180);
        o.Revision++;
        t.Orders.Add(o);
        foreach (var book in Taverns)
            RefreshIdeas(book);
        return true;
    }

    private const string ErrandStorage = "tavern-gear";

    private bool CanPack(EntityUid item) => Present(item) && !Errands.Any(o => o.Parcel == item || o.Gear == item) &&
        !HasComp<Content.Shared.Mobs.Components.MobStateComponent>(item);

    internal bool AttachGear(TavernOrder o, EntityUid user, EntityUid item)
    {
        if (o.Paid || Present(o.Gear) || !CanPack(item) || !Reach(user, o.Ledger.Book) ||
            _hands.GetActiveItem(user) != item)
            return false;
        var storage = EntityManager.System<SharedContainerSystem>().EnsureContainer<Container>(o.Ledger.Book, ErrandStorage);
        if (!_hands.TryDropIntoContainer(user, item, storage))
            return false;
        o.Gear = item;
        return true;
    }

    private void ReleaseGear(TavernOrder o, EntityUid? runner = null)
    {
        if (!Present(o.Gear) || !Present(o.Ledger.Book))
            return;
        var containers = EntityManager.System<SharedContainerSystem>();
        var storage = containers.EnsureContainer<Container>(o.Ledger.Book, ErrandStorage);
        if (!storage.Contains(o.Gear) || !containers.Remove(o.Gear, storage, force: true))
            return;
        if (runner is { } user)
            _hands.PickupOrDrop(user, o.Gear);
        o.Gear = default;
    }

    internal bool TakeErrand(TavernOrder o, EntityUid user, NetUserId id)
    {
        var t = o.Ledger;
        if (!t.Orders.Contains(o) || o.Deadline <= Now || o.Owner != null || o.Guest != null && o.Guest != id ||
            Errands.Any(e => e.Member(id)) || !Reach(user, t.Book) || !o.Paid && !t.Pay(o))
            return false;
        o.Owner = id;
        o.Runner = user;
        o.MissingSince = null;
        o.Deadline = Now + Seconds(o.Kind.Minutes * 60);
        if (o.Packed)
            _hands.PickupOrDrop(user, Spawn("MedievalFoodSoupGarlic", Transform(user).Coordinates));
        o.Packed = false;
        ReleaseGear(o, user);
        StartStation(o);
        return true;
    }

    private EntityCoordinates PostAt(TavernOrder o, int i) =>
        o.Sites[o.Stage].Offset(Vector2.UnitX * ((i - 1) * 4));

    private void PaintPosts(TavernOrder o)
    {
        var appearance = EntityManager.System<SharedAppearanceSystem>();
        var p = o.Puzzle;
        for (var i = 0; i < 3; i++)
        {
            if (!Present(o.Nodes[i]))
                continue;
            var symbol = o.Task switch
            {
                TavernTask.Lights => (p.Lights & 1 << i) != 0 ? "Torch" : "Kettle",
                TavernTask.Scales => (p.Progress & 1 << i) != 0 ? "Load" : "Crate",
                TavernTask.Brace => i == 1 ? "Smith" : "Shield",
                TavernTask.Trade => i == 1 ? "Table" : "Market",
                TavernTask.Relay or TavernTask.Sprint => p.Progress == 0 && p.Pattern[0] == i ? "Load" : "Crate",
                TavernTask.Cups => "Cups",
                TavernTask.Mirror => "Table",
                _ when (p.Seen & 1 << i) != 0 => "Inspected",
                _ => o.Kind.District.Id switch
                {
                    "K01" => "Bread",
                    "K02" => "Smith",
                    "K04" or "K07" => "Herbs",
                    "K05" => "Mug",
                    "K08" => "Market",
                    "K09" => "Guard",
                    "K10" => "Kettle",
                    _ => "Tavern",
                },
            };
            appearance.SetData(o.Nodes[i], TavernPostVisuals.Symbol, symbol);
        }
    }

    private void PlacePosts(TavernOrder o)
    {
        var changed = false;
        for (var i = 0; i < 3; i++)
        {
            if (Present(o.Nodes[i]))
                continue;
            o.Nodes[i] = Spawn(PostIds[i], PostAt(o, i));
            changed = true;
        }
        if (changed)
            PaintPosts(o);
    }

    private void ClearStation(TavernOrder o)
    {
        foreach (var node in o.Nodes)
            if (Present(node))
                QueueDel(node);
        Array.Clear(o.Nodes);
        if (Present(o.Parcel))
            QueueDel(o.Parcel);
        o.Parcel = default;
    }

    private void StartStation(TavernOrder o)
    {
        o.Revision++;
        if (!o.Returning)
        {
            o.Puzzle.Start(o.Task, new Random(_random.Next()));
            PlacePosts(o);
        }
        foreach (var user in new[] { o.Owner, o.Partner })
            if (user is { } id && _players.TryGetSessionById(id, out var session) &&
                session.AttachedEntity is { } body && Living(body))
                TrackErrand(body, session, o);
    }

    private void TickErrand(TavernOrder o)
    {
        if (o.Sites.Skip(o.Stage).Any(p => !Present(p.EntityId) || RoadInDanger(p.ToMap(EntityManager, _transform))) ||
            !o.Returning && Enumerable.Range(0, 3).Any(i => !Open(PostAt(o, i))))
        {
            CloseErrand(o, true);
            return;
        }
        if (o.Deadline <= Now)
        {
            CloseErrand(o);
            return;
        }
        if (o.Owner is not { } id)
            return;
        if (!_players.TryGetSessionById(id, out var owner) || owner.AttachedEntity != o.Runner || !Living(o.Runner))
        {
            if (o.MissingSince == null)
            {
                o.MissingSince = Now;
                o.Revision++;
            }
            if (Now - o.MissingSince >= Seconds(90))
                ReplaceRunner(o);
        }
        else
            o.MissingSince = null;
        if (o.Partner is { } partner && !IsWorkerHere(partner))
        {
            o.Partner = null;
            o.Revision++;
        }
        if (o.Owner == null || o.Returning)
            return;
        PlacePosts(o);
        if (o.Task is TavernTask.Sprint or TavernTask.Relay && o.Puzzle.Progress > 0 &&
            (!Present(o.Parcel) || o.Puzzle.Until != default && Now >= o.Puzzle.Until))
            RetryStation(o);
    }

    private void ReplaceRunner(TavernOrder o)
    {
        ClearStation(o);
        o.Guest = o.Partner = o.Owner = null;
        o.MissingSince = null;
        o.Recipient = "";
        o.Recruiting = false;
        o.Deadline = Now + Seconds(180);
        o.Revision++;
    }

    private void CloseErrand(TavernOrder o, bool lost = false)
    {
        if (!o.Ledger.Orders.Remove(o))
            return;
        ClearStation(o);
        ReleaseGear(o);
        if (lost && o.Paid)
            o.Ledger.Add(o.Kind.Cost);
        if (o.Stake > 0 && o.Payer is { } payer)
        {
            _credits[payer] = _credits.GetValueOrDefault(payer) + o.Stake;
            Receipt(payer, Loc.GetString("tavern-refund", ("amount", o.Stake)));
        }
        if (!_finishedErrands.Contains(o.Kind.ID))
        {
            var line = Loc.GetString(lost ? "tavern-lost" : "tavern-ended", ("title", ErrandName(o)));
            o.Ledger.Write(line);
            TellCrew(o, line);
        }
        foreach (var (uid, route) in _errandGuides.ToArray())
            if (route.Order == o)
                StopRoute(uid);
    }

    private void TellCrew(TavernOrder o, string line)
    {
        foreach (var member in new[] { o.Owner, o.Partner })
            if (member is { } id && _players.TryGetSessionById(id, out var session))
                _messages.DispatchServerMessage(session, line);
    }

    private bool CanHelpRoad(TavernOrder o) => !_assistance.ContainsKey(o.Kind.District.Id) &&
        !_pledged.ContainsKey(o.Kind.District.Id) && (!_usedRoads.Contains(o.Kind.District.Id) ||
            OpenRoads.Any(b => b.Kind.ID == o.Kind.District.Id));

    internal bool TurnIn(TavernOrder o, EntityUid user, NetUserId id)
    {
        var t = o.Ledger;
        if (!t.Orders.Contains(o) || !o.Returning || o.Owner != id || o.Runner != user ||
            !Reach(user, t.Book) || o.Deadline <= Now || !_finishedErrands.Add(o.Kind.ID))
            return false;
        t.Completed.Add(o.Kind.ID);
        if (o.Kind.Cost > 1 && t.Districts.Add(o.Kind.District.Id))
            t.Add(1);
        _hands.PickupOrDrop(user, Spawn(o.Kind.Reward, Transform(user).Coordinates));
        if (o.Stake > 0)
        {
            Market.DeliverRevents(user, o.Stake);
            o.Stake = 0;
        }
        var effect = AidText(o);
        if (!CanHelpRoad(o))
            SingleDressing(Transform(t.Book).Coordinates);
        else if (OpenRoads.FirstOrDefault(b => b.Kind.ID == o.Kind.District.Id) is { } road)
            TavernAidFor(o, road);
        else
            _pledged.Add(o.Kind.District.Id, o);
        var line = Loc.GetString("tavern-done", ("title", ErrandName(o)), ("effect", effect));
        t.Write(line);
        TellCrew(o, line);
        CloseErrand(o);
        return true;
    }

    private void RetryStation(TavernOrder o)
    {
        if (Present(o.Parcel))
            QueueDel(o.Parcel);
        o.Parcel = default;
        o.Puzzle.Start(o.Task, new Random(_random.Next()));
        o.Revision++;
        PaintPosts(o);
        TellCrew(o, Loc.GetString("tavern-retry"));
    }

    private void SolvedStation(TavernOrder o)
    {
        ClearStation(o);
        o.Stage++;
        o.Ledger.Write(Loc.GetString("tavern-confirmed", ("title", ErrandName(o)), ("n", o.Stage)));
        StartStation(o);
    }

    internal void UsePost(TavernOrder o, EntityUid user, EntityUid post, NetUserId id, TavernAction action)
    {
        var index = Array.IndexOf(o.Nodes, post);
        if (index < 0 || !o.Member(id) || o.Returning || !Reach(user, post) || o.Deadline <= Now)
            return;
        var puzzle = o.Puzzle;
        if (o.Task is TavernTask.Brace or TavernTask.Trade)
        {
            if (action == TavernAction.Work && index == 1)
                WorkAlone(o, user, post);
            if (action != TavernAction.Partner || index == 1)
                return;
            if (puzzle.Until > Now && puzzle.Bracing != user && puzzle.Post != index &&
                Reach(puzzle.Bracing, o.Nodes[puzzle.Post]) &&
                _players.TryGetSessionByEntity(puzzle.Bracing, out var other) && o.Member(other.UserId) &&
                (o.Task != TavernTask.Trade || Occupation(puzzle.Bracing) != Occupation(user)))
            {
                SolvedStation(o);
                return;
            }
            puzzle.Until = Now + Seconds(12);
            puzzle.Bracing = user;
            puzzle.Post = index;
            o.Revision++;
            TellCrew(o, Loc.GetString("tavern-pair", ("side", Station(2 - index))));
            return;
        }
        if (action is not (TavernAction.Inspect or TavernAction.Select or TavernAction.Reset))
            return;
        if (o.Task is TavernTask.Relay or TavernTask.Sprint)
        {
            if (action == TavernAction.Reset && puzzle.Progress > 0)
            {
                RetryStation(o);
                return;
            }
            if (action != TavernAction.Select)
                return;
            if (puzzle.Progress != 0 && (!Present(o.Parcel) || !_hands.IsHolding(user, o.Parcel)))
            {
                _popup.PopupEntity(Loc.GetString("tavern-hold"), user, user);
                return;
            }
            if (puzzle.Progress == 0 && index == puzzle.Next(o.Task))
            {
                o.Parcel = Spawn("MedievalTavernParcel", Transform(user).Coordinates);
                if (!_hands.TryPickup(user, o.Parcel))
                {
                    QueueDel(o.Parcel);
                    _popup.PopupEntity(Loc.GetString("tavern-empty-hand"), user, user);
                    return;
                }
            }
        }
        else if (action == TavernAction.Reset)
            return;
        switch (puzzle.Press(o.Task, index, action == TavernAction.Inspect, Now))
        {
            case TavernResult.Solved:
                SolvedStation(o);
                break;
            case TavernResult.Mistake:
                RetryStation(o);
                break;
            case TavernResult.Changed:
                PaintPosts(o);
                o.Revision++;
                break;
            default:
                return;
        }
        _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", user);
    }

    private async void WorkAlone(TavernOrder o, EntityUid user, EntityUid post)
    {
        var revision = o.Revision;
        var work = new DoAfterArgs(EntityManager, user, 15, new AwaitedDoAfterEvent(), null, post)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };
        if (await _doAfter.WaitDoAfter(work) == DoAfterStatus.Finished && Reach(user, post) &&
            o.Revision == revision && o.Nodes[1] == post && o.Deadline > Now && o.Ledger.Orders.Contains(o) &&
            _players.TryGetSessionByEntity(user, out var session) && o.Member(session.UserId))
            SolvedStation(o);
    }

    private void TrackErrand(EntityUid user, ICommonSession session, TavernOrder o)
    {
        StopRoute(user);
        var routes = RoutesFrom(user);
        var goal = o.Returning ? _transform.GetMapCoordinates(o.Ledger.Book) :
            o.Sites[o.Stage].ToMap(EntityManager, _transform);
        var path = routes.To(goal);
        _errandGuides[user] = (session.UserId, o, routes.Origin.MapId);
        RaiseNetworkEvent(new FactionWaypointEvent(GetNetEntity(user), path?.Waypoint), session);
        _messages.DispatchServerMessage(session, Loc.GetString("tavern-route", ("name", ErrandName(o)),
            ("step", TaskHint(o)), ("direction", DirectionsTo(routes.Origin, path))));
    }
}
