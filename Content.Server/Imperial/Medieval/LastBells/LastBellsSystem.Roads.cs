using System.Linq;
using System.Numerics;
using Content.Server.Imperial.Medieval.Trading;
using Content.Shared.Damage;
using Content.Shared.Examine;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Content.Shared.Imperial.Medieval.Trading;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Robust.Shared.Map;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class RoadThreatComponent : Component
{
    internal int Road;
    internal bool Slowed;
}

[RegisterComponent]
public sealed partial class RoadSignalComponent : Component
{
    internal int Road;
}

public sealed partial class LastBellsSystem
{
    internal sealed class Blockade(int id, TradingMarketComponent book, RoadCrisisPrototype kind, EntityCoordinates center,
        int count, bool solo, TimeSpan deadline)
    {
        internal readonly int Id = id;
        internal readonly TradingMarketComponent Book = book;
        internal readonly RoadCrisisPrototype Kind = kind;
        internal readonly EntityCoordinates Center = center;
        internal readonly int Count = count;
        internal readonly bool Solo = solo;
        internal readonly TimeSpan Deadline = deadline;
        internal readonly HashSet<EntityUid> Enemies = new();
        internal readonly HashSet<Devotion> Helpers = new();
        internal readonly EntityUid[] Signals = new EntityUid[2];
        internal readonly List<EntityUid> Cargo = new();
        internal RoadContract Contract = new();
        internal int Kills, Revision, Side;
        internal bool Prepared;
        internal TavernAid? Aid;
        internal bool Scouted;
        internal int Warning => (Aid == TavernAid.Lookout ? 30 : 15) + (Scouted ? 12 : 0);
        internal TimeSpan Wake, NextWave, Blocked;
        internal EntityCoordinates At(int side) => Center.Offset(Vector2.UnitX * (side == 0 ? -4 : 4));
    }

    private readonly Dictionary<int, Blockade> _roads = new();
    private readonly HashSet<string> _usedRoads = new();
    private readonly List<MapCoordinates> _pastCamps = new();
    private TimeSpan _nextRoad;
    private int _roadSerial;
    internal IEnumerable<Blockade> OpenRoads => _roads.Values;
    private TradingSystem Market => EntityManager.System<TradingSystem>();
    private string RoadName(Blockade b) => Loc.GetString("road-title-" + b.Kind.ID);
    private string RoadGoods(Blockade b) => Loc.GetString("road-goods-" + b.Kind.ID);
    private bool CloseTo(Blockade b, EntityUid user, float range) => Present(user) && Present(b.Center.EntityId) &&
        _transform.GetMapCoordinates(user).InRange(b.Center.ToMap(EntityManager, _transform), range);

    private void InitializeRoads()
    {
        InitializeContracts();
        SubscribeLocalEvent<RoadThreatComponent, DamageChangedEvent>(OnRoadHit, before: [typeof(MobThresholdSystem)]);
        SubscribeLocalEvent<RoadThreatComponent, MobStateChangedEvent>(OnRoadDeath);
        SubscribeLocalEvent<RoadThreatComponent, RefreshMovementSpeedModifiersEvent>((_, comp, ev) =>
        {
            if (comp.Slowed)
                ev.ModifySpeed(0.55f);
        });
        SubscribeLocalEvent<RoadThreatComponent, ExaminedEvent>((uid, comp, ev) =>
        {
            if (_roads.TryGetValue(comp.Road, out var b))
                ev.PushText(Loc.GetString("road-mark", ("name", RoadName(b))));
        });
        SubscribeLocalEvent<RoadSignalComponent, ActivateInWorldEvent>(OnRoadSignal);
    }

    private void ResetRoads()
    {
        _roads.Clear();
        _pastCamps.Clear();
        _usedRoads.Clear();
        _nextRoad = default;
        ResetContracts();
    }

    private void UpdateRoads()
    {
        foreach (var b in _roads.Values.ToArray())
            TickRoad(b);
        UpdateContracts();

        if (Now < _nextRoad || _ticker.RoundDuration() < TimeSpan.FromMinutes(6))
            return;
        _nextRoad = Now + Seconds(30);
        ScheduleRoads(_surfaceBarrier, People().Count(), new Random(_random.Next()));
    }

