using System.Linq;
using Content.Server.Light.Components;
using Content.Server.MagicBarrier.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Content.Shared.IgnitionSource;
using Content.Shared.Light.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.Mine;

public sealed partial class DeepMineSystem
{
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    private void InitializeHazards()
    {
        SubscribeLocalEvent<DeepMineWetComponent, RefreshMovementSpeedModifiersEvent>((_, _, ev) => ev.ModifySpeed(0.7f));
        SubscribeLocalEvent<DeepMineProtectedComponent, DamageModifyEvent>(WardDamage);
    }

    private void WardDamage(EntityUid uid, DeepMineProtectedComponent comp, ref DamageModifyEvent args)
    {
        foreach (var (ward, until) in _shift.Wards)
        {
            if (until <= Now || !Exists(ward) ||
                !_transform.GetMapCoordinates(ward).InRange(_transform.GetMapCoordinates(uid), 5f))
                continue;
            foreach (var type in new[] { "Heat", "Cold", "Shock" })
                if (args.Damage.DamageDict.TryGetValue(type, out var value) && value > 0)
                    args.Damage.DamageDict[type] = FixedPoint2.New(value.Float() * 0.85f);
            break;
        }
    }

    public void OnStarFall() => _shift.NextStar = Now + Sec(180);

    private void UpdateBarrier()
    {
        var barriers = EntityQueryEnumerator<MagicBarrierComponent>();
        _shift.Weak = false;
        if (!barriers.MoveNext(out _, out var barrier))
            return;
        if (!_shift.Ringing && barrier.Stability <= 100)
        {
            _shift.Ringing = true;
            News(Loc.GetString("deep-mine-barrier-echo"));
        }
        _shift.Weak = barrier.Stability <= 50;
        if (!_shift.Unstable && _shift.Weak)
        {
            _shift.Unstable = true;
            _shift.Warning = Now + Sec(30);
            News(Loc.GetString("deep-mine-barrier-stress"));
        }
        if (!_shift.Fallen && barrier.Stability <= 0)
        {
            _shift.Fallen = true;
            _shift.Evacuate = Now + Sec(180);
            News(Loc.GetString("deep-mine-barrier-fallen"));
        }
    }

    private void UpdateHazards()
    {
        UpdateBarrier();
        foreach (var (uid, until) in _shift.Wards.ToArray())
        {
            if (until > Now && Exists(uid))
                continue;
            if (Exists(uid))
                QueueDel(uid);
            _shift.Wards.Remove(uid);
        }
        var protectedMobs = new HashSet<EntityUid>();
        foreach (var ward in _shift.Wards.Keys)
            foreach (var uid in _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(ward), 5, LookupFlags.Dynamic))
                if (HasComp<MobStateComponent>(uid))
                    protectedMobs.Add(uid);
        var previous = EntityQueryEnumerator<DeepMineProtectedComponent>();
        while (previous.MoveNext(out var mob, out _))
            if (!protectedMobs.Remove(mob))
                RemComp<DeepMineProtectedComponent>(mob);
        foreach (var mob in protectedMobs)
            EnsureComp<DeepMineProtectedComponent>(mob);

