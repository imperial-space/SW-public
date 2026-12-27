using System.Linq;
using Content.Shared.Buckle.Components;
using Content.Shared.Imperial.Medieval.AreaMarker;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Content.Shared.Nutrition;
using Robust.Shared.Map;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class TavernBookComponent : Component;

[RegisterComponent]
public sealed partial class TavernPostComponent : Component;

[RegisterComponent]
public sealed partial class TavernMealComponent : Component
{
    internal EntityUid Book;
}

public sealed partial class LastBellsSystem
{
    private readonly Dictionary<EntityUid, TavernLedger> _books = new();
    private readonly Dictionary<string, TavernOrder> _pledged = new();
    private readonly Dictionary<string, TavernLedger> _assistance = new();
    private readonly HashSet<string> _finishedErrands = new();
    private readonly HashSet<(NetUserId, string)> _observed = new();
    private readonly Dictionary<NetUserId, (TimeSpan Until, string Area)> _reports = new();
    private TimeSpan _bookSearch;
    private int _orderSerial;

    internal IEnumerable<TavernLedger> Taverns => _books.Values;
    private IEnumerable<TavernOrder> Errands => Taverns.SelectMany(t => t.Orders);
    private bool Keeper(EntityUid u) => Occupation(u) is "MedievalInnkeeper" or "MedievalInnkeeperN" or "MedievalInnkeeperAssistant";
    private bool Staffed(TavernLedger t) => People().Any(u => InReach(u, t.Book, 25) && Keeper(u));
    private string ErrandName(TavernOrder o) => Loc.GetString("tavern-title-" + o.Kind.ID);
    private string District(TavernOrder o) => Loc.GetString("road-title-" + o.Kind.District.Id);

    private void InitializeTaverns()
    {
        SubscribeLocalEvent<TavernBookComponent, ActivateInWorldEvent>(OnTavernActivate);
        SubscribeLocalEvent<TavernPostComponent, ActivateInWorldEvent>(OnTavernActivate);
        SubscribeLocalEvent<TavernBookComponent, InteractUsingEvent>(OnTavernWithItem);
        SubscribeLocalEvent<TavernPostComponent, InteractUsingEvent>(OnTavernWithItem);
        SubscribeLocalEvent<TavernMealComponent, IngestedEvent>(OnMeal);
        SubscribeNetworkEvent<TavernCommand>(OnTavernCommand);
    }

    private void ResetTaverns()
    {
        _books.Clear();
        _assistance.Clear();
        _pledged.Clear();
        _finishedErrands.Clear();
        _observed.Clear();
        _reports.Clear();
        _tavernReaders.Clear();
        _errandGuides.Clear();
        _bookSearch = default;
    }

    internal void FindTaverns()
    {
        // Several neighbouring area triggers mark different entrances to the same inn.
        foreach (var (uid, _) in Actors<TavernBookComponent>())
            if (Present(uid))
                _books.TryAdd(uid, new TavernLedger(uid));
        foreach (var (uid, area) in Actors<AreaMarkerComponent>().ToArray())
        {
            if (area.AreaName != "area-map1-tavern" || Transform(uid).GridUid is not { } grid ||
                _books.Keys.Any(b => Present(b) && InReach(b, uid, 24)))
                continue;
            var here = _transform.ToCoordinates(grid, _transform.GetMapCoordinates(uid));
            foreach (var offset in Directions.SelectMany(d => new[] { d * 2, d, d * 3 }))
            {
                var place = here.Offset(offset);
                if (!Open(place) || _lookup.GetEntitiesInRange(place, 0.4f).Any(u =>
                    HasComp<TavernBookComponent>(u) || HasComp<RescueBoardComponent>(u) || HasComp<StrapComponent>(u)))
                    continue;
                var book = Spawn("MedievalTavernBook", place);
                _books.Add(book, new TavernLedger(book));
                break;
            }
        }
        foreach (var t in Taverns)
            RefreshIdeas(t);
    }

    private bool AvailableErrand(TavernErrandPrototype kind) => !_finishedErrands.Contains(kind.ID) &&
        !Errands.Any(o => o.Kind.ID == kind.ID) && kind.Cost is >= 1 and <= 3 &&
        kind.Stages.Count is >= 1 and <= 3 && _prototypes.HasIndex(kind.Reward);

