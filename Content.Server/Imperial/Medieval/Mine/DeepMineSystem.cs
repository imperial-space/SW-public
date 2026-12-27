using System.Linq;
using System.Numerics;
using Content.Server.MedievalJobSpawn.Components;
using Content.Server.Popups;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Imperial.Medieval.Mine;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Stacks;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Mine;

public sealed partial class DeepMineSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _time = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedStackSystem _stacks = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;

    private sealed class Wing
    {
        public int Stress;
        public TimeSpan Idle, Collapse, Safe, Gas, GasUntil, Flood, Shock, Reveal;
        public TimeSpan? LastBlast;
        public Vector2i Last, Zone;
        public readonly List<EntityUid> Gate = new();
        public readonly Dictionary<MineThreat, List<EntityUid>> Signs = new();
        public bool Vent, Ground, Timber, Ants, Journal, Sealed;
        public int Noise, GuardCount;
        public readonly List<EntityUid> Outline = new();
        public readonly Dictionary<EntityUid, TimeSpan> Heat = new();
        public readonly HashSet<Vector2i> Anchors = new();
        public readonly HashSet<Vector2i> Fog = new();
        public TimeSpan Explored;
    }

    private sealed class Level(MinePlan plan, MapId map, EntityUid grid)
    {
        public readonly MinePlan Plan = plan;
        public readonly MapId Map = map;
        public readonly EntityUid Grid = grid;
        public int Depth => Plan.Depth;
        public EntityUid Board;
        public EntityUid? Heart;
        public readonly Wing[] Wings = [new(), new()];
        public readonly Dictionary<Vector2i, EntityUid> Rocks = new();
        public readonly Dictionary<Vector2i, EntityUid> Debris = new();
        public readonly Dictionary<Vector2i, (char Icon, TimeSpan Until)> Marks = new();
        public readonly HashSet<Vector2i> Supports = new();
        public readonly HashSet<int> Found = new();
        public readonly EntityUid[] Weights = new EntityUid[2];
        public readonly TimeSpan[] Missing = new TimeSpan[2];
        public int[] Pattern = [];
        public int Progress;
        public int River = -1;
        public int Flow = -1;
        public TimeSpan Divert;
        public TimeSpan Echo;
        public bool EchoGranted;
        public EntityCoordinates At(Vector2i p) => new(Grid, (Vector2) p + new Vector2(0.5f));
    }

    private sealed class Shift
    {
        public int Seed, Open = 1;
        public EntityUid Entrance;
        public EntityCoordinates? Surface;
        public readonly Dictionary<int, Level> Levels = new();
        public readonly Dictionary<EntityUid, View> Readers = new();
        public readonly List<Order> Orders = new();
        public int Number;
        public readonly Hoist Lift = new();
        public readonly Decision Heart = new();
        public TimeSpan Brace, Evacuate, Warning, NextSupport, NextEvent, NextStar;
        public bool Ringing, Unstable, Fallen, Weak, SampleReserved;
        public readonly Dictionary<EntityUid, TimeSpan> Wards = new();
        public Incident? Event;
        public MineDevice LastEvent;
        public string News = "";
    }

    internal int Deepest => _shift.Open;
    private Shift _shift = new();
    private TimeSpan _tick;
    private TimeSpan Now => _time.CurTime;
    private static TimeSpan Sec(double s) => TimeSpan.FromSeconds(s);
    private int Left(TimeSpan until) => Math.Max(0, (int) Math.Ceiling((until - Now).TotalSeconds));
    private string SideName(int side) => side == 0 ? Loc.GetString("deep-mine-west") : Loc.GetString("deep-mine-east");
    private static int Dist(Vector2i a, Vector2i b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    private static bool Miner(MedievalFactionMemberComponent m) => m.Faction == "Miner";
    private bool Miner(EntityUid user) => TryComp<MedievalFactionMemberComponent>(user, out var m) && Miner(m);
    private bool Chief(EntityUid user) => TryComp<MedievalFactionMemberComponent>(user, out var m) && Miner(m)
        && m.EffectiveMenuAccess == FactionMenuAccess.Full;
    private bool Reach(EntityUid user, EntityUid target) => !TerminatingOrDeleted(user) && !TerminatingOrDeleted(target)
        && !EntityManager.IsQueuedForDeletion(target) && _mobs.IsAlive(user)
        && _interaction.InRangeUnobstructed(user, target, overlapCheck: false);
    private IEnumerable<EntityUid> Crew() => _players.Sessions.Select(p => p.AttachedEntity)
        .OfType<EntityUid>().Where(u => Exists(u) && _mobs.IsAlive(u) && Miner(u));
    public bool BlocksSummons(EntityUid user)
    {
        if (Below(user) == null)
            return Exists(_shift.Entrance) && _transform.GetMapCoordinates(user).InRange(_transform.GetMapCoordinates(_shift.Entrance), 4f);
        var p = Cell(user);
        return Dist(p, default) <= 4 || Dist(p, new Vector2i(0, -2)) <= 3;
    }

    private Level? Below(EntityUid uid) => _shift.Levels.Values.FirstOrDefault(l => l.Map == Transform(uid).MapID);
    private Vector2i Cell(EntityUid uid) => _transform.GetWorldPosition(uid).Floored();
    private void Say(EntityUid user, string text) => _popup.PopupEntity(text, user, user);
    private void News(string text)
    {
        _shift.News = text;
        foreach (var u in Crew())
            Say(u, text);
    }
    private void Sound(EntityUid uid, string name = "soft_bell_ding") =>
        _audio.PlayPvs($"/Audio/Imperial/Medieval/{name}.ogg", uid);
    private EntityUid Drop(string proto, EntityCoordinates at, int amount = 1)
    {
        var item = Spawn(proto, at);
        if (TryComp<StackComponent>(item, out var stack))
            _stacks.SetCount(item, amount, stack);
        else
            for (var n = 1; n < amount; n++)
                Spawn(proto, at);
        return item;
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => ResetShift());
        EntityManager.BeforeEntityFlush += ResetShift;
        SubscribeLocalEvent<DeepMineBoardComponent, ActivateInWorldEvent>(OpenBoard);
        SubscribeLocalEvent<DeepMineBoardComponent, MineCommand>(OnCommand);
        InitializeDigging();
        InitializeHazards();
    }

    public override void Shutdown()
    {
        EntityManager.BeforeEntityFlush -= ResetShift;
        base.Shutdown();
    }

    private void ResetShift()
    {
        _shift = new();
        _tick = default;
    }

    public override void Update(float frameTime)
    {
        if (_tick > Now)
            return;
        _tick = Now + Sec(1);
        FindEntrance();
        if (!Exists(_shift.Entrance))
            return;
        UpdateLift();
        if (_shift.Levels.Count != 0)
        {
            Explore();
            UpdateHazards();
            UpdateIncidents();
            UpdateDecision();
        }
        foreach (var (reader, view) in _shift.Readers.ToArray())
        {
            if (!Exists(view.Board) || !Exists(reader) || !_ui.IsUiOpen(view.Board, Key, reader))
                _shift.Readers.Remove(reader);
            else
                Render(reader, view);
        }
    }

    internal void FindEntrance()
    {
        if (Exists(_shift.Entrance))
            return;
        var boards = EntityQueryEnumerator<DeepMineBoardComponent>();
        while (boards.MoveNext(out var uid, out var board))
        {
            if (board.Depth != 0 || Transform(uid).MapID == MapId.Nullspace)
                continue;
            RegisterEntrance(uid);
            return;
        }
        if (_shift.Surface is { } pos && Exists(pos.EntityId))
        {
            RegisterEntrance(Spawn("MedievalMineHeadframe", pos));
            return;
        }
        var first = Crew().FirstOrDefault();
        if (!Exists(first))
            return;
        var points = EntityQueryEnumerator<MedievalJobPointComponent>();
        while (points.MoveNext(out var uid, out var point))
            if (point.SpawnType == "Mine" && Transform(uid).MapID == Transform(first).MapID && Place(uid))
                return;
        Place(first);

        bool Place(EntityUid anchor)
        {
            if (Transform(anchor).GridUid is not { } grid || Below(anchor) != null)
                return false;
            var center = _transform.ToCoordinates(grid, _transform.GetMapCoordinates(anchor));
            foreach (var offset in new[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY, Vector2.Zero })
            {
                var spot = center.Offset(offset);
                if (!_turf.TryGetTileRef(spot, out var tile) || tile.Value.Tile.IsEmpty ||
                    _turf.IsTileBlocked(tile.Value, CollisionGroup.MobMask))
                    continue;
                RegisterEntrance(Spawn("MedievalMineHeadframe", spot));
                Say(first, Loc.GetString("deep-mine-entrance-open"));
                return true;
            }
            return false;
        }
    }

    private void RegisterEntrance(EntityUid uid)
    {
        _shift.Entrance = uid;
        _shift.Surface = Transform(uid).Coordinates;
        if (_shift.Levels.Count == 0)
            _shift.Seed = _random.Next();
    }
}
