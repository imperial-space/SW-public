using System.Linq;
using System.Numerics;
using Content.Server.Imperial.Medieval.Mine;
using Content.Server.MagicBarrier.Components;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class RescueBoardComponent : Component;

[RegisterComponent]
public sealed partial class RescueSiteComponent : Component;

internal enum RescueKind : byte { Ark, Sun, City, Gate, Grove }
internal enum Supply : byte { Planks, Rope, Metal, Food, Stone, Coal, Crystal }

public sealed partial class LastBellsSystem
{
    [Dependency] private readonly UserInterfaceSystem _rescueUi = default!;
    private const RescueUiKey RescueKey = RescueUiKey.Board;

    internal sealed class Need(Supply material, int amount)
    {
        public readonly Supply Material = material;
        public readonly int Amount = amount;
        public int Remaining = amount;
    }

    internal sealed class Project(RescueKind kind, EntityCoordinates center)
    {
        public readonly RescueKind Kind = kind;
        public readonly EntityCoordinates Center = center;
        public readonly EntityUid[] Boards = new EntityUid[3];
        public readonly EntityUid[] Parts = new EntityUid[3];
        public readonly HashSet<int> Surveyed = new();
        public readonly HashSet<int> Installed = new();
        public readonly HashSet<int> Emergency = new();
        public readonly Dictionary<EntityUid, string> Contributors = new();
        public readonly Dictionary<NetUserId, string> Passengers = new();
        public readonly List<EntityUid> Lamps = new();
        public EntityUid GuideLight;
        public int LitStation = -1;
        public readonly ExodusRoute Gate = new();
        public readonly SacredGrove Grove = new();
        public readonly int[] Pattern = [0, 1, 2];
        public readonly HashSet<EntityUid> Boarding = new();
        public Need[][]? Needs;
        public EntityUid Shrine;
        public readonly ArkVoyage Ark = new();
        public readonly SunMirrors Sun = new();
        public CityHall? Hall;
        public Sowing Crop;
        public int Revision;
        public int Fault = -1;
        public int Reading;
        public EntityUid Carrier;
        public TimeSpan TrialUntil;
        public int Branch = -1;
        public bool Tested;
        public bool Live;
        public bool Bonus;
        public bool Freight;
        public bool Warned;
        public bool Reinforced;
        public TimeSpan Revelry;
        public int Expansion;
        public int Reserve;
        public int ExtraSeats;
        public int Supplies;
        public readonly List<string> Gifts = new();
        public int Missed;
        public int Step;
        public int Trips;
        public int FreeSeats;
        public int Cargo;
        public TimeSpan Deadline;
        public TimeSpan Next;
        public bool EmergencyOpen => Emergency.Count >= 2;
        public bool CanShelter => Live || EmergencyOpen;
        public bool Transport => Kind is RescueKind.Ark or RescueKind.Gate;
        public int Progress => Live ? 4 : Tested ? 3 : Installed.Count == 3 ? 2 : Needs != null ? 1 : 0;
        public EntityCoordinates At(int station) => Center.Offset(Vector2.UnitX * (station - 1) * 5);
    }

    private readonly List<Project> _projects = new();
    private readonly Dictionary<EntityUid, (Project Project, int Station)> _boards = new();
    private readonly Dictionary<EntityUid, EntityUid> _reading = new();
    private readonly Dictionary<EntityUid, TimeSpan> _lastCommand = new();
    private readonly HashSet<EntityUid> _working = new();
    private TimeSpan _nextPlacement;
    private int _rescuePopulation;
    internal IReadOnlyList<Project> Projects => _projects;
    private static readonly string[] Titles = ["rescue-ark", "rescue-sun", "rescue-city", "rescue-gate", "rescue-grove"];
    private static readonly string[] Materials =
    [
        "rescue-planks", "rescue-rope", "rescue-metal", "rescue-food", "rescue-stone", "rescue-coal", "rescue-crystal",
    ];

    private string ProjectText(Project p, string suffix = "") => Loc.GetString(Titles[(int) p.Kind] + suffix);
    private string Station(int index) => Loc.GetString(index < CityWest
        ? StationNames[index]
        : "ent-" + HallStations[index - CityWest]);

