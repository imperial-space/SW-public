using System.Linq;
using System.Numerics;
using Content.Server.GameTicking;
using Content.Server.MagicBarrier.Components;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Mind.Components;
using Content.Shared.Religion.Components;
using Content.Shared.Traits;
using Content.Shared.Verbs;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class NineShrineComponent : Component;

[RegisterComponent]
public sealed partial class VotiveStoneComponent : Component;

[RegisterComponent]
public sealed partial class VowBearerComponent : Component;

public sealed partial class LastBellsSystem
{
    internal sealed class Pilgrim(Devotion vow)
    {
        public readonly Devotion Vow = vow;
        public Patron God => Vow.Patron;
        public EntityUid User => Vow.Body;
        public int Stage;
        public EntityUid Origin;
        public EntityUid Witness;
        public readonly HashSet<EntityUid> Forged = new();
        public readonly HashSet<NetUserId> Recipients = new();
        public EntityUid RepairOrder;
        public Forging? Bracket;
        public Observation? Chart;
        public bool Carrying;
        public TimeSpan Started;
        public EntityUid Previous;
        public int Puzzle;
        public int Seal;
        public int Number;
        public int Right;
        public bool Reserve;
        public bool ReservePlace;
        public bool Blessing;
        public Consignment? Load;
        public Watch? Watch;
        public Inquiry? Inquiry;
        public Cultivation? Crop;
        public Supper? Table;
        public EntityUid DeliveredPatient;
    }

    private readonly Dictionary<EntityUid, Pilgrim> _pilgrims = new();
    private readonly HashSet<NetUserId> _blessed = new();
    private readonly HashSet<NetUserId> _trialPlaces = new();
    private readonly HashSet<EntityUid> _offerings = new();
    private DivineElection _election = new();
    private string? _chosenName;
    private EntityUid _surfaceBarrier;
    internal DivineElection Election => _election;
    private string GodName(Patron god) => Loc.GetString("nine-name-" + (int) god);
    private string Scripture(Patron god, string key) => Loc.GetString($"nine-{(int) god}-{key}");

    private void InitializeOaths()
    {
        InitializeShrines();
        InitializeMemorials();
        InitializeDeeds();
        InitializeMiracles();
        SubscribeLocalEvent<VowBearerComponent, MindRemovedMessage>((uid, _, _) => EndVow(uid));
        SubscribeLocalEvent<VowBearerComponent, ComponentShutdown>((uid, _, _) => EndVow(uid));
        InitializeConsignments();
        SubscribeLocalEvent<VowBearerComponent, MoveEvent>(OnGuardMove);
        SubscribeLocalEvent<VowBearerComponent, GetVerbsEvent<AlternativeVerb>>(PersonalVow);
        InitializeWorkshop();
        InitializeObservations();
    }

    private void ClearOaths()
    {
        _election = new DivineElection();
        _chosenName = null;
        _surfaceBarrier = default;
        ClearConsignments();
        ClearGatherings();
        _pilgrims.Clear();
        _blessed.Clear();
        _trialPlaces.Clear();
        ResetMemorials();
        ResetCultivation();
        ResetWorkshop();
        ResetObservations();
        _nursed.Clear();
        _offerings.Clear();
        _worshippers.Clear();
        ClearMiracles();
    }

    private void EndVow(EntityUid uid, bool keepOpen = false)
    {
        if (!_pilgrims.Remove(uid, out var pilgrim))
            return;
        pilgrim.Vow.Ended = true;
        if (!keepOpen)
            _worshippers.Remove(uid);
        RemoveTraces(pilgrim.Inquiry);
        LeaveWorkshop(pilgrim);
        DropLoad(pilgrim);
    }

    private bool Eligible(Devotion d) => !d.Ended && Living(d.Body) && _mobs.IsAlive(d.Body) &&
        _players.TryGetSessionByEntity(d.Body, out var session) && session.Status == SessionStatus.InGame &&
        session.UserId == d.Account && session.AttachedEntity == d.Body && !_evacuated.Contains(d.Account);

    internal Pilgrim? CurrentVow(EntityUid user) =>
        _pilgrims.TryGetValue(user, out var p) && Eligible(p.Vow) ? p : null;

    internal Patron FirstPage(EntityUid user)
    {
        if (CurrentVow(user) is { } p)
            return p.God;
        if (TryComp<ReligionMemberComponent>(user, out var faith))
        {
            foreach (var god in Enum.GetValues<Patron>())
            {
                if (_prototypes.TryIndex<TraitPrototype>($"MedievalReligion{(int) god + 1}", out var trait) &&
                    trait.Components.TryGetValue("ReligionMember", out var entry) &&
                    entry.Component is ReligionMemberComponent member && member.Religion == faith.Religion)
                    return god;
            }
        }
        return Patron.Kreza;
    }