        var wet = new HashSet<EntityUid>();
        var survey = _shift.NextSupport <= Now;
        if (survey)
            _shift.NextSupport = Now + Sec(3);
        foreach (var l in _shift.Levels.Values)
        {
            if (survey)
                CheckSupports(l);
            if (_shift.Ringing && l.Depth >= 3 && !l.EchoGranted)
            {
                l.EchoGranted = true;
                l.Echo = Now + Sec(45);
            }
            if (!Exists(l.Board))
                Stop(l.Depth);
            if (l.Depth == 3 && l.River != l.Flow && l.Divert <= Now)
            {
                l.Flow = l.River;
                MarkZone(l, l.Flow, MineThreat.Water);
            }
            if (l.Depth == 3 && _shift.Open == 3 && l.River >= 0 && l.Divert <= Now &&
                l.Supports.Count(p => Dist(p, default) <= 5) >= 2)
                Unlock(4);
            foreach (var (p, mark) in l.Marks.ToArray())
                if (mark.Until <= Now)
                    l.Marks.Remove(p);
            if (l.Depth == 2 && _shift.Open == 2)
                for (var i = 0; i < 2; i++)
                {
                    if (l.Found.Contains(i))
                        continue;
                    var item = l.Weights[i];
                    if (Exists(item) && Below(item) == l && Dist(Cell(item), l.Plan.SideRooms[i]) <= 1)
                        l.Missing[i] = default;
                    else if (l.Missing[i] == default)
                        l.Missing[i] = Now + Sec(60);
                }
            for (var i = 0; i < 2; i++)
                UpdateWing(l, i, wet);
        }
        var soaked = EntityQueryEnumerator<DeepMineWetComponent>();
        while (soaked.MoveNext(out var uid, out _))
        {
            if (wet.Remove(uid))
                continue;
            RemComp<DeepMineWetComponent>(uid);
            _movement.RefreshMovementSpeedModifiers(uid);
        }
        foreach (var uid in wet)
        {
            EnsureComp<DeepMineWetComponent>(uid);
            _movement.RefreshMovementSpeedModifiers(uid);
        }
    }

    private void CheckSupports(Level l)
    {
        l.Supports.Clear();
        foreach (var uid in _lookup.GetEntitiesInRange(l.At(default), 34f, LookupFlags.Static))
        {
            if (MetaData(uid).EntityPrototype?.ID != "WoodenSupport" || !Transform(uid).Anchored)
                continue;
            EnsureComp<DeepMineDeviceComponent>(uid).Kind = MineDevice.Support;
            var p = Cell(uid);
            l.Supports.Add(p);
            var side = MinePlan.Side(p);
            var w = l.Wings[side];
            if (Math.Abs(p.X) < 5 || !w.Anchors.Add(p))
                continue;
            if (w.Collapse == default)
                w.Stress = Math.Max(0, w.Stress - 20);
            if (!w.Timber && l.Plan.Benefits[side] == MineBoon.Timber)
            {
                w.Timber = true;
                Drop("MaterialWoodPlank1", l.At(p), 8);
                Sound(uid);
            }
        }
    }

    private void Tap(Entity<DeepMineDeviceComponent> d, EntityUid user)
    {
        if (!Reach(user, d.Owner) || Below(d.Owner) is not { } l)
            return;
        var p = Cell(d.Owner);
        var reachable = new HashSet<Vector2i> { p };
        var route = new Queue<Vector2i>();
        route.Enqueue(p);
        while (route.TryDequeue(out var a))
            foreach (var b in l.Supports)
                if (Dist(p, b) <= 20 && Dist(a, b) <= 5 && reachable.Add(b))
                    route.Enqueue(b);
        foreach (var beam in reachable)
            _audio.PlayPvs("/Audio/Imperial/Medieval/wooden-hit.ogg", l.At(beam));
        if (Now - d.Comp.Since > Sec(4))
            d.Comp.Taps = 0;
        if (d.Comp.Taps++ == 0)
            d.Comp.Since = Now;
        if (d.Comp.Taps < 3)
            return;
        d.Comp.Taps = 0;
        Mark(l, user, '!');
    }

    private void AddStress(Level l, Vector2i p, int amount)
    {
        var side = MinePlan.Side(p);
        var w = l.Wings[side];
        if (w.Collapse != default)
            return;
        var reinforced = l.Supports.Any(q => Dist(q, p) <= 3);
        if (!reinforced && Dist(w.Zone, p) <= 3 && l.Plan.Risks[side].Contains(MineThreat.Hollow))
            amount = (amount * 3 + 1) / 2;
        if (reinforced)
            amount = (amount + 1) / 2;
        if (_shift.Brace > Now && l.Depth >= 4)
            amount = (amount + 1) / 2;
        w.Idle = Now + Sec(33);
        var old = w.Stress;
        w.Stress = Math.Min(100, old + amount);
        if (old < 60 && w.Stress >= 60)
        {
            _audio.PlayPvs("/Audio/Imperial/Medieval/rock_warning.ogg", l.At(p));
            News(Loc.GetString("deep-mine-dust-warning", ("level", LevelName(l.Depth)), ("side", SideName(side))));
        }
        if (w.Stress >= 80 && w.Outline.Count == 0)
        {
            w.Last = p;
            foreach (var cell in l.Plan.Floor.Where(q => Dist(q, p) == 2))
                w.Outline.Add(Spawn("MedievalMineDanger", l.At(cell)));
        }
        if (w.Stress == 100 && w.Safe <= Now)
        {
            w.Collapse = Now + Sec(8);
            Alert(l, w.Last, Loc.GetString("deep-mine-collapse-warning"), 8);
        }
    }

    private void Rubble(Level l, Vector2i p, bool fixedSite = false)
    {
        if (!l.Plan.Floor.Contains(p) || l.Debris.ContainsKey(p) || l.Rocks.ContainsKey(p) ||
            !fixedSite && (!l.Plan.Deposits.ContainsKey(p) || l.Plan.Road.Contains(p) || l.Plan.Heart == p ||
            _lookup.GetEntitiesInRange(l.At(p), 0.4f).Any(uid =>
                HasComp<MobStateComponent>(uid) || HasComp<DeepMineDeviceComponent>(uid) ||
                HasComp<DeepMineBoardComponent>(uid) || HasComp<Factions.FactionFieldKitComponent>(uid) ||
                MetaData(uid).EntityPrototype?.ID is "MedievalCart" or "MedievalMineCounterweight" or "WoodenSupport")))
            return;
        l.Debris[p] = Device(l, p, MineDevice.Rubble);
    }

    private void Hit(EntityUid uid, string type, int amount) =>
        _damage.TryChangeDamage(uid, new DamageSpecifier(_prototypes.Index<DamageTypePrototype>(type), amount));

    private void Alert(Level l, Vector2i p, string line, int range = 6)
    {
        _audio.PlayPvs("/Audio/Imperial/Medieval/rock_warning.ogg", l.At(p));
        foreach (var uid in _lookup.GetEntitiesInRange(l.At(p), range, LookupFlags.Dynamic))
            if (HasComp<MobStateComponent>(uid))
                Say(uid, line);
    }

    private void Collapse(Level l, Wing w)
    {
        w.Collapse = default;
        w.Stress = 35;
        w.Safe = Now + Sec(45);
        if (l.Depth == _shift.Lift.Floor && _shift.Lift.Target < 0 && !_shift.Lift.Broken)
        {
            _shift.Lift.Broken = true;
            News(Loc.GetString("deep-mine-winch-jammed"));
        }
        _audio.PlayPvs("/Audio/Imperial/Medieval/rockfall.ogg", l.At(w.Last));
        foreach (var uid in _lookup.GetEntitiesInRange(l.At(w.Last), 4, LookupFlags.Dynamic))
            if (HasComp<MobStateComponent>(uid) && Dist(Cell(uid), w.Last) <= 2)
                Hit(uid, "Blunt", Dist(Cell(uid), w.Last) < 2 ? 35 : 15);
        var goal = l.Debris.Count + _random.Next(2, 5);
        foreach (var p in l.Plan.Deposits.Keys.Where(p => Dist(p, w.Last) <= 2).OrderBy(_ => _random.Next()))
        {
            if (l.Debris.Count >= goal)
                break;
            Rubble(l, p);
        }
    }

    private void Disturb(Level l, Vector2i p)
    {
        var i = MinePlan.Side(p);
        var w = l.Wings[i];
        var risks = l.Plan.Risks[i];
        if (Dist(p, w.Zone) > 6)
            return;
        if (risks.Contains(MineThreat.Water) && w.Flood == default)
        {
            w.Flood = Now + Sec(20);
            Alert(l, w.Zone, Loc.GetString("deep-mine-flood-warning"));
        }
        if (risks.Contains(MineThreat.Ants) && !w.Ants && ++w.Noise >= 3)
        {
            w.Ants = true;
            for (var j = 0; j < Math.Max(w.GuardCount, 1); j++)
                Spawn("MedievalMobAnt", l.At(new Vector2i(12 * MinePlan.Sign(i), w.Zone.Y + j)));
        }
    }

    private void MarkZone(Level l, int i, MineThreat hazard)
    {
        var type = hazard switch
        {
            MineThreat.Gas => "Gas", MineThreat.Heat => "Heat", MineThreat.Shock => "Shock",
            MineThreat.Hollow => "Dust", MineThreat.Water => "Water", _ => null,
        };
        if (type == null)
            return;
        var w = l.Wings[i];
        if (w.Signs.ContainsKey(hazard))
            return;
        var signs = w.Signs[hazard] = new();
        var zone = w.Zone;
        foreach (var p in l.Plan.Floor.Where(p => MinePlan.Side(p) == i && Math.Abs(p.X) >= 6 &&
                     (hazard == MineThreat.Shock ? p.Y == zone.Y && Dist(p, zone) <= 4 : Dist(p, zone) == 3)))
            signs.Add(Spawn("MedievalMine" + type, l.At(p)));
    }

    private bool Flame(EntityUid uid) => TryComp<IgnitionSourceComponent>(uid, out var fire) && fire.Ignited ||
        TryComp<ExpendableLightComponent>(uid, out var torch) && torch.CurrentState is ExpendableLightState.Lit or ExpendableLightState.Fading;

    private void UpdateWing(Level l, int i, HashSet<EntityUid> wet)
    {
        var w = l.Wings[i];
        var risks = l.Plan.Risks[i];
        foreach (var (risk, signs) in w.Signs.ToArray())
        {
            var clear = risk switch
            {
                MineThreat.Shock => w.Ground,
                MineThreat.Gas => w.Vent || w.GasUntil <= Now && !risks.Contains(MineThreat.Gas),
                MineThreat.Heat => w.Vent,
                MineThreat.Water => l.Flow != i && !risks.Contains(MineThreat.Water),
                _ => false,
            };
            if (!clear)
                continue;
            foreach (var sign in signs)
                QueueDel(sign);
            w.Signs.Remove(risk);
        }
        if (w.Collapse != default && w.Collapse <= Now)
            Collapse(l, w);
        if (w.Stress > 40 && w.Idle <= Now && w.Collapse == default)
        {
            w.Stress--;
            w.Idle = Now + Sec(3);
        }
        if (w.Stress <= 60 && w.Outline.Count != 0)
        {
            foreach (var mark in w.Outline)
                QueueDel(mark);
            w.Outline.Clear();
        }
        var people = new HashSet<EntityUid>();
        var fire = false;
        foreach (var uid in _lookup.GetEntitiesInRange(l.At(w.Zone), 6f, LookupFlags.Dynamic))
        {
            var p = Cell(uid);
            if (Math.Abs(p.X) < 6)
                continue;
            var near = Dist(p, w.Zone) <= 3;
            if (near && Flame(uid))
                fire = true;
            if (!HasComp<MobStateComponent>(uid))
                continue;
            if (near)
            {
                people.Add(uid);
                fire |= _hands.EnumerateHeld(uid).Any(Flame);
                if (w.Flood != default && w.Flood <= Now || l.Flow == i)
                    wet.Add(uid);
                if (!w.Vent && risks.Contains(MineThreat.Heat))
                {
                    if (w.Heat.TryAdd(uid, Now + Sec(12)))
                        Say(uid, Loc.GetString("deep-mine-heat-warning"));
                    if (w.Heat[uid] <= Now)
                        Hit(uid, "Heat", 6);
                }
            }
            if (!w.Ground && risks.Contains(MineThreat.Shock) && p.Y == w.Zone.Y && Dist(p, w.Zone) <= 4)
            {
                if (w.Shock == default)
                {
                    w.Shock = Now + Sec(6);
                    Alert(l, w.Zone, Loc.GetString("deep-mine-shock-warning"));
                }
                else if (Now >= w.Shock)
                    Hit(uid, "Shock", 28);
            }
        }
        if (w.Shock <= Now)
            w.Shock = default;
        foreach (var uid in w.Heat.Keys.ToArray())
            if (!people.Contains(uid))
                w.Heat.Remove(uid);
        if (!fire || w.Vent || !risks.Contains(MineThreat.Gas) && w.GasUntil <= Now)
            w.Gas = default;
        else if (w.Gas == default)
        {
            Alert(l, w.Zone, Loc.GetString("deep-mine-gas-warning"));
            w.Gas = Now + Sec(8);
        }
        else if (w.Gas <= Now)
        {
            foreach (var uid in people)
                Hit(uid, "Heat", 35);
            _audio.PlayPvs("/Audio/Imperial/Medieval/rockfall.ogg", l.At(w.Zone));
            w.Gas = default;
        }
    }
}
