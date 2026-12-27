using System.Linq;
using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.Boss;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class EvacuatedPassengerComponent : Component;

public sealed partial class LastBellsSystem
{
    [Dependency] private readonly IMapManager _maps = default!;
    [Dependency] private readonly SharedMapSystem _mapSystem = default!;
    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;
    [Dependency] private readonly ITileDefinitionManager _tiles = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly BossArenaTransportSystem _transport = default!;

    private EntityUid _haven;
    private TimeSpan _nextRelay;
    private readonly Dictionary<EntityUid, Project> _sheltered = new();
    private readonly HashSet<NetUserId> _evacuated = new();
    private readonly HashSet<EntityUid> _waiting = new();
    private int Headcount => _fallen ? _rescuePopulation : Math.Max(1, People().Count());

    private void InitializeRescue()
    {
        SubscribeLocalEvent<EvacuatedPassengerComponent, BeforeDamageChangedEvent>(ProtectPassenger, after: FreeProtections);
    }

    private void Relay(EntityUid user)
    {
        if (!_fallen || !Present(_haven) || !Living(user) || Transform(user).GridUid != _haven ||
            !HasComp<EvacuatedPassengerComponent>(user) || _nextRelay > Now)
            return;
        var available = _projects.Where(p => p.CanShelter && Present(p.Center.EntityId))
            .OrderByDescending(p => p.Transport && p.Live && p.Deadline > Now)
            .ThenByDescending(p => p.Live && p.Kind is RescueKind.City or RescueKind.Sun && Left(p.Next) <= 35)
            .ThenByDescending(p => Room(p) - _sheltered.Count(pair => pair.Value == p))
            .FirstOrDefault();
        if (available == null)
            return;
        _nextRelay = Now + Seconds(60);
        var task = available.Live ? Instruction(available) :
            Loc.GetString("rescue-refuge", ("seats", Room(available)));
        Announce(Loc.GetString("rescue-signal", ("place", Location(available)), ("task", task)));
    }

    private void ProtectPassenger(EntityUid uid, EvacuatedPassengerComponent component, ref BeforeDamageChangedEvent ev)
    {
        if (Present(_haven) && Transform(uid).GridUid == _haven && ev.Damage.AnyPositive())
            ev.Cancelled = true;
    }

    private void ResetRescue()
    {
        _haven = default;
        _nextRelay = default;
        _evacuated.Clear();
        _sheltered.Clear();
        _waiting.Clear();
    }

    private NetUserId? Account(EntityUid user)
    {
        if (_players.TryGetSessionByEntity(user, out var session))
            return session.UserId;
        if (_mind.TryGetMind(user, out _, out var mind))
            return mind.UserId ?? mind.OriginalOwnerUserId;
        return null;
    }

    private bool Living(EntityUid u) => Present(u) && HasComp<MobStateComponent>(u) && !_mobs.IsDead(u);

    private IEnumerable<EntityUid> Survivors()
    {
        var seen = new HashSet<NetUserId>();
        var candidates = _players.Sessions.Select(s => s.AttachedEntity).OfType<EntityUid>()
            .Concat(Actors<MindContainerComponent>().Where(pair => pair.Comp.HasMind).Select(pair => pair.Uid));
        foreach (var u in candidates)
            if (Living(u) && Account(u) is { } account && !_evacuated.Contains(account) && seen.Add(account))
                yield return u;
    }

    internal static int Seats(int population, bool full) =>
        Math.Max(1, full ? (population + 1) / 2 : (population + 3) / 4);

    private int Capacity(Project p) => Seats(Headcount, p.Live) + p.Reserve + (p.Live ? p.Expansion + p.ExtraSeats : 0) + (p.Revelry > Now ? 4 : 0) +
        (p.Live && p.Kind == RescueKind.Ark && (p.Branch == 1 || p.Bonus) ? 2 : 0);
    private bool Outer(Project p) => p.Live && p.Kind switch
    {
        RescueKind.Sun => p.Missed < 3,
        RescueKind.City => p.Missed == 0,
        RescueKind.Grove => p.Grove.Seals == 2,
        _ => true,
    };

