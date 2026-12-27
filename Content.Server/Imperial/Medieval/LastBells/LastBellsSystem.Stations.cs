using System.Linq;
using System.Numerics;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Nutrition.Components;
using Content.Shared.Stacks;
using Content.Shared.Verbs;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedStackSystem _stacks = default!;

    private static readonly string[] StationNames = ["last-bells-west", "last-bells-center", "last-bells-east"];

    private void InitializeStations()
    {
        SubscribeLocalEvent<LastBellStationComponent, ActivateInWorldEvent>(OnOperate);
        SubscribeLocalEvent<LastBellStationComponent, InteractUsingEvent>(OnSupply);
        SubscribeLocalEvent<LastBellStationComponent, ExaminedEvent>(OnInspect);
        SubscribeLocalEvent<LastBellGuideComponent, GetVerbsEvent<AlternativeVerb>>(OnGuide);
        SubscribeNetworkEvent<RequestFactionRouteEvent>(OnRequestRoute);
    }

    internal IReadOnlyList<int> WorkOrder(EntityUid station)
    {
        if (!_stations.TryGetValue(station, out var f))
            return [];
        return f.Kind is Disaster.Storm or Disaster.Knell ? f.Pattern : [0, 2];
    }

    private void PlaceStations(Focus f)
    {
        for (var index = 0; index < 3; index++)
        {
            if (index < f.Stations.Count && Present(f.Stations[index]))
                continue;
            var proto = index == 0 ? "MedievalLastBellWest" : index == 1 ? "MedievalLastBell" : "MedievalLastBellEast";
            var uid = Spawn(proto, f.Site.Position.Offset(Vector2.UnitX * (index - 1) * 4));
            if (index >= f.Stations.Count)
                f.Stations.Add(uid);
            else
            {
                _stations.Remove(f.Stations[index]);
                f.Stations[index] = uid;
            }
            _stations.Add(uid, f);
        }
    }

    private void OnGuide(Entity<LastBellGuideComponent> entity, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (args.User != entity.Owner || !args.CanInteract)
            return;
        if (RoadBusiness)
            AddContractVerb(entity.Owner, ref args);
        if (ActiveCount > 0 || _projects.Count > 0)
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("last-bells-guide"),
                Act = () => Guide(entity.Owner),
            });
        if (_published)
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("nine-report-open"),
                Act = () => ReadReport(entity.Owner),
            });
        AddErrandVerb(entity.Owner, ref args);
        AddStoryVerb(entity.Owner, ref args);
        if (_journeys.ContainsKey(entity.Owner) || _roadGuides.ContainsKey(entity.Owner) ||
            _errandGuides.ContainsKey(entity.Owner) || _storyGuides.ContainsKey(entity.Owner) || _legendGuides.ContainsKey(entity.Owner))
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("campaign-path-stop"),
                Act = () => StopRoute(entity.Owner),
            });
        if (HasComp<EvacuatedPassengerComponent>(entity.Owner) && _nextRelay <= Now)
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("rescue-relay"),
                Act = () => Relay(entity.Owner),
            });
    }

    private void Guide(EntityUid user)
    {
        if (!CanGuide(user) || !_players.TryGetSessionByEntity(user, out var session))
            return;
        var routes = RoutesFrom(user);
        GuidedProjects(user, routes);
        GuidedShrine(user, routes);
        var choices = _fronts.Where(f => !f.Done && Present(f.Site.Position.EntityId))
            .Select(f => (Focus: f, Route: routes.To(f.Site.Position.ToMap(EntityManager, _transform))))
            .OrderBy(x => x.Route?.Cost ?? float.MaxValue);
        foreach (var (focus, route) in choices)
        {
            _messages.DispatchServerMessage(session, Loc.GetString("last-bells-route",
                ("status", Status(focus)), ("route", DirectionsTo(routes.Origin, route)), ("task", Task(focus, user))));
        }
    }

    private string Task(Focus f, EntityUid user)
    {
        var hint = Hint(f.Kind);
        if (f.Kind is Disaster.Storm or Disaster.Knell)
        {
            var keys = WorkOrder(f.Stations[1]).Select(i => Loc.GetString(StationNames[i])).ToArray();
            var remaining = f.Deadline <= Now || f.Step == 0 ? SequenceSeconds(user) : Left(f.Deadline);
            return Loc.GetString("last-bells-pattern", ("hint", hint), ("first", keys[0]), ("seconds", remaining),
                ("second", keys[1]), ("third", keys[2]), ("step", f.Deadline <= Now ? 0 : f.Step));
        }

        if (_clamps > 0)
            hint = Loc.GetString("nine-clamp-count", ("hint", hint), ("count", _clamps));
        return Loc.GetString("last-bells-task", ("hint", hint),
            ("west", Loc.GetString(f.Repaired.Contains(0) ? "last-bells-ready" : "last-bells-pending")),
            ("east", Loc.GetString(f.Repaired.Contains(2) ? "last-bells-ready" : "last-bells-pending")));
    }

    private void OnInspect(Entity<LastBellStationComponent> entity, ref ExaminedEvent args)
    {
        if (!_stations.TryGetValue(entity.Owner, out var f))
            return;
        args.PushText(Status(f));
        if (f.WardUntil > Now)
            args.PushText(WardStatus(f));
        args.PushText(Task(f, args.Examiner));
    }

    private bool Reach(EntityUid user, EntityUid target) => Present(user) && Present(target) && _mobs.IsAlive(user)
        && _interaction.InRangeUnobstructed(user, target, overlapCheck: false);

    private void OnOperate(Entity<LastBellStationComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !_stations.TryGetValue(entity.Owner, out var f) || !Reach(args.User, entity.Owner))
            return;
        args.Handled = true;
        var station = f.Stations.IndexOf(entity.Owner);
        if (f.Kind is Disaster.Storm or Disaster.Knell)
        {
            Press(f, station, args.User);
            return;
        }
        if (station == 1 || f.Repaired.Contains(station))
        {
            _popup.PopupEntity(Task(f, args.User), entity.Owner, args.User);
            return;
        }
        _popup.PopupEntity(Loc.GetString(Names[(int) f.Kind] + "-work"), entity.Owner, args.User);
        Repair(f, entity.Owner, station, args.User);
    }

    private void Press(Focus f, int index, EntityUid user)
    {
        if (Now >= f.Deadline)
            f.Step = 0;
        if (f.Step == 0)
            f.Deadline = Now + Seconds(SequenceSeconds(user));

        if (index != f.Pattern[f.Step])
        {
            f.Step = 0;
            _popup.PopupEntity(Loc.GetString("last-bells-retry", ("task", Task(f, user))), user, user);
            return;
        }
        Credit(f, user);
        if (++f.Step == f.Pattern.Length)
        {
            Finish(f, true);
            return;
        }
        Ring(f);
        _popup.PopupEntity(Loc.GetString("last-bells-next", ("seconds", Left(f.Deadline)),
            ("node", Loc.GetString(StationNames[f.Pattern[f.Step]]))), user, user);
    }

    private async void Repair(Focus f, EntityUid target, int index, EntityUid user)
    {
        // Reserve before awaiting so that two workers cannot spend the same clamp.
        var clamp = _clamps > 0;
        if (clamp)
        {
            _clamps--;
            _popup.PopupEntity(Loc.GetString("nine-clamp-used"), target, user);
        }
        var delay = (f.Kind == Disaster.Quake ? 12 : 8) * CampaignWorkTime(user);
        var work = new DoAfterArgs(EntityManager, user, clamp ? delay * 0.5f : delay,
            new AwaitedDoAfterEvent(), null, target)
        {
            NeedHand = true,
            BreakOnMove = true,
            BreakOnDamage = true,
        };
        if (await _doAfter.WaitDoAfter(work) != DoAfterStatus.Finished || !Reach(user, target) ||
            !_stations.TryGetValue(target, out var current) || f != current || f.Done || f.Repaired.Contains(index))
        {
            if (clamp && _fronts.Contains(f))
                _clamps++;
            return;
        }
        if (clamp)
            _clampsUsed++;
        CompleteSide(f, index, user);
    }

    private void CompleteSide(Focus f, int index, EntityUid? user)
    {
        if (!f.Repaired.Add(index))
            return;
        if (user is { } contributor)
            Credit(f, contributor);
        if (f.Repaired.Count == 2)
        {
            Finish(f, true);
            return;
        }
        Ring(f);
        if (user is { } worker)
            _popup.PopupEntity(Task(f, worker), worker, worker);
    }

    private void OnSupply(Entity<LastBellStationComponent> entity, ref InteractUsingEvent args)
    {
        if (args.Handled || !_stations.TryGetValue(entity.Owner, out var f) || !Reach(args.User, entity.Owner) ||
            _hands.GetActiveItem(args.User) != args.Used)
            return;
        var index = f.Stations.IndexOf(entity.Owner);
        if (f.Repaired.Contains(index))
            return;

        var item = args.Used;
        var id = MetaData(item).EntityPrototype?.ID;
        var stack = CompOrNull<StackComponent>(item);
        var accepted = f.Kind switch
        {
            Disaster.Hunt or Disaster.Blight => HasComp<EdibleComponent>(item) || HasComp<FoodComponent>(item),
            Disaster.Storm => id == "MedievalIronIngot",
            Disaster.Quake or Disaster.Flood => stack?.StackTypeId == "WoodPlank",
            Disaster.Night => id == "MedievalCoal",
            Disaster.Ash => id == "MedievalStone",
            _ => false,
        };
        args.Handled = true;
        if (!accepted || index == 1 && f.Kind != Disaster.Storm)
        {
            _popup.PopupEntity(Task(f, args.User), entity.Owner, args.User);
            return;
        }

        if (stack != null)
        {
            if (!_stacks.Use(item, 1, stack))
                return;
        }
        else
            QueueDel(item);

        if (f.Kind == Disaster.Storm)
        {
            Credit(f, args.User);
            Finish(f, true);
        }
        else
            CompleteSide(f, index, args.User);
    }

    private void Finish(Focus f, bool solved)
    {
        if (f.Done)
            return;
        f.Done = true;
        f.Solved = solved;
        if (solved && _election.Phase != ElectionPhase.Closed)
            foreach (var vow in f.Helpers)
                if (!vow.Ended)
                    vow.Merits.Add(Merit.Threat);
        if (Present(f.Site.Position.EntityId))
            Ring(f);
        ClearSigns(f);
        CloseWard(f);
        Recall(f);
        foreach (var station in f.Stations)
        {
            _stations.Remove(station);
            if (Present(station))
                QueueDel(station);
        }

        Announce(Loc.GetString(solved ? "last-bells-resolved" : "last-bells-passed",
            ("title", Title(f.Kind)), ("x", (int) MathF.Floor(f.Site.Position.X)), ("y", (int) MathF.Floor(f.Site.Position.Y))));
        if (ActiveCount == 0)
        {
            DispatchLenses();
            Announce(Loc.GetString("last-bells-calm"));
            if (_published || _projects.Count != 0 || RoadBusiness || _books.Count != 0)
                return;
            foreach (var uid in _guided)
                if (Present(uid))
                    RemComp<LastBellGuideComponent>(uid);
            _guided.Clear();
        }
    }
}
