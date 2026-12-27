using System.Linq;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Content.Shared.Movement.Pulling.Components;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private void OpenProject(Entity<RescueBoardComponent> entity, ref ActivateInWorldEvent args)
    {
        if (!args.Handled)
            args.Handled = TryShowBoard(entity.Owner, args.User);
    }

    private void OpenWithSupplies(Entity<RescueBoardComponent> entity, ref InteractUsingEvent args)
    {
        if (!args.Handled && _hands.GetActiveItem(args.User) == args.Used)
        {
            if (_boards.TryGetValue(entity.Owner, out var slot) && slot.Station < CityWest &&
                entity.Owner == slot.Project.Boards[slot.Station] &&
                (HasComp<StoryEvidenceComponent>(args.Used) || HeldLegend(args.User) != null &&
                    !(slot is { Station: 1, Project.Kind: RescueKind.Grove, Project.Tested: true } &&
                      slot.Project.Grove.Gifts.Count < 2)) && Reach(args.User, entity.Owner))
            {
                args.Handled = true;
                ReadStories(args.User);
                return;
            }
            args.Handled = TryShowBoard(entity.Owner, args.User);
        }
    }

    private bool TryShowBoard(EntityUid board, EntityUid user)
    {
        if (!_boards.TryGetValue(board, out var slot) || !Reach(user, board) ||
            !_rescueUi.IsUiOpen(board, RescueKey, user) && !_rescueUi.TryOpenUi(board, RescueKey, user))
            return false;
        if (_reading.TryGetValue(user, out var previous) && previous != board && Present(previous))
        {
            _rescueUi.CloseUi(previous, RescueKey, user);
            if (_boards.TryGetValue(previous, out var prior))
                prior.Project.Sun.Operators.Remove(user);
        }
        _reading[user] = board;
        ShowProject(user, board, slot.Project, slot.Station);
        return true;
    }

    private void OnRescueCommand(Entity<RescueBoardComponent> entity, ref RescueCommand args)
    {
        var user = args.Actor;
        if (!_boards.TryGetValue(entity.Owner, out var slot) || _reading.GetValueOrDefault(user) != entity.Owner ||
            !_rescueUi.IsUiOpen(entity.Owner, RescueKey, user) || !Reach(user, entity.Owner) ||
            _lastCommand.GetValueOrDefault(user) > Now || !_players.TryGetSessionByEntity(user, out var session))
            return;

        var (p, station) = slot;
        if (args.Action != RescueAction.Read && args.Revision == p.Revision &&
            BoardActions(user, entity.Owner, p, station, session.UserId).Contains(args.Action) &&
            args.Subject == WorkSubject(p, user, args.Action))
        {
            _lastCommand[user] = Now + TimeSpan.FromMilliseconds(180);
            if (Receiver(p, entity.Owner) is { } destination)
                OperateCrystal(p, destination, entity.Owner, user, args.Action);
            else
                StartWork(p, station, user, args.Action, session.UserId);
        }

        if (_reading.ContainsKey(user))
            ShowProject(user, entity.Owner, p, station);
    }

    // A report can outlive a change of active hand or a switch to another cart.
    private NetEntity? WorkSubject(Project p, EntityUid user, RescueAction action)
    {
        EntityUid? subject = action switch
        {
            RescueAction.SendCart => CompOrNull<PullerComponent>(user)?.Pulling,
            RescueAction.First or RescueAction.Second or RescueAction.Third when p.Kind == RescueKind.Grove =>
                _hands.GetActiveItem(user),
            RescueAction.Supply or RescueAction.Transfer or RescueAction.WindCoil or RescueAction.Expand =>
                _hands.GetActiveItem(user),
            _ => null,
        };
        return subject is { } uid ? GetNetEntity(uid) : null;
    }

    private string Instruction(Project p)
    {
        if (p.Kind == RescueKind.Grove && p.Tested)
            return GroveStatus(p);
        if (p.Live)
        {
            if (!_fallen)
                return ProjectText(p, "-ready");
            switch (p.Kind)
            {
                case RescueKind.Ark:
                    var boat = SkiffStatus(p);
                    return string.IsNullOrEmpty(boat) ? HullStatus(p) : HullStatus(p) + "\n" + boat;
                case RescueKind.Gate:
                    return GateStatus(p);
                case RescueKind.City:
                    return Loc.GetString("rescue-city-go") + "\n" + CityStatus(p);
                case RescueKind.Sun:
                    return Loc.GetString(Outer(p) ? "rescue-turn" : "rescue-repair", ("station", Station(Mirror(p))),
                        ("seconds", Left(p.Next)), ("missed", p.Missed));
                default:
                    return Loc.GetString("rescue-guard");
            }
        }

        if (p.Needs == null)
            return p.Surveyed.Count == 2 ? Loc.GetString("rescue-plan") :
                Loc.GetString("rescue-survey", ("task", ProjectText(p, "-survey")),
                    ("stations", string.Join(", ", new[] { 0, 2 }.Except(p.Surveyed).Select(Station))));
        if (p.Installed.Count != 3)
            return Loc.GetString("rescue-build");
        if (!p.Tested)
        {
            if (p.Fault < 0)
                return ProjectText(p, "-trial");
            var station = Station(p.Fault);
            var other = Station(2 - p.Fault);
            var key = Titles[(int) p.Kind];
            if (p.Kind is RescueKind.Ark or RescueKind.City)
                return p.TrialUntil > Now
                    ? Loc.GetString(key + "-timed", ("station", station), ("seconds", Left(p.TrialUntil)))
                    : Loc.GetString(key + "-begin", ("station", other));
            if (p.Kind == RescueKind.Sun)
                return Loc.GetString("rescue-sun-spot", ("station", station), ("spot", Station(2 - 2 * p.Reading)));
            if (p.Kind == RescueKind.Gate)
                return Loc.GetString(p.Gate.Probed ? "rescue-gate-match" : "rescue-gate-probe",
                    ("station", station), ("other", other));
            return Loc.GetString("rescue-fault", ("task", ProjectText(p, "-fault")), ("station", station));
        }
        if (p.Branch == -1)
            return Loc.GetString("rescue-choice");
        return Loc.GetString("rescue-launch");
    }

    private string Label(Project p, int station, RescueAction action, EntityUid user)
    {
        return action switch
        {
            RescueAction.Campaign when Assignment(user) is { } mission =>
                Loc.GetString("campaign-action-" + mission.Task.ToString().ToLowerInvariant()),
            RescueAction.CampaignLabor => Loc.GetString("campaign-action-labor"),
            RescueAction.Launch when p.Kind == RescueKind.Grove && p.Grove.Seals < 2 =>
                Loc.GetString("rescue-grove-light"),
            RescueAction.First => ProjectText(p, "-first"),
            RescueAction.Second => ProjectText(p, "-second"),
            RescueAction.Third => ProjectText(p, "-third"),
            RescueAction.Trial when p.Tested => Loc.GetString("rescue-repeat"),
            RescueAction.Substitute => Loc.GetString("rescue-substitute",
                ("material", Loc.GetString(Materials[(int) Rare(p, station)!.Material]))),
            RescueAction.Maintain when p.Kind == RescueKind.City => Loc.GetString("rescue-city-vent"),
            RescueAction.Enter => ProjectText(p, "-enter"),
            RescueAction.Transfer when _hands.GetActiveItem(user) is { } item && Destination(p, Material(item)) is { } other =>
                Loc.GetString("rescue-transfer", ("project", ProjectText(other))),
            _ => Loc.GetString("rescue-action-" + action.ToString().ToLowerInvariant()),
        };
    }

    private IEnumerable<string> Details(Project p, int station, EntityUid user)
    {
        if (p.Kind == RescueKind.City && _fallen && p.Live)
        {
            var seats = _sheltered.Count(pair => pair.Value == p);
            var underground = _sheltered.Count(pair => pair.Value == p && InHall(p, pair.Key));
            yield return Loc.GetString("rescue-city-seats", ("used", seats), ("total", Room(p)),
                ("below", underground), ("above", seats - underground));
            yield return Loc.GetString("rescue-city-lift");
            if (station != CityPlot)
                yield return CropText(p);
            if (station >= CityWest)
            {
                if (station == CityPlot)
                    yield return Loc.GetString("rescue-city-plan");
                yield return ProjectText(p, "-shift");
                yield return ProjectText(p, p.Branch == 0 ? "-first" : "-second");
                yield break;
            }
        }
        if (p.Kind == RescueKind.Ark && p.Live && _fallen)
        {
            if (p.Ark.Crew.Contains(user))
                yield return Loc.GetString("rescue-skiff-enrolled");
            if (p.Ark.Davit >= 0)
                yield return Loc.GetString("rescue-skiff-about");
            if (p.Reinforced)
                yield return Loc.GetString("rescue-ark-braced");
        }
        if (p.Kind == RescueKind.Sun && p.Tested)
            foreach (var line in LightDetails(p, null))
                yield return line;
        foreach (var gift in p.Gifts)
            yield return gift;
        if (_fallen && !p.Live)
            yield return Loc.GetString(p.EmergencyOpen ? "rescue-refuge" : "rescue-urgent",
                ("count", p.Emergency.Count), ("seats", Room(p)));
        if (p.Live || p.EmergencyOpen)
        {
            var moving = p.Live && p.Transport;
            var inside = moving ? p.Passengers.Count : _sheltered.Count(pair => pair.Value == p);
            if (p.Kind != RescueKind.City || !p.Live || !_fallen)
                yield return Loc.GetString(moving ? "rescue-ferry" : "rescue-capacity", ("inside", inside),
                    ("inner", Seats(Headcount, false) + p.Reserve), ("total", Room(p)), ("trips", p.Trips));
            if (p.Live)
                yield return Loc.GetString("rescue-expansion");
        }
        if (p.Kind == RescueKind.Gate && p.Tested)
        {
            if (p.Step == 0 && !p.Reinforced)
                yield return Loc.GetString("rescue-gate-coil");
            if (p.Live && _fallen)
                yield return Loc.GetString("rescue-gate-wagon", ("side", Station(p.Gate.FreightSide)),
                    ("other", Station(2 - p.Gate.FreightSide)), ("count", p.Gate.Carts));
        }
        if (p.Fault >= 0 && p.Kind == RescueKind.Ark && p.Carrier == user && p.TrialUntil > Now)
            yield return Loc.GetString("rescue-ballast");
        yield return ProjectText(p, "-about");
        if (!p.Live)
        {
            yield return ProjectText(p, "-roles");
            if (Specialist(p.Kind, user))
                yield return Loc.GetString("rescue-skilled");
        }

        if (p.Needs != null && p.Installed.Count < 3)
        {
            for (var i = 0; i < 3; i++)
            {
                var supplies = p.Installed.Contains(i) ? Loc.GetString("rescue-installed") :
                    string.Join(", ", p.Needs[i].Select(n => Loc.GetString("rescue-entry",
                        ("material", Loc.GetString(Materials[(int) n.Material])), ("done", n.Amount - n.Remaining),
                        ("total", n.Amount))));
                yield return Loc.GetString("rescue-section", ("dir", Station(i)),
                    ("part", Loc.GetString($"ent-MedievalRescue{p.Kind}{i}")), ("list", supplies));
            }
            yield return Loc.GetString("rescue-items");
        }
        if (p.Tested && !_fallen)
            yield return ProjectText(p, "-reward");
        if (p.Reinforced)
            yield return Loc.GetString(p.Kind == RescueKind.Gate ? "rescue-gate-charged" : "nine-reinforced");
        if (p.Revelry > Now)
            yield return Loc.GetString("nine-feast", ("seconds", Left(p.Revelry)));
        if (p.Kind == RescueKind.Grove && p.Tested)
        {
            if (_election.Chosen is { } elected && CurrentVow(user)?.Vow == elected && p.Grove.Gifts.Count == 1)
                yield return Loc.GetString("nine-witness");
            for (var i = 0; i < p.Grove.Gifts.Count; i++)
                yield return PledgeRecord(p.Grove.Gifts[i], 2 * i);
            yield return ProjectText(p, "-options");
            if (p.Live && _fallen && !Outer(p))
                yield return Loc.GetString("rescue-grove-inner");
        }
        if (p.Branch >= 0)
            yield return p.Bonus ? Loc.GetString("rescue-both") : ProjectText(p, p.Branch == 0 ? "-first" : "-second");
        if (p.Tested && !p.Live && p.Kind != RescueKind.Grove)
            yield return ProjectText(p, "-options");
        if (p.Live && p.Kind is RescueKind.City or RescueKind.Sun)
            yield return ProjectText(p, "-shift");
        if (p.Live && p.Kind == RescueKind.Ark && p.Boarding.Contains(user))
            yield return Loc.GetString("rescue-enrolled");
        if (station != 1)
            yield return Loc.GetString("rescue-walk", ("direction", Station(2 - station)));
    }

    private IEnumerable<RescueAction> BoardActions(EntityUid user, EntityUid board, Project p, int station,
        Robust.Shared.Network.NetUserId account)
    {
        if (Receiver(p, board) is { } destination)
            return MirrorActions(p, board, destination, user, account);
        var actions = Allowed(p, station, user, account);
        if (p.Ark.Wheel == board)
            return actions.Where(action => action is RescueAction.JoinSkiff or RescueAction.LeaveSkiff);
        return board == p.Parts[1] ? actions.Where(action => action == RescueAction.Descend) : actions;
    }

    private void ShowProject(EntityUid user, EntityUid board, Project p, int station)
    {
        if (!_players.TryGetSessionByEntity(user, out var session))
            return;
        var actions = BoardActions(user, board, p, station, session.UserId)
            .Select(action => new RescueOption(action, Label(p, station, action, user), WorkSubject(p, user, action))).ToArray();
        var receiver = Receiver(p, board);
        var post = receiver != null ? Loc.GetString("ent-MedievalSolarCrystal") :
            board == p.Ark.Wheel ? Loc.GetString("ent-MedievalArkSkiff") : Station(station);
        var phase = Loc.GetString("rescue-phase", ("stage", Loc.GetString("rescue-stage-" + p.Progress)),
            ("station", post), ("number", p.Contributors.Count));
        var task = station switch
        {
            CityPlot => CropText(p) + "\n" + CityStatus(p),
            >= CityWest => CityStatus(p) + "\n" + Loc.GetString("rescue-city-plan"),
            _ => Instruction(p),
        };
        if (p.Fault >= 0 && p.Kind == RescueKind.Gate && p.Gate.Probed && station == 2 - p.Fault)
        {
            var glyph = p.Reading switch { 0 => "rescue-action-star", 1 => "rescue-action-flame", _ => "rescue-action-wave" };
            task = Loc.GetString("rescue-reading", ("rune", Loc.GetString(glyph))) + "\n" + task;
        }
        if (receiver != null)
            task = MirrorTask(p, board, user);
        else if (station < CityWest && board == p.Boards[station] && Assignment(user) is { } mission)
            task = AssignmentHint(mission) + "\n" + task;
        var details = receiver != null ? LightDetails(p, receiver) : Details(p, station, user);
        _rescueUi.ServerSendUiMessage(board, RescueKey, new RescueReport(Location(p), phase, p.Progress,
            task, details.ToArray(), actions, p.Revision, HallReport(p, user), LightChart(p, receiver),
            PierChart(p, station), GateChart(p, station), GroveChart(p, station, user)), user);
    }
}