    internal Pilgrim? Swear(EntityUid user, Patron patron)
    {
        if (!Enum.IsDefined(patron) || !_players.TryGetSessionByEntity(user, out var session))
            return null;
        var vow = new Devotion(session.UserId, user, patron);
        if (!Eligible(vow) || _pilgrims.TryGetValue(user, out var old) &&
            (old.Vow.Passed || old.God == patron || old.Vow.Account != session.UserId))
            return null;
        EndVow(user, keepOpen: true);
        EnsureComp<VowBearerComponent>(user);
        var p = new Pilgrim(vow);
        _pilgrims[user] = p;
        RollSeal(p);
        if (patron == Patron.Magnus)
            p.Chart = NewObservation();
        return p;
    }

    private void PersonalVow(Entity<VowBearerComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = ent.Owner;
        if (args.User != user || !args.CanInteract || CurrentVow(user) is not { } p)
            return;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("nine-my-vow"),
            Act = () =>
            {
                if (CurrentVow(user) != p || !_players.TryGetSessionByEntity(user, out var session))
                    return;
                _messages.DispatchServerMessage(session, Loc.GetString("nine-personal", ("god", GodName(p.God)),
                    ("task", StepText(p)), ("clock", ElectionStatus()), ("merits", Score(p))));
                if (p.Inquiry == null)
                    GuidedShrine(user);
            },
        });
        if (CanEscort(p, out var patient))
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("nine-escort"),
                Act = () => BeginEscort(p, patient),
            });
        if (p.Vow.Passed && _election.CanConsent(Now))
        {
            var value = !p.Vow.Consents;
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString(value ? "nine-consent" : "nine-withdraw"),
                Act = () => SetConsent(p, value),
            });
        }
    }

    private void SetConsent(Pilgrim p, bool value)
    {
        if (CurrentVow(p.User) != p || !p.Vow.Passed || !_election.CanConsent(Now))
            return;
        p.Vow.Consents = value;
        Notice(p, Loc.GetString(value ? "nine-agreed" : "nine-declined"));
    }

    private void Notice(Pilgrim p, string message)
    {
        if (_players.TryGetSessionByEntity(p.User, out var session) && session.UserId == p.Vow.Account)
            _messages.DispatchServerMessage(session, message);
    }

    private string ElectionStatus()
    {
        if (_election.Chosen is { } chosen)
            return Loc.GetString("nine-chosen", ("name", _chosenName!), ("god", GodName(chosen.Patron)));
        if (_election.Phase == ElectionPhase.Closed)
            return Loc.GetString("nine-empty");
        if (_election.Phase == ElectionPhase.Open)
            return Loc.GetString("nine-time", ("seconds", Left(_election.Deadline)));
        if (_election.Fall is { } fallen)
            return Loc.GetString("nine-late", ("seconds", Left(fallen + Seconds(240))));
        return Loc.GetString("nine-wait");
    }

    private void CheckElection()
    {
        if (_election.Phase == ElectionPhase.Closed && (!_fallen || _election.Fall != null))
            return;
        var old = _election.Phase;
        var wasFallen = _election.Fall != null;
        var low = TryComp<MagicBarrierComponent>(_surfaceBarrier, out var barrier) &&
                  barrier.MaxStability > 0 && barrier.Stability < barrier.MaxStability * 0.3f;
        _election.Advance(Now, _ticker.RoundDuration(), low, _fallen,
            _pilgrims.Values.Select(p => p.Vow), Eligible, n => _random.Next(n));
        if (old != _election.Phase || !wasFallen && _fallen)
        {
            if (_election.Chosen is { } winner)
                _chosenName ??= FormattedMessage.EscapeText(MetaData(winner.Body).EntityName);
            if (old != _election.Phase || _election.Phase != ElectionPhase.Closed)
                Announce(ElectionStatus());
            if (_election.Chosen is { } d && _election.Charged(d) && _pilgrims.TryGetValue(d.Body, out var p))
                Notice(p, Loc.GetString("nine-charged", ("gift", Scripture(p.God, "gift"))));
        }
    }

    private void OathSummary(RoundEndTextAppendEvent args)
    {
        ConsignmentSummary(args);
        GatheringSummary(args);
        MemorialSummary(args);
        CultivationSummary(args);
        WorkshopSummary(args);
        ObservationSummary(args);
        if (_pilgrims.Count == 0 && _election.Chosen == null && _blessed.Count == 0)
            return;
        args.AddLine(Loc.GetString("nine-results", ("count", _blessed.Count),
            ("result", _election.Chosen == null ? Loc.GetString("nine-empty") : ElectionStatus())));
        if (_election.Chosen is { } d)
            args.AddLine(Loc.GetString(_election.Spent ? "nine-used" : "nine-unused",
                ("gift", Scripture(d.Patron, "gift")), ("score", d.Merits.Count)));
    }

    private void TickOaths()
    {
        if (!Present(_surfaceBarrier))
            _surfaceBarrier = Actors<MagicBarrierComponent>().Select(x => x.Uid).FirstOrDefault();
        TickDecoys();
        if (_projects.Count == 0 && _pilgrims.Count == 0 && _worshippers.Count == 0 && !_fallen)
            return;
        CheckElection();
        TickSuppers();
        TickDeeds();
        TickMiracles();
        UpdateShrines();
    }

    private void PlaceShrine(Project project)
    {
        if (Present(project.Shrine))
            return;
        var pos = project.Center.Offset(-Vector2.UnitY * 3);
        var nearby = _lookup.GetEntitiesInRange(pos, 1).FirstOrDefault(HasComp<NineShrineComponent>);
        project.Shrine = Present(nearby) ? nearby : Spawn("MedievalNineShrine", pos);
        var grave = pos.Offset(-Vector2.UnitX);
        if (!Open(grave))
            grave = pos.Offset(Vector2.UnitY);
        if (!_lookup.GetEntitiesInRange(grave, 0.4f).Any(HasComp<VotiveStoneComponent>))
            Spawn("MedievalVotiveStone", grave);
    }

    private void GuidedShrine(EntityUid user, RescueRoutes? routes = null, Pilgrim? lead = null)
    {
        if (!_players.TryGetSessionByEntity(user, out var session))
            return;
        routes ??= RoutesFrom(user);
        var pilgrim = lead ?? CurrentVow(user);
        var lost = pilgrim?.Load is { Escort: false } order && !Present(order.Item);
        var delivery = pilgrim?.Crop is { } crop && Present(crop.Reserve) &&
            HasDestination(crop.Origin) ? crop : null;
        var path = Actors<NineShrineComponent>().Where(s => Present(s.Uid) &&
                (pilgrim is not { God: Patron.Terra, Stage: 1 } || CanPlantAt(pilgrim, s.Uid)) &&
                (delivery == null || Beyond(delivery.Origin, s.Uid, 12)) &&
                (pilgrim?.Chart is not { } chart || ChartDestination(chart, s.Uid, guiding: true)) &&
                (pilgrim is not { God: Patron.Pirks, Stage: 1 } ||
                    (pilgrim.Bracket is { } forge ? !Present(forge.Site) || s.Uid == forge.Site : CanHeat(pilgrim, s.Uid))) &&
                (pilgrim == null || !pilgrim.Carrying || pilgrim is { God: Patron.Valtor, Stage: 0 } ||
                 pilgrim.God == Patron.Pirks && Present(pilgrim.Origin) && !HasDestination(_transform.GetMapCoordinates(pilgrim.Origin)) ||
                 (lost ? !Present(pilgrim.Origin) || pilgrim.Origin == s.Uid : Road(pilgrim, s.Uid))))
            .Select(s => routes.To(_transform.GetMapCoordinates(s.Uid)))
            .OfType<RescueRoutes.Route>().OrderBy(r => r.Cost).FirstOrDefault();
        if (path.Waypoint.MapId == MapId.Nullspace)
            return;
        if (path.Crossings != 0)
        {
            _messages.DispatchServerMessage(session, Loc.GetString("campaign-path-shrine",
                ("direction", DirectionsTo(routes.Origin, path))));
            return;
        }
        var delta = path.Waypoint.Position - routes.Origin.Position;
        _messages.DispatchServerMessage(session, Loc.GetString("nine-route",
            ("x", (int) Math.Round(delta.X)), ("y", (int) Math.Round(delta.Y))));
    }

    private void ProjectCredit(EntityUid user, Project project, RescueAction action)
    {
        Observe(user, project.Kind.ToString(), Location(project));
        if (CurrentVow(user) is not { } p)
            return;
        if (action is RescueAction.Correct or RescueAction.Star or RescueAction.Flame or RescueAction.Wave
            or RescueAction.TurnEast or RescueAction.TurnWest)
        {
            if (_election.Phase != ElectionPhase.Closed)
                p.Vow.Merits.Add(Merit.Test);
            if (p is { God: Patron.Nexar or Patron.Pirks, Stage: 1 })
                CompleteDeed(p, project.Shrine);
        }
        else if (_election.Phase != ElectionPhase.Closed &&
                 action is RescueAction.Supply or RescueAction.Transfer or RescueAction.Fit &&
                 TryComp<MedievalFactionMemberComponent>(user, out var own) &&
                 project.Contributors.Keys.Any(w => Present(w) && TryComp<MedievalFactionMemberComponent>(w, out var ally) &&
                     ally.Faction != own.Faction))
            p.Vow.Merits.Add(Merit.Aid);
    }
}