    internal void ScheduleRoads(EntityUid barrier, int population, Random rng)
    {
        if (population <= 0 || !Present(barrier) || Market.RoadMarket is not { } market ||
            market.GuildPurchases.Count == 0)
            return;
        var limit = population >= 20 ? 2 : 1;
        var stock = market.Offers.Values.Where(o => o.Side == TradingOfferSide.Sell &&
            o.ParticipantKind == TradingParticipantKind.Guild)
            .Select(o => o.Product).ToHashSet();
        var pool = _prototypes.EnumeratePrototypes<RoadCrisisPrototype>()
            .Where(k => !_usedRoads.Contains(k.ID) && k.Products.Any(stock.Contains))
            .OrderByDescending(k => k.Products.Any(market.GuildPurchases.Contains)).ThenBy(_ => rng.Next()).ToList();
        if (pool.Count == 0)
            return;
        var sites = FindSites(barrier, rng);
        foreach (var kind in pool)
        {
            if (_roads.Count >= limit)
                break;
            var site = sites.Where(s => !s.DisasterAnchor && !s.ProjectAnchor && SafeRoad(s.Position))
                .OrderByDescending(s => kind.Waterfront && s.Lowland).ThenBy(_ => rng.Next()).FirstOrDefault();
            if (site == null)
                break;
            if (StartRoad(kind, site.Position, population) != null)
                _nextRoad = Now + Seconds(rng.Next(1200, 1801));
        }
    }

    private bool RoadInDanger(MapCoordinates world) => _fronts.Any(f => !f.Done && Present(f.Site.Position.EntityId) &&
        f.Site.Position.ToMap(EntityManager, _transform).InRange(world, 42));

    private bool SafeRoad(EntityCoordinates center)
    {
        var world = center.ToMap(EntityManager, _transform);
        return !_pastCamps.Any(c => c.InRange(world, 20)) &&
               !RoadInDanger(world) && !ErrandNearby(world) &&
               !_projects.Any(p => Available(p) && p.Center.ToMap(EntityManager, _transform).InRange(world, 24)) &&
               !People().Any(u => _transform.GetMapCoordinates(u).InRange(world, 12));
    }

    internal Blockade? StartRoad(RoadCrisisPrototype kind, EntityCoordinates center, int population)
    {
        if (Market.RoadMarket is not { } market || !Present(center.EntityId) || !Safe(center) ||
            _usedRoads.Contains(kind.ID) || kind.Products.Any(market.RoadRates.ContainsKey) ||
            !kind.Products.Any(p => market.CommonCommodities.ContainsKey(p)) ||
            kind.Percent is < 1 or > 50 || !_prototypes.HasIndex(kind.Enemy))
            return null;

        var count = population switch { <= 2 => 2, <= 9 => 3, <= 19 => 4, _ => 5 };
        var b = new Blockade(++_roadSerial, market, kind, center, count, population <= 2, Now + Seconds(1080));
        b.Side = _random.Next(2);
        _roads.Add(b.Id, b);
        _usedRoads.Add(kind.ID);
        _pastCamps.Add(center.ToMap(EntityManager, _transform));
        PlaceSignals(b);
        if (_scouts > 0)
        {
            _scouts--;
            ScoutRoad(b);
        }
        for (var i = 0; i < kind.Cargo.Count; i++)
        {
            var offset = i % 2 == 0 ? i + 2 : -i - 1;
            var at = center.Offset(Vector2.UnitY * offset);
            if (Open(at))
                b.Cargo.Add(Spawn(kind.Cargo[i], at));
        }
        Market.SetRoadRate(kind.Products, kind.Percent);
        Announce(Loc.GetString("road-open", ("name", RoadName(b)), ("goods", RoadGoods(b)),
            ("rate", kind.Percent), ("count", count)));
        if (_pledged.Remove(b.Kind.ID, out var order))
            TavernAidFor(order, b);
        foreach (var t in Taverns)
            RefreshIdeas(t, true);
        return b;
    }

    private void PlaceSignals(Blockade b)
    {
        for (var i = 0; i < b.Signals.Length; i++)
        {
            if (Present(b.Signals[i]))
                continue;
            var pole = b.Signals[i] = Spawn("MedievalRoadSignal", b.At(i));
            Comp<RoadSignalComponent>(pole).Road = b.Id;
        }
    }

    private void OnRoadSignal(Entity<RoadSignalComponent> entity, ref ActivateInWorldEvent ev)
    {
        var (uid, signal) = entity;
        if (ev.Handled || !_roads.TryGetValue(signal.Road, out var b) || !Reach(ev.User, uid))
            return;
        ev.Handled = true;
        if (b.Wake == default)
            b.Wake = Now + Seconds(b.Warning);
        if (!b.Prepared && Now < b.Wake && Now < b.Deadline && uid == b.Signals[b.Side])
        {
            b.Prepared = true;
            b.Revision++;
            CreditRoad(b, ev.User);
            _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", b.Center);
            _popup.PopupEntity(Loc.GetString("road-ready"), ev.User, ev.User);
        }
        else
            _popup.PopupEntity(RoadHint(b), ev.User, ev.User);
    }