    private void RefreshIdeas(TavernLedger t, bool rotate = false)
    {
        var old = t.Ideas.Select(o => o.Kind.ID).ToHashSet();
        t.Ideas.RemoveAll(o => rotate || !AvailableErrand(o.Kind));
        if (t.Ideas.Count == 3 && t.Ideas.Any(o => o.Kind.Cost == 1))
            return;
        var pool = _prototypes.EnumeratePrototypes<TavernErrandPrototype>()
            .Where(AvailableErrand).OrderByDescending(k => OpenRoads.Any(b => b.Kind.ID == k.District.Id))
            .ThenBy(k => old.Contains(k.ID)).ThenBy(_ => _random.Next()).ToList();
        if (t.Ideas.All(o => o.Kind.Cost != 1) && pool.Any(k => k.Cost == 1))
        {
            if (t.Ideas.Count == 3)
                t.Ideas.RemoveAt(2);
            var simple = pool.FirstOrDefault(k => k.Cost == 1 && t.Ideas.All(o => o.Kind.District != k.District))
                         ?? pool.First(k => k.Cost == 1);
            t.Ideas.Insert(0, new TavernOrder(++_orderSerial, simple, t));
        }
        while (t.Ideas.Count < 3)
        {
            var next = pool.FirstOrDefault(k => t.Ideas.All(o => o.Kind.District != k.District));
            if (next == null)
                break;
            t.Ideas.Add(new TavernOrder(++_orderSerial, next, t));
        }
    }

    private void UpdateTaverns()
    {
        if (_bookSearch <= Now)
        {
            _bookSearch = Now + Seconds(30);
            FindTaverns();
        }
        foreach (var t in Taverns.ToArray())
        {
            if (!Present(t.Book))
            {
                foreach (var order in t.Orders.ToArray())
                    CloseErrand(order, true);
                _books.Remove(t.Book);
                continue;
            }
            t.TickBalance(Now);
            foreach (var order in t.Orders.ToArray())
                TickErrand(order);
        }
        UpdateTavernMenus();
    }

    internal void MarkDish(EntityUid kitchen, EntityUid dish)
    {
        foreach (var t in Taverns)
        {
            if (!Present(t.Book) || !InReach(kitchen, t.Book, 18))
                continue;
            EnsureComp<TavernMealComponent>(dish).Book = t.Book;
            return;
        }
    }

    private void OnMeal(EntityUid uid, TavernMealComponent meal, ref IngestedEvent ev)
    {
        if (ev.ForceFed || !_books.TryGetValue(meal.Book, out var t) || !Present(t.Book) ||
            !InReach(ev.Target, t.Book, 18) || !_players.TryGetSessionByEntity(ev.Target, out var guest))
            return;
        t.Meals[guest.UserId] = Now + Seconds(600);
    }

    private void Observe(EntityUid user, string fact, string area)
    {
        if (_books.Count > 0 && _players.TryGetSessionByEntity(user, out var session) &&
            _observed.Add((session.UserId, fact)))
            _reports[session.UserId] = (Now + Seconds(1200), area);
    }

    private EntityUid SingleDressing(EntityCoordinates at)
    {
        var item = Spawn("MedievalBeeHoneyBandage", at);
        _stacks.SetCount(item, 1);
        return item;
    }

    private void TavernAidFor(TavernOrder o, Blockade b)
    {
        if (!_assistance.TryAdd(b.Kind.ID, o.Ledger))
            return;
        b.Aid = o.Kind.Aid;
        b.Revision++;
        if (b.Aid == TavernAid.Lookout && b.Wake > Now)
            b.Wake += Seconds(15);
        var food = b.Aid == TavernAid.Rations;
        if (food || b.Aid == TavernAid.Remedy || b.Aid == TavernAid.Lookout && b.Wake != default && b.Wake <= Now)
        {
            for (var i = 0; i < (food ? 3 : 2); i++)
                b.Cargo.Add(food ? Spawn("MedievalFoodBreadRyeSlice", b.At(i % 2)) : SingleDressing(b.At(i)));
        }
        if (b.Aid == TavernAid.Ambush)
            foreach (var uid in b.Enemies)
                if (TryComp<RoadThreatComponent>(uid, out var enemy))
                {
                    enemy.Slowed = true;
                    _movement.RefreshMovementSpeedModifiers(uid);
                }
        Announce(Loc.GetString("tavern-aid-news", ("road", RoadName(b)), ("aid", Loc.GetString("tavern-aid-" + b.Aid))));
    }

    private void RoadCleared(Blockade b, bool cleared)
    {
        if (!_assistance.Remove(b.Kind.ID, out var t) || !cleared)
            return;
        t.Add(2);
        t.Write(Loc.GetString("tavern-cleared", ("road", RoadName(b))));
    }
}