    private bool Near(Project p, EntityUid user, float radius) =>
        p.Center.ToMap(EntityManager, _transform).InRange(_transform.GetMapCoordinates(user), radius);

    private Project? Neighbour(Project p) => _projects.Where(o => o != p && o.Center.EntityId == p.Center.EntityId)
        .MinBy(o => Vector2.DistanceSquared(o.Center.Position, p.Center.Position));

    private bool Inside(Project p, EntityUid user)
    {
        if (InHall(p, user))
            return Outer(p) || HallZone(p, user) == 1;
        if (Near(p, user, 2.5f))
            return true;
        if (!Outer(p))
            return false;
        if (p.Kind != RescueKind.Sun || p.Branch == 0)
            return Near(p, user, p.Kind == RescueKind.Sun ? 8.5f : 5.5f);
        if (Transform(user).GridUid != p.Center.EntityId)
            return false;
        var beam = Towards(p, BeamTarget(p));
        var delta = _transform.ToCoordinates(p.Center.EntityId, _transform.GetMapCoordinates(user)).Position - p.Center.Position;
        return InRay(delta, beam) || p.Sun.Fade > Now && InRay(delta, p.Sun.OldBeam);
    }

    private int Room(Project p) => Outer(p) ? Capacity(p) : Seats(Headcount, false) + p.Reserve + (p.Revelry > Now ? 4 : 0);

    private void TrackShelter(bool notify = true)
    {
        var next = new Dictionary<EntityUid, Project>();
        var occupied = new HashSet<EntityUid>();
        var people = Survivors().ToArray();
        foreach (var p in _projects.Where(p => p.CanShelter && !(p.Transport && p.Live) && Present(p.Center.EntityId)))
        {
            // The plan must also show people stranded in an unprotected gallery.
            if (p.Hall is { } hall)
            {
                Array.Clear(hall.Residents);
                foreach (var u in people)
                    if (InHall(p, u))
                        hall.Residents[HallZone(p, u)]++;
            }

            // Reserve places for patients first. Ties favour those already inside.
            var group = people.Where(u => !next.ContainsKey(u) && Inside(p, u))
                .OrderByDescending(u => _mobs.IsCritical(u)).ThenByDescending(u => _sheltered.GetValueOrDefault(u) == p)
                .ThenBy(u => Vector2.DistanceSquared(_transform.GetMapCoordinates(u).Position,
                    (InHall(p, u) ? p.Hall!.Landing : p.Center).ToMap(EntityManager, _transform).Position));
            var places = Room(p);
            foreach (var uid in group)
            {
                if (places-- > 0)
                    next[uid] = p;
                else
                    occupied.Add(uid);
            }
        }

        if (notify)
        {
            foreach (var (uid, previous) in _sheltered)
                if (!next.ContainsKey(uid) && Living(uid) && !HasComp<EvacuatedPassengerComponent>(uid))
                    _popup.PopupEntity(Loc.GetString(InHall(previous, uid) && HallZone(previous, uid) != 1 && !Outer(previous)
                        ? "rescue-city-retreat" : "rescue-left"), uid, uid);
            foreach (var (uid, project) in next)
            {
                GroveAid(project, uid);
                if (_sheltered.GetValueOrDefault(uid) != project)
                    _popup.PopupEntity(Loc.GetString(InHall(project, uid) ? "rescue-city-inside" : "rescue-entered",
                        ("project", ProjectText(project))), uid, uid);
            }
            foreach (var uid in occupied)
                if (!next.ContainsKey(uid) && !_waiting.Contains(uid))
                    _popup.PopupEntity(Loc.GetString("rescue-full"), uid, uid);
        }

        _waiting.Clear();
        _waiting.UnionWith(occupied.Except(next.Keys));
        _sheltered.Clear();
        foreach (var (uid, p) in next)
            _sheltered[uid] = p;
    }