    internal void TickRoad(Blockade b)
    {
        if (Now >= b.Deadline || !Present(b.Center.EntityId) || Market.RoadMarket != b.Book ||
            RoadInDanger(b.Center.ToMap(EntityManager, _transform)))
        {
            EndRoad(b, false);
            return;
        }
        PlaceSignals(b);
        if (b.Contract.ReleaseMissing(Now, IsWorkerHere))
            b.Revision++;

        if (b.Wake == default)
        {
            var nearby = People().Where(u => CloseTo(b, u, 10)).ToList();
            if (nearby.Count == 0)
                return;
            b.Wake = Now + Seconds(b.Warning);
            foreach (var user in nearby)
                _popup.PopupEntity(RoadHint(b), user, user);
        }
        if (Now < b.Wake)
            return;

        foreach (var uid in b.Enemies.ToArray())
        {
            if (!Present(uid))
            {
                b.Enemies.Remove(uid);
                continue;
            }
            if (!CloseTo(b, uid, 16) && !_players.TryGetSessionByEntity(uid, out _))
                _transform.SetCoordinates(uid, b.Center);
        }
        if (Now < b.NextWave || b.Kills + b.Enemies.Count >= b.Count)
            return;
        var tactic = b.Prepared ? b.Kind.Tactic : (RoadTactic?) null;
        var firstWave = (b.Count + 1) / 2;
        if (b.Solo && b.Enemies.Count > 0 ||
            tactic == RoadTactic.Divide && b.Kills < firstWave && b.Kills + b.Enemies.Count >= firstWave)
            return;
        var limit = b.Solo || tactic == RoadTactic.Scatter ? 1 :
            tactic == RoadTactic.Divide && b.Kills < firstWave ? firstWave - b.Kills - b.Enemies.Count : b.Count;
        var spawned = 0;
        var side = tactic == RoadTactic.Lure ? b.Side : (b.Enemies.Count + b.Kills) % 2;
        foreach (var slot in new[] { 5, -5, 3, -3, 4, -4, 2, -2, 1, -1 })
        {
            if (spawned >= limit || b.Kills + b.Enemies.Count == b.Count)
                break;
            if (tactic == RoadTactic.Lure && slot < 0)
                continue;
            var at = b.Center.Offset(Vector2.UnitX * (side == 0 ? -slot : slot));
            if (!Open(at))
                continue;
            var uid = Spawn(b.Kind.Enemy, at);
            var target = Comp<RoadThreatComponent>(uid);
            target.Road = b.Id;
            b.Enemies.Add(uid);
            spawned++;
            if (tactic == RoadTactic.Snare || b.Aid == TavernAid.Ambush)
            {
                target.Slowed = true;
                _movement.RefreshMovementSpeedModifiers(uid);
            }
            if (tactic == RoadTactic.Weaken)
                Hurt(uid, "Blunt", EntityManager.System<MobThresholdSystem>().GetThresholdForState(uid, MobState.Dead).Int() / 3);
        }

        b.NextWave = Now + Seconds(tactic == RoadTactic.Scatter ? 9 : 2);
        if (spawned != 0)
            b.Blocked = default;
        else if (b.Blocked == default)
            b.Blocked = Now;
        else if (Now - b.Blocked >= Seconds(30))
            EndRoad(b, false);
    }

    private void OnRoadHit(EntityUid uid, RoadThreatComponent target, DamageChangedEvent args)
    {
        if (args.DamageIncreased && args.Origin is { } attacker && _roads.TryGetValue(target.Road, out var b) &&
            b.Enemies.Contains(uid))
            CreditRoad(b, attacker);
    }

    private void OnRoadDeath(EntityUid uid, RoadThreatComponent target, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead || !_roads.TryGetValue(target.Road, out var b) || !b.Enemies.Remove(uid))
            return;
        b.Kills++;
        b.Revision++;
        if (b.Kills == b.Count)
            EndRoad(b, Now < b.Deadline);
    }

    internal void EndRoad(Blockade b, bool cleared)
    {
        if (!_roads.Remove(b.Id))
            return;
        if (Market.RoadMarket == b.Book)
            Market.SetRoadRate(b.Kind.Products, 0);
        if (cleared && _election.Phase != ElectionPhase.Closed)
            foreach (var vow in b.Helpers)
                if (!vow.Ended)
                    vow.Merits.Add(Merit.Threat);
        SettleRoad(b, cleared);
        RoadCleared(b, cleared);
        foreach (var uid in b.Enemies.Concat(b.Signals).Concat(b.Cargo))
            if (Present(uid) && !_players.TryGetSessionByEntity(uid, out _))
                QueueDel(uid);
        Announce(Loc.GetString(cleared ? "road-solved" : "road-bypass", ("name", RoadName(b)), ("goods", RoadGoods(b))));
    }
}