    private void InitializeProjects()
    {
        SubscribeLocalEvent<RescueBoardComponent, ActivateInWorldEvent>(OpenProject);
        SubscribeLocalEvent<RescueBoardComponent, InteractUsingEvent>(OpenWithSupplies);
        SubscribeLocalEvent<RescueBoardComponent, RescueCommand>(OnRescueCommand);
        InitializeRescue();
    }

    private void ResetProjects()
    {
        _campaigns.Clear();
        _journeys.Clear();
        _nextGuide.Clear();
        _projects.Clear();
        _boards.Clear();
        _reading.Clear();
        _working.Clear();
        _lastCommand.Clear();
        _nextPlacement = default;
        _rescuePopulation = 0;
        ResetRescue();
    }

    private void PrepareProjects(EntityUid barrier)
    {
        if (_projects.Count != 0 || !Present(barrier) || Transform(barrier).GridUid == null)
            return;

        var rng = new Random(_random.Next());
        var sites = FindSites(barrier, rng, true);
        // Keep at least two unrelated sites available for the collapse, including mapped disaster anchors.
        var reserved = sites.Where(s => !s.ProjectAnchor).OrderByDescending(s => s.DisasterAnchor)
            .ThenByDescending(s => s.Lowland || s.Field != null).Take(sites.Count >= 7 ? 4 : 2).ToHashSet();
        var available = sites.Where(s => !reserved.Contains(s) && !s.DisasterAnchor).ToList();
        if (available.Count < 3 || sites.Count < 5)
            return;

        var types = Enum.GetValues<RescueKind>();
        rng.Shuffle(types);
        var surface = SettlementMap(barrier);
        var mines = Actors<DeepMineBoardComponent>().Where(b => b.Comp.Depth == 0 &&
            Transform(b.Uid).MapID == surface).Select(b => _transform.GetMapCoordinates(b.Uid)).ToList();
        foreach (var type in types.Take(3).OrderBy(t => t == RescueKind.Ark ? 0 : t == RescueKind.City ? 1 : 2))
        {
            var site = available.OrderByDescending(s => s.ProjectAnchor)
                .ThenByDescending(s => type == RescueKind.Ark && s.Lowland || type == RescueKind.Grove && s.Field != null)
                .ThenBy(s => type == RescueKind.City && mines.Count > 0
                    ? mines.Min(m => Vector2.DistanceSquared(m.Position, s.Position.ToMap(EntityManager, _transform).Position))
                    : 0).First();
            available.Remove(site);
            PlaceProject(type, site.Position, rng);
        }

        if (!_fallen)
            Announce(Loc.GetString("rescue-announcement", ("places", string.Join("\n", _projects.Select(Location)))));
    }

    internal Project PlaceProject(RescueKind type, EntityCoordinates center, Random rng)
    {
        var project = new Project(type, center);
        rng.Shuffle(project.Pattern);
        _projects.Add(project);
        PlaceBoards(project);
        return project;
    }

    private string Location(Project p) => Loc.GetString("rescue-place", ("project", ProjectText(p)),
        ("x", (int) MathF.Floor(p.Center.X)), ("y", (int) MathF.Floor(p.Center.Y)));

    private void PlaceBoards(Project project)
    {
        PlaceShrine(project);
        for (var i = 0; i < 3; i++)
        {
            var uid = project.Boards[i];
            if (Present(uid))
                continue;
            _boards.Remove(uid);
            var proto = i switch { 0 => "MedievalRescueWest", 1 => "MedievalRescueBoard", _ => "MedievalRescueEast" };
            uid = project.Boards[i] = Spawn(proto, project.At(i));
            _boards[uid] = (project, i);
        }

        if (_fallen && project.Live && project.Kind == RescueKind.City)
        {
            var hatch = project.Parts[1];
            if (!Present(hatch))
            {
                _boards.Remove(hatch);
                hatch = project.Parts[1] = Spawn("MedievalRescueCity1", project.Center.Offset(Vector2.UnitY));
            }
            _boards[hatch] = (project, 1);
            RestoreHall(project);
        }
    }