    private void UpdateLights(Project p)
    {
        foreach (var uid in p.Lamps)
            if (Present(uid))
                QueueDel(uid);
        p.Lamps.Clear();
        MarkHall(p);

        void Mark(Vector2 delta, bool light = false, bool fading = false)
        {
            var pos = p.Center.Offset(new Vector2(MathF.Round(delta.X), MathF.Round(delta.Y)));
            if (Open(pos))
                p.Lamps.Add(Spawn(light ? "MedievalGateDoorLight" : fading ? "MedievalFadingRay" : "MedievalRescueRing", pos));
        }

        if (p.Kind == RescueKind.Grove && p.Live)
        {
            for (var side = 0; side <= 2; side += 2)
                if (p.Grove.At(side)?.Sealed == true)
                    Mark(p.At(side).Position - p.Center.Position, true);
        }
        if (!_fallen)
        {
            if (p.Kind == RescueKind.Sun && p.Tested)
                for (var i = -10; i <= 10; i += 5)
                    Mark(Vector2.UnitX * i, true);
            return;
        }
        if (!p.CanShelter)
            return;
        Mark(Vector2.Zero, true);
        if (Outer(p) && p.Branch == 1 && p.Kind == RescueKind.Sun)
        {
            void DrawRay(Vector2 ray, bool fading)
            {
                var dir = Vector2.Normalize(ray);
                var normal = new Vector2(dir.Y, -dir.X);
                for (var i = 0; i <= ray.Length(); i += 2)
                {
                    Mark(dir * i + normal * 2, fading: fading);
                    Mark(dir * i - normal * 2, fading: fading);
                    if (i % 6 == 0)
                        Mark(dir * i, true);
                }
            }

            DrawRay(Towards(p, BeamTarget(p)), false);
            if (p.Sun.Fade > Now)
                DrawRay(p.Sun.OldBeam, true);
            return;
        }
        var radius = !Outer(p) || p.Transport ? 2 : p.Kind == RescueKind.Sun ? 8 : 5;
        for (var i = 0; i < radius * 4; i++)
        {
            var a = i * MathF.Tau / (radius * 4);
            var offset = new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius;
            Mark(offset);
            if (radius > 2 && i % 4 == 0)
                Mark(offset, true);
        }
    }

    internal bool Shielded(EntityUid user, Disaster kind)
    {
        if (SupperWarm(user, kind) || LegendWarm(user, kind) || StoryProtected(user, kind) ||
            CampaignProtected(user, kind) || _sheltered.ContainsKey(user) || ProtectedBy(user, Patron.Valtor) ||
            kind is Disaster.Flood or Disaster.Quake && ProtectedBy(user, Patron.Terra))
            return true;
        foreach (var p in _projects)
        {
            if (!p.Live || !Present(p.Center.EntityId) || !Near(p, user, 48))
                continue;
            if (p.Kind switch
            {
                RescueKind.Ark => kind == Disaster.Flood,
                RescueKind.Sun => Outer(p) && kind == Disaster.Night,
                RescueKind.City => Outer(p) && kind == (p.Branch == 0 ? Disaster.Ash : Disaster.Quake),
                RescueKind.Gate => kind == Disaster.Storm,
                RescueKind.Grove => p.Grove.Honours(Offering.Relic) && Near(p, user, 12.5f),
                _ => false,
            })
                return true;
        }
        return false;
    }

    private static int Mirror(Project p) => p.Step % 2 == 0 ? 0 : 2;

    private IEnumerable<RescueAction> RescueActions(Project p, int station, EntityUid user, NetUserId account)
    {
        if (!p.Transport)
        {
            if (p.Kind == RescueKind.City && station == 1 && !_evacuated.Contains(account))
                yield return RescueAction.Descend;
            if (p.Kind is RescueKind.City or RescueKind.Sun && station == Mirror(p) && Due(p))
                yield return RescueAction.Maintain;
            yield break;
        }

        if (_evacuated.Contains(account))
            yield break;
        if (p.Kind == RescueKind.Gate)
        {
            foreach (var action in GateActions(p, station, user))
                yield return action;
            yield break;
        }

        foreach (var action in ArkActions(p, station, user, account))
            yield return action;
    }

