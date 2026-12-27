using System.Linq;
using Content.Server.Imperial.Medieval.Factions;
using Content.Server.Imperial.Medieval.Mine;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Zlevels;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private sealed record Journey(NetUserId Owner, FactionReliefGoal Mission, int Step, MapId Map,
        int? Destination, EntityUid Board, MapCoordinates? Waypoint, TimeSpan CheckAt);

    private readonly Dictionary<EntityUid, Journey> _journeys = new();
    private readonly Dictionary<EntityUid, TimeSpan> _nextGuide = new();

    private bool CanGuide(EntityUid user)
    {
        if (!Living(user) || _nextGuide.GetValueOrDefault(user) > Now)
            return false;
        _nextGuide[user] = Now + Seconds(1);
        return true;
    }

    private bool PublicEntrance(EntityUid uid, LadderComponent ladder) =>
        Present(uid) && ladder.Enabled && ladder.LadderDoorState == LadderDoorState.Opened &&
        ladder.LadderIndicatorState == LadderIndicatorState.Unlocked &&
        (ladder.MoveByClickEnabled || ladder.MoveByCollideEnabled) &&
        MetaData(uid).EntityPrototype?.ID is "MoveBetweenLocations" or "MoveBetweenLocationsCave" or "MoveBetweenCaves";

    private IEnumerable<RescueRoutes.Passage> PublicPassages()
    {
        // Group before filtering. A third (even hidden) endpoint makes the destination ambiguous.
        var groups = Actors<LadderComponent>().GroupBy(pair => (pair.Comp.GroupID, pair.Comp.LadderID));
        foreach (var group in groups)
        {
            if (group.Count() != 2 || string.IsNullOrWhiteSpace(group.Key.GroupID) ||
                string.IsNullOrWhiteSpace(group.Key.LadderID) || group.Key.GroupID == "default" ||
                group.Key.LadderID == "default")
                continue;

            var (a, first) = group.First();
            var (b, second) = group.Last();
            if (!PublicEntrance(a, first) || !PublicEntrance(b, second))
                continue;
            var from = _transform.GetMapCoordinates(a);
            var to = _transform.GetMapCoordinates(b);
            if (from.MapId == MapId.Nullspace || to.MapId == MapId.Nullspace || from.MapId == to.MapId)
                continue;
            yield return new(from, to, first.MoveByCollideEnabled ? RescueRoutes.PassageMethod.Walk : RescueRoutes.PassageMethod.Click);
            yield return new(to, from, second.MoveByCollideEnabled ? RescueRoutes.PassageMethod.Walk : RescueRoutes.PassageMethod.Click);
        }

        foreach (var p in _projects)
        {
            if (p.Hall is { } hall && Present(hall.Board(CityLift)) && Present(p.Boards[1]))
                yield return new(_transform.GetMapCoordinates(hall.Board(CityLift)),
                    _transform.GetMapCoordinates(p.Boards[1]), RescueRoutes.PassageMethod.CityLift);
        }

        foreach (var (lower, upper) in EntityManager.System<DeepMineSystem>().OpenStairs())
        {
            if (Present(lower) && Present(upper))
                yield return new(_transform.GetMapCoordinates(lower), _transform.GetMapCoordinates(upper), RescueRoutes.PassageMethod.Ascend);
        }
    }

    internal RescueRoutes RoutesFrom(EntityUid user) => new(_transform.GetMapCoordinates(user), PublicPassages);

    private string DirectionsTo(MapCoordinates origin, RescueRoutes.Route? route)
    {
        if (route is not { } path)
            return Loc.GetString("campaign-path-isolated");
        var delta = path.Waypoint.Position - origin.Position;
        var x = (int) Math.Round(delta.X);
        var y = (int) Math.Round(delta.Y);
        var east = x == 0 ? "" : Loc.GetString(x > 0 ? "campaign-path-east" : "campaign-path-west", ("n", Math.Abs(x)));
        var north = y == 0 ? "" : Loc.GetString(y > 0 ? "campaign-path-north" : "campaign-path-south", ("n", Math.Abs(y)));
        var direction = (x, y) switch
        {
            (0, 0) => Loc.GetString("campaign-path-here"),
            (_, 0) => east,
            (0, _) => north,
            _ => Loc.GetString("campaign-path-diagonal", ("x", east), ("y", north)),
        };
        if (path.Crossings == 0)
            return direction;
        var hint = path.Method switch
        {
            RescueRoutes.PassageMethod.CityLift => "rescue-city-path",
            RescueRoutes.PassageMethod.Ascend => "campaign-path-ascend",
            RescueRoutes.PassageMethod.Click => "campaign-path-click",
            _ => "campaign-path-cross",
        };
        return Loc.GetString(hint, ("direction", direction), ("count", path.Crossings));
    }

    private void OnRequestRoute(RequestFactionRouteEvent ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user || !CanGuide(user))
            return;
        if (Assignment(user) is not { } mission || mission.MissingSince != null)
        {
            StopRoute(user);
            _popup.PopupEntity(Loc.GetString("campaign-path-inactive"), user, user);
            return;
        }
        _roadGuides.Remove(user);
        _errandGuides.Remove(user);
        _storyGuides.Remove(user);
        _legendGuides.Remove(user);
        ShowRoute(user, args.SenderSession, mission, ev.Destination);
    }

    internal (EntityUid Board, RescueRoutes.Route Route)? NextPost(FactionReliefGoal mission, RescueRoutes routes,
        int? destination = null)
    {
        (EntityUid Board, RescueRoutes.Route Route)? best = null;
        foreach (var project in _projects)
        {
            if (destination != null && (int) project.Kind != destination ||
                NextStation(mission, project) is not { } index)
                continue;
            var board = project.Boards[index];
            if (Present(board) && routes.To(_transform.GetMapCoordinates(board)) is { } route &&
                (best == null || route.Cost < best.Value.Route.Cost))
                best = (board, route);
        }
        return best;
    }

    private void ShowRoute(EntityUid user, ICommonSession session, FactionReliefGoal mission,
        int? destination, bool automatic = false)
    {
        // A teammate may have committed the assignment to another site since the menu was opened.
        if (destination != null && !_projects.Any(p => (int) p.Kind == destination && NextStation(mission, p) != null))
            destination = null;
        var routes = RoutesFrom(user);
        var next = NextPost(mission, routes, destination);
        var journey = new Journey(session.UserId, mission, mission.Step, routes.Origin.MapId, destination,
            next?.Board ?? EntityUid.Invalid, next?.Route.Waypoint, Now + Seconds(8));
        _journeys.TryGetValue(user, out var previous);
        _journeys[user] = journey;
        if (automatic && previous != null && previous.Map == journey.Map && previous.Board == journey.Board &&
            previous.Waypoint == journey.Waypoint && previous.Step == journey.Step)
            return;

        RaiseNetworkEvent(new FactionWaypointEvent(GetNetEntity(user), journey.Waypoint), session);
        var text = DirectionsTo(routes.Origin, next?.Route);
        if (next != null)
        {
            var (project, index) = _boards[journey.Board];
            text = Loc.GetString("campaign-path-post", ("project", ProjectText(project)), ("post", Post(index)),
                ("direction", text));
        }
        _messages.DispatchServerMessage(session, text);
        _popup.PopupEntity(text, user, user);
    }

    private void StopRoute(EntityUid user)
    {
        var owner = _journeys.Remove(user, out var previous) ? previous.Owner :
            _roadGuides.Remove(user, out var guide) ? guide.Owner :
            _errandGuides.Remove(user, out var errand) ? errand.Owner :
            _storyGuides.Remove(user, out var story) ? story.Owner :
            _legendGuides.Remove(user, out var legend) ? legend.Owner : (NetUserId?) null;
        if (owner != null && Present(user) &&
            _players.TryGetSessionByEntity(user, out var session) && owner == session.UserId)
            RaiseNetworkEvent(new FactionWaypointEvent(GetNetEntity(user), null), session);
    }

    private void UpdateRoutes()
    {
        if (_journeys.Count == 0 && _nextGuide.Count == 0)
            return;
        foreach (var user in _nextGuide.Keys.Where(u => _nextGuide[u] <= Now).ToArray())
            _nextGuide.Remove(user);
        foreach (var (user, journey) in _journeys.ToArray())
        {
            if (!Living(user) || !_players.TryGetSessionByEntity(user, out var session) ||
                session.UserId != journey.Owner || Assignment(user) != journey.Mission)
            {
                StopRoute(user);
                continue;
            }

            // Do not search on movement. The client draws from the player's current position.
            // Recheck remote links periodically in case a passage opens or is disabled.
            if (Transform(user).MapID != journey.Map || journey.Mission.Step != journey.Step ||
                journey.Board.IsValid() && (!Present(journey.Board) || !_boards.TryGetValue(journey.Board, out var current) ||
                    NextStation(journey.Mission, current.Project) != current.Station) ||
                Now >= journey.CheckAt && (!journey.Board.IsValid() || Transform(journey.Board).MapID != journey.Map))
                ShowRoute(user, session, journey.Mission, journey.Destination, true);
        }
    }
}