    private void OpenEmergency(EntityUid barrier)
    {
        PrepareProjects(barrier);
        _rescuePopulation = Math.Max(1, Survivors().Count());
        foreach (var p in _projects)
        {
            p.Revision++;
            p.Next = p.Transport ? Now : Now + Seconds(90);
            p.Deadline = default;
            p.Step = 0;
            ResetMirrors(p);
            UpdateLights(p);
        }
    }

    private void UpdateProjects()
    {
        if (_projects.Count == 0 && !_fallen && Now >= _nextPlacement)
        {
            _nextPlacement = Now + Seconds(30);
            foreach (var (uid, _) in Actors<MagicBarrierComponent>())
            {
                PrepareProjects(uid);
                if (_projects.Count != 0)
                    break;
            }
        }

        if (_projects.Count == 0)
            return;
        foreach (var p in _projects)
        {
            if (!Present(p.Center.EntityId))
                continue;
            PlaceBoards(p);
            if (p.TrialUntil != default && p.TrialUntil <= Now)
            {
                if (p.Reinforced)
                {
                    p.Reinforced = false;
                    p.TrialUntil = Now + Seconds(45);
                }
                else
                {
                    p.TrialUntil = default;
                    p.Carrier = default;
                }
                p.Revision++;
            }
            if (_fallen)
                TickRescue(p);
            GuideStation(p);
        }

        if (_fallen)
            TrackShelter();
        foreach (var (user, board) in _reading.ToArray())
        {
            if (!Present(board) || !Present(user) || !_rescueUi.IsUiOpen(board, RescueKey, user) ||
                !_boards.TryGetValue(board, out var slot) || !Reach(user, board))
            {
                _reading.Remove(user);
                _lastCommand.Remove(user);
                foreach (var site in _projects)
                    site.Sun.Operators.Remove(user);
                continue;
            }
            ShowProject(user, board, slot.Project, slot.Station);
        }
    }

    private void GuidedProjects(EntityUid user, RescueRoutes routes)
    {
        if (!_players.TryGetSessionByEntity(user, out var session))
            return;
        var projects = _projects.Where(Available)
            .Select(p => (Site: p, Route: routes.To(p.Center.ToMap(EntityManager, _transform))))
            .OrderBy(x => x.Route?.Cost ?? float.MaxValue);
        foreach (var (project, route) in projects)
        {
            _messages.DispatchServerMessage(session, Loc.GetString("rescue-guide",
                ("place", Location(project)), ("route", DirectionsTo(routes.Origin, route)), ("task", Instruction(project))));
        }
    }

    private void GuideStation(Project p)
    {
        if (p.Kind is not (RescueKind.Gate or RescueKind.Grove))
            return;

        var station = -1;
        if (p.Kind == RescueKind.Grove && p.Tested)
        {
            var pending = p.Grove.Gifts.FindIndex(g => !g.Sealed);
            if (pending >= 0)
                station = 2 * pending;
            else if (!p.Live || p.Grove.Gifts.Count < 2)
                station = 1;
        }
        else if (p.Kind == RescueKind.Gate)
        {
            if (p.Fault >= 0)
                station = p.Gate.Probed ? p.Fault : 2 - p.Fault;
            else if (p.Live && _fallen && p.Next <= Now)
            {
                if (p.Step < 3)
                    station = p.Pattern[p.Step];
                else if (!p.Gate.Sent)
                    station = p.Gate.Grounded ? p.Gate.FreightSide : 2 - p.Gate.FreightSide;
            }
        }

        if (p.LitStation == station && (station == -1 || Present(p.GuideLight)))
            return;
        if (Present(p.GuideLight))
            QueueDel(p.GuideLight);
        p.LitStation = station;
        p.GuideLight = station < 0 ? default : Spawn("MedievalRescueGuideLight", p.At(station));
    }

    private void Changed(Project p, EntityUid user)
    {
        p.Revision++;
        GuideStation(p);
        p.Contributors.TryAdd(user, FormattedMessage.EscapeText(MetaData(user).EntityName));
        _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", p.Center);
    }
}
