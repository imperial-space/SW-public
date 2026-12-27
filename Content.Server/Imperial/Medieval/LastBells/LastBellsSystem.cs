using System.Linq;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.GameTicking.Rules;
using Content.Server.MagicBarrier;
using Content.Server.Popups;
using Content.Shared.Damage;
using Content.Shared.GameTicking;
using Robust.Shared.Utility;
using Content.Shared.Imperial.Medieval.Calendar;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class LastBellSiteComponent : Component
{
    [DataField] public bool Lowland;
}

[RegisterComponent]
public sealed partial class LastBellStationComponent : Component;

[RegisterComponent]
public sealed partial class LastBellGuideComponent : Component;

[RegisterComponent]
public sealed partial class LastBellThreatComponent : Component;

public sealed partial class LastBellsSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _clock = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly IChatManager _messages = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly GameTicker _ticker = default!;
    [Dependency] private readonly CalendarSystem _calendar = default!;

    internal sealed class Site(EntityCoordinates position, bool lowland, EntityUid? field)
    {
        public readonly EntityCoordinates Position = position;
        public readonly bool Lowland = lowland;
        public readonly EntityUid? Field = field;
        public bool Taken;
        public bool DisasterAnchor;
        public bool ProjectAnchor;
    }

    private sealed class Focus(Disaster kind, Site site, TimeSpan impact)
    {
        public readonly Disaster Kind = kind;
        public readonly Site Home = site;
        public Site Site = site;
        public readonly List<EntityUid> Stations = new();
        public readonly List<EntityUid> Signs = new();
        public readonly List<EntityUid> Pack = new();
        public readonly HashSet<int> Repaired = new();
        public readonly int[] Pattern = [0, 1, 2];
        public int Step;
        public TimeSpan Deadline;
        public TimeSpan Next = impact;
        public TimeSpan Until;
        public int Waves;
        public bool Warned;
        public bool Done;
        public bool Solved;
        public bool SeedFundUsed;
        public bool Delayed;
        public TimeSpan WardUntil;
        public readonly List<EntityUid> WardLights = new();
        public readonly Dictionary<EntityUid, string> Contributors = new();
        public TimeSpan LastHit;
        public bool Deep;
        public bool Diverted;
        public readonly HashSet<Devotion> Helpers = new();
    }

    private static readonly string[] Names =
    [
        "last-bells-night", "last-bells-blight", "last-bells-flood", "last-bells-ash",
        "last-bells-storm", "last-bells-quake", "last-bells-hunt", "last-bells-knell",
    ];

    private readonly HashSet<Disaster> _previous = new();
    private readonly HashSet<Disaster> _omens = new();
    private bool _omensAnnounced;
    private readonly List<Focus> _fronts = new();
    private readonly Dictionary<EntityUid, Focus> _stations = new();
    private readonly HashSet<EntityUid> _guided = new();
    private TimeSpan _tick;
    private bool _fallen;
    private int _population;
    private TimeSpan Now => _clock.CurTime;
    private static TimeSpan Seconds(int n) => TimeSpan.FromSeconds(n);
    private string Title(Disaster d) => Loc.GetString(Names[(int) d]);
    private string Hint(Disaster d) => Loc.GetString(Names[(int) d] + "-hint");
    private bool Present(EntityUid uid) => !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid);
    internal int FocusCount => _fronts.Count;
    internal int ActiveCount => _fronts.Count(f => !f.Done);
    internal int WaveCount => _fronts.Sum(f => f.Waves);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MagicBarrierFallenEvent>(OnFall);
        SubscribeLocalEvent<RoundEndTextAppendEvent>(OnSummary);
        SubscribeLocalEvent<LastBellThreatComponent, DamageChangedEvent>(OnThreatHit, before: [typeof(MobThresholdSystem)]);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => Clear());
        EntityManager.BeforeEntityFlush += Clear;
        InitializeEffects();
        InitializeStations();
        InitializeProjects();
        InitializeOaths();
        InitializeRoads();
        InitializeTaverns();
        InitializeStories();
        InitializeLegends();
    }

    public override void Shutdown()
    {
        EntityManager.BeforeEntityFlush -= Clear;
        base.Shutdown();
    }

    private void Credit(Focus focus, EntityUid player)
    {
        if (Present(player) && _players.TryGetSessionByEntity(player, out _))
        {
            focus.Contributors.TryAdd(player, FormattedMessage.EscapeText(MetaData(player).EntityName));
            if (CurrentVow(player) is { } p)
                focus.Helpers.Add(p.Vow);
        }
    }

    private void OnThreatHit(EntityUid uid, LastBellThreatComponent component, DamageChangedEvent args)
    {
        if (args.DamageIncreased && args.Origin is { } attacker &&
            _fronts.FirstOrDefault(f => !f.Done && f.Pack.Contains(uid)) is { } focus)
            Credit(focus, attacker);
    }

    private void OnSummary(RoundEndTextAppendEvent args)
    {
        ProjectSummary(args);
        OathSummary(args);
        LegendSummary(args);
        if (StoryCount > 0)
            args.AddLine(Loc.GetString("story-summary", ("count", StoryCount)));
        if (_fronts.Count == 0)
            return;
        args.AddLine(Loc.GetString("last-bells-summary", ("count", _fronts.Count(f => f.Solved)), ("total", _fronts.Count)));
        foreach (var focus in _fronts)
        {
            var result = focus.Solved ? "last-bells-saved" : focus.Done ? "last-bells-over" : "last-bells-unresolved";
            var names = focus.Contributors.Count == 0 ? Loc.GetString("last-bells-no-helpers") :
                string.Join(", ", focus.Contributors.Values);
            args.AddLine(Loc.GetString("last-bells-summary-line", ("title", Title(focus.Kind)),
                ("result", Loc.GetString(result)), ("helpers", names)));
        }
    }

    private void Clear()
    {
        if (_fallen)
        {
            _previous.Clear();
            _previous.UnionWith(_fronts.Select(f => f.Kind));
        }

        ResetRoads();
        ResetTaverns();
        ResetStories();
        ResetLegends();
        ResetProjects();
        ClearOaths();
        _omens.Clear();
        _omensAnnounced = false;
        _fronts.Clear();
        _stations.Clear();
        _guided.Clear();
        _affected.Clear();
        _fallen = false;
        _tick = default;
    }

    private IEnumerable<EntityUid> People() => _players.Sessions.Select(s => s.AttachedEntity)
        .OfType<EntityUid>().Where(u => Present(u) && HasComp<MobStateComponent>(u) && _mobs.IsAlive(u));

    private void Announce(string text) => _chat.DispatchGlobalAnnouncement(text, playSound: false,
        colorOverride: Color.Goldenrod, sender: Loc.GetString("last-bells-title"));

    private void PrepareOmens()
    {
        if (_fallen || _omens.Count > 0)
            return;
        var options = Enum.GetValues<Disaster>();
        var index = Math.Abs(_calendar.CurrentCycle % options.Length);
        _omens.Add(options[index]);
        _omens.Add(options[(index + _random.Next(1, options.Length)) % options.Length]);
    }

    public void Forecast()
    {
        if (_fallen || _omensAnnounced)
            return;
        PrepareOmens();
        _omensAnnounced = true;
        Announce(Loc.GetString("last-bells-omens", ("omens", string.Join(" ", _omens.Select(d =>
            Loc.GetString(Names[(int) d] + "-omen"))))));
    }

    private void OnFall(MagicBarrierFallenEvent ev)
    {
        if (_fallen || !Present(ev.Barrier))
            return;
        _fallen = true;
        _nextPublication = default;
        UpdateMemories();
        _surfaceBarrier = ev.Barrier;
        OpenEmergency(ev.Barrier);
        CheckElection();
        if (_projects.Count > 0)
            Announce(Loc.GetString("rescue-collapse", ("places", string.Join("\n", _projects.Select(Location)))));
        _tick = default;
        _population = People().Count();
        var random = new Random(_random.Next());
        var sites = FindSites(ev.Barrier, random);
        if (sites.Count < 2)
        {
            DispatchLenses();
            Log.Warning(Loc.GetString("last-bells-missing-sites"));
            return;
        }

        var invasion = _ticker.IsGameRuleActive<SkeletonInvasionRuleComponent>();
        var flood = sites.Any(s => s.Lowland);
        var blight = sites.Any(s => s.Field != null && (!flood || !s.Lowland || sites.Count(p => p.Lowland) > 1));
        var selected = DisasterPlan.Choose(random, sites.Count >= 3 ? _population : Math.Min(39, _population),
            flood, blight, invasion, _omens, _previous);
        var chosen = new Dictionary<Disaster, Site>();
        foreach (var kind in selected.OrderBy(d => d == Disaster.Blight ? 0 : d == Disaster.Flood ? 1 : 2))
        {
            var site = sites.First(s => !s.Taken && Fits(kind, s) &&
                (kind != Disaster.Blight || !selected.Contains(Disaster.Flood) || !s.Lowland ||
                 sites.Any(other => other != s && other.Lowland)));
            site.Taken = true;
            chosen[kind] = site;
        }

        foreach (var kind in selected)
            Start(kind, chosen[kind], random);
        if (_population is >= 20 and < 40)
        {
            foreach (var kind in selected)
            {
                if (sites.FirstOrDefault(s => !s.Taken && Fits(kind, s)) is { } site)
                    Start(kind, site, random);
            }
        }

        DispatchLenses();
        ev.Bulletin = Loc.GetString("last-bells-start", ("sites", string.Join("\n", _fronts.Select(Status))));
    }

    private static bool Fits(Disaster kind, Site site) => kind switch
    {
        Disaster.Flood => site.Lowland,
        Disaster.Blight => site.Field != null,
        _ => true,
    };

    internal void Start(Disaster kind, Site site, Random random)
    {
        site.Taken = true;
        var focus = new Focus(kind, site, Now + Seconds(45 + 30 * _fronts.Count));
        random.Shuffle(focus.Pattern);
        _fronts.Add(focus);
        PlaceStations(focus);
        Mark(focus, true);
        ApplySeedFund(focus);
    }

    public override void Update(float frameTime)
    {
        if (_tick > Now || _ticker.RunLevel != GameRunLevel.InRound)
            return;
        _tick = Now + Seconds(1);
        UpdateProjects();
        UpdateRoads();
        UpdateTaverns();
        UpdateLegends();
        UpdateStories();
        UpdateRoutes();
        TickOaths();
        var guide = _published || _projects.Count > 0 || ActiveCount != 0 || RoadBusiness || _books.Count != 0;
        if (!guide && _affected.Count == 0)
            return;
        var people = People().ToArray();
        if (guide)
        {
            foreach (var user in people)
                if (_guided.Add(user))
                    EnsureComp<LastBellGuideComponent>(user);
        }
        if (!_fallen || ActiveCount == 0 && _affected.Count == 0)
            return;
        _population = Math.Min(people.Length, _population);
        var effects = new Dictionary<EntityUid, Disaster>();
        foreach (var focus in _fronts)
        {
            if (focus.Done)
                continue;
            if (!Present(focus.Site.Position.EntityId))
            {
                Finish(focus, false);
                continue;
            }

            PlaceStations(focus);
            UpdateFocus(focus, people, effects);
        }
        DispatchLenses();
        ApplyEffects(effects);
    }

    private void UpdateFocus(Focus f, EntityUid[] people, Dictionary<EntityUid, Disaster> effects)
    {
        if (f.WardUntil != default && f.WardUntil <= Now)
            CloseWard(f);
        if (f.Until != default)
        {
            if (DisasterPlan.Combat(f.Kind) && f.Pack.Count != 0 && !f.Pack.Any(LivingThreat))
            {
                if (f.Kind == Disaster.Hunt || f.Waves == 3)
                {
                    Finish(f, true);
                    return;
                }
                f.Until = Now;
            }

            if (Now >= f.Until)
            {
                f.Until = default;
                CloseWard(f);
                ClearSigns(f);
                Recall(f);
                if (f.Site != f.Home && f.Waves < DisasterPlan.Waves(f.Kind))
                    MoveFront(f, f.Home);
                if (f.Waves >= DisasterPlan.Waves(f.Kind))
                {
                    Finish(f, false);
                    return;
                }
            }
            else
                Affect(f, people, effects);
        }

        if (f.Done || f.Waves >= DisasterPlan.Waves(f.Kind))
            return;

        if (f.Next - Now <= Seconds(20 + _earlyWarning) && !f.Warned)
        {
            f.Warned = true;
            Mark(f, true);
            Ring(f);
            Announce(Loc.GetString("last-bells-warning", ("status", Status(f)), ("hint", Hint(f.Kind))));
        }

        if (Now < f.Next)
            return;
        f.Warned = false;
        f.Deep = false;
        if (!Safe(f.Site.Position) || f.Kind == Disaster.Knell && _ticker.IsGameRuleActive<SkeletonInvasionRuleComponent>())
        {
            ClearSigns(f);
            f.Next = Now + Seconds(60);
            return;
        }
        if (DisasterPlan.Combat(f.Kind) && _decoys > 0 && !f.Diverted)
        {
            _decoys--;
            f.Diverted = true;
            f.Next = Now + Seconds(30);
            Announce(Loc.GetString("story-diverted", ("name", Title(f.Kind))));
            return;
        }
        f.Diverted = false;
        if (f.Waves == 0)
        {
            // A delayed tick or a blocked approach must not merge two initial impacts.
            foreach (var other in _fronts)
                if (other != f && !other.Done && other.Waves == 0 && other.Next < Now + Seconds(30))
                    other.Next = Now + Seconds(30);
        }
        f.Waves++;
        f.Delayed = false;
        f.Until = Now + Seconds(DisasterPlan.Duration(f.Kind));
        f.Next = Now + Seconds(DisasterPlan.Period(f.Kind));
        Mark(f, false);
        Ring(f);
        OpenWard(f);
        Strike(f);
        Affect(f, people, effects);
    }

    private void Ring(Focus f) => _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", f.Site.Position);

    private int Left(TimeSpan until) => Math.Max(0, (int) Math.Ceiling((until - Now).TotalSeconds));

    private string Status(Focus f)
    {
        var p = f.Site.Position;
        var clock = f.Until > Now && f.Kind != Disaster.Blight
            ? Loc.GetString("last-bells-active", ("seconds", Left(f.Until)))
            : Loc.GetString("last-bells-countdown", ("seconds", Left(f.Next)));
        return Loc.GetString("last-bells-status", ("title", Title(f.Kind)),
            ("x", (int) MathF.Floor(p.X)), ("y", (int) MathF.Floor(p.Y)), ("clock", clock));
    }
}