    private bool RunRescueAction(Project p, int station, EntityUid user, RescueAction action)
    {
        switch (action)
        {
            case RescueAction.Maintain:
                if (p.Kind == RescueKind.City)
                {
                    if (p.Missed == 0 && p.Next > Now)
                        WaterCrop(p);
                    HallSignal(p, "rescue-city-vented");
                }
                ResetMirrors(p);
                p.Step++;
                p.Next = Now + Seconds(90);
                p.Missed = 0;
                UpdateLights(p);
                break;
            case RescueAction.Signal:
                SignalBeacon(p, station, user);
                break;
            case RescueAction.Ground:
                p.Gate.Grounded = true;
                break;
            case RescueAction.SendCart:
                if (!ShipCart(p, user))
                    return false;
                break;
            case RescueAction.Enter:
                if (p.Kind == RescueKind.Ark)
                    p.Boarding.Add(user);
                else if (!Embark(p, user))
                    return false;
                break;
            case RescueAction.Caulk or RescueAction.Refit or RescueAction.Patch or RescueAction.Rig
                or RescueAction.JoinSkiff or RescueAction.LeaveSkiff:
                return WorkOnArk(p, station, user, action);
            case RescueAction.Cancel:
                p.Boarding.Remove(user);
                break;
            case RescueAction.Depart:
                StartCrossing(p);
                break;
            default:
                return false;
        }
        Changed(p, user);
        return true;
    }

    internal void TickRescue(Project p)
    {
        if (!p.Live)
            return;
        if (p.Kind is RescueKind.City or RescueKind.Sun)
        {
            if (p.Kind == RescueKind.Sun)
                UpdateMirrors(p);
            if (Now >= p.Next)
            {
                var old = Outer(p);
                ResetMirrors(p);
                if (p.Reinforced)
                    p.Reinforced = false;
                else
                    p.Missed++;
                p.Next = Now + Seconds(90);
                p.Revision++;
                if (old && !Outer(p))
                {
                    UpdateLights(p);
                    HallSignal(p, "rescue-city-failure");
                    Announce(Loc.GetString("rescue-inner", ("place", Location(p)), ("station", Station(Mirror(p)))));
                }
            }
            else if (!p.Warned && Left(p.Next) <= 35 && Outer(p))
            {
                p.Warned = true;
                HallSignal(p, "rescue-city-watch");
                Announce(Loc.GetString(p.Kind == RescueKind.Sun ? "rescue-sun-shift-call" : "rescue-shift",
                    ("place", Location(p)), ("station", Station(Mirror(p)))));
            }
            if (Left(p.Next) > 35)
                p.Warned = false;
            return;
        }
        if (p.Kind == RescueKind.Ark)
            TickArk(p);
        else if (p.Kind == RescueKind.Gate)
            TickPassage(p);
    }

    private bool Embark(Project p, EntityUid user, int station = 1)
    {
        if (!Living(user) || Account(user) is not { } account || _evacuated.Contains(account) || p.FreeSeats < 1)
            return false;
        var patient = TryComp<PullerComponent>(user, out var puller) && puller.Pulling is { } victim &&
            Living(victim) && _mobs.IsCritical(victim) && Account(victim) is { } patientId && patientId != account &&
            !_evacuated.Contains(patientId) && AtPier(p, station, victim, 4) ? victim : (EntityUid?) null;
        var stretcher = station != 1 || (p.Kind == RescueKind.Ark ? p.Branch == 0 || p.Bonus : p.Branch == 1);
        if (patient != null && !stretcher && p.FreeSeats < 2)
        {
            _popup.PopupEntity(Loc.GetString("rescue-pair"), user, user);
            return false;
        }

        EnsureHaven();
        if (patient is { } wounded)
        {
            Arrive(p, wounded, Account(wounded)!.Value);
            if (!stretcher)
                p.FreeSeats--;
        }
        Arrive(p, user, account);
        p.FreeSeats--;
        return true;
    }

    private void Arrive(Project p, EntityUid user, NetUserId account)
    {
        if (TryComp<BuckleComponent>(user, out var buckle) && buckle.Buckled)
            _buckle.Unbuckle((user, buckle), user);
        if (_reading.Remove(user, out var board) && Present(board))
            _rescueUi.CloseUi(board, RescueKey, user);

        var destination = new EntityCoordinates(_haven, _random.Next(-3, 4) + 0.5f, _random.Next(-3, 4) + 0.5f);
        _transport.TransportUser(user, destination);
        EnsureComp<EvacuatedPassengerComponent>(user);
        _evacuated.Add(account);
        p.Passengers[account] = FormattedMessage.EscapeText(MetaData(user).EntityName);
        if (_hands.GetActiveItem(user) is { } item && Material(item) != null)
        {
            p.Cargo++;
            if (p.Kind == RescueKind.Gate)
                RecordFreight(p, item);
        }
        _popup.PopupEntity(Loc.GetString("rescue-arrival"), user, user);
    }

    private void EnsureHaven()
    {
        if (Present(_haven))
            return;
        var mapEntity = _mapSystem.CreateMap(out var map, runMapInit: false);
        PrepareInterior(mapEntity, map, Color.FromHex("#F7E5CB"));
        var grid = _maps.CreateGridEntity(map);
        var tiles = new List<(Vector2i, Tile)>();
        var random = new Random(_random.Next());
        for (var x = -9; x <= 9; x++)
        for (var y = -9; y <= 9; y++)
            tiles.Add((new Vector2i(x, y), _tiles.GetVariantTile(x * y == 0 ? "MedievalGateGrovePath" :
                random.Next(3) == 0 ? "MedievalGateGroveWorn" : "MedievalGateGrove", random)));
        _mapSystem.SetTiles(grid.Owner, grid.Comp, tiles);
        foreach (var (pos, _) in tiles)
        {
            var at = new EntityCoordinates(grid.Owner, pos.X + 0.5f, pos.Y + 0.5f);
            if (Math.Max(Math.Abs(pos.X), Math.Abs(pos.Y)) == 9)
                Spawn("MedievalGateGroveWall", at);
            else if (Math.Abs(pos.X) == 6 && Math.Abs(pos.Y) == 6)
                Spawn("MedievalRescueGrove1", at);
        }
        _mapSystem.InitializeMap(map);
        _haven = grid.Owner;
    }

    private void ProjectSummary(RoundEndTextAppendEvent args)
    {
        if (_projects.Count == 0)
            return;
        if (_fallen)
            TrackShelter(false);
        args.AddLine(_fallen ? Loc.GetString("rescue-total", ("count", _evacuated.Count + _sheltered.Count)) :
            Loc.GetString("rescue-peace"));
        foreach (var p in _projects)
        {
            var names = p.Passengers.Values.Concat(_sheltered.Where(pair => pair.Value == p)
                .Select(pair => FormattedMessage.EscapeText(MetaData(pair.Key).EntityName))).ToArray();
            var helpers = p.Contributors.Count == 0 ? Loc.GetString("last-bells-no-helpers") :
                string.Join(", ", p.Contributors.Values);
            args.AddLine(Loc.GetString("rescue-result", ("name", ProjectText(p)), ("progress", p.Progress),
                ("helpers", helpers)));
            if (p.Hall != null)
            {
                var below = _sheltered.Count(pair => pair.Value == p && InHall(p, pair.Key));
                args.AddLine(Loc.GetString("rescue-city-result", ("count", below),
                    ("crop", Loc.GetString(p.Crop switch
                    {
                        Sowing.Empty => "rescue-city-untended",
                        Sowing.Planted => "rescue-city-dry",
                        _ => "rescue-city-green",
                    }))));
            }
            if (p.Ark.Launched > 0)
                args.AddLine(Loc.GetString("rescue-skiff-result", ("trips", p.Ark.Launched), ("count", p.Ark.Rescued)));
            if (p.Sun.RemoteShifts > 0)
                args.AddLine(Loc.GetString("rescue-sun-result", ("shifts", p.Sun.RemoteShifts), ("turns", p.Sun.Turns)));
            if (p.Gate.Manifest.Count > 0)
                args.AddLine(FreightSummary(p));
            if (p.Grove.Gifts.Count > 0)
            {
                foreach (var (pledge, index) in p.Grove.Gifts.Select((gift, i) => (gift, i)))
                    args.AddLine(PledgeRecord(pledge, 2 * index));
                args.AddLine(Loc.GetString("rescue-grove-result", ("seals", p.Grove.Seals),
                    ("treated", p.Grove.Treated.Count), ("saved", names.Length)));
            }
            if (names.Length > 0)
                args.AddLine(Loc.GetString("rescue-manifest", ("names", string.Join(", ", names)), ("cargo", p.Cargo)));
        }
    }
}
