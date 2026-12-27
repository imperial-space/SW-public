using System.Linq;
using System.Numerics;
using Content.Shared.Examine;
using Content.Server.GameTicking;
using Content.Shared.Imperial.Medieval.Artifacts;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.MedievalMeleeResource.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    internal enum LegendStage : byte { Trial, Ready, Personal, Installed, Spent }

    internal sealed class Legend(int page, EntityUid item, ArtifactLegendPrototype kind, Project site,
        string proto, string name, string sprite, List<string> abilities)
    {
        internal readonly int PageId = page;
        internal readonly ArtifactLegendPrototype Kind = kind;
        internal readonly string Proto = proto, Name = name, Sprite = sprite;
        internal readonly List<string> Abilities = abilities;
        internal readonly HashSet<string> Contributors = new();
        internal readonly StoryChallenge Challenge = new();
        internal EntityUid Item = item;
        internal EntityUid Seal;
        internal Project Site = site;
        internal LegendStage Stage;
        internal int Revision;
        internal bool Restored;
        internal float? Wear;
        internal string? Gift;
    }

    private readonly List<Legend> _legends = new();
    private readonly Dictionary<EntityUid, (NetUserId Owner, Legend Legend, MapId Map)> _legendGuides = new();
    internal IReadOnlyList<Legend> Legends => _legends;

    private void InitializeLegends()
    {
        SubscribeLocalEvent<LegendHobbledComponent, RefreshMovementSpeedModifiersEvent>((_, _, ev) => ev.ModifySpeed(0.5f));
        SubscribeLocalEvent<LegendBearerComponent, ExaminedEvent>(InspectLegend);
        SubscribeLocalEvent<LegendBearerComponent, GetVerbsEvent<AlternativeVerb>>(OnLegendVerb);
        SubscribeLocalEvent<MedievalLegendSealComponent, ExaminedEvent>(OnSealExamined);
    }

    private void ResetLegends()
    {
        _legends.Clear();
        _legendGuides.Clear();
        _powers.Clear();
    }

    private Legend? HeldLegend(EntityUid user)
    {
        if (_legends.Count == 0 || _hands.GetActiveItem(user) is not { } item)
            return null;
        return _legends.FirstOrDefault(l => l.Item == item && Present(item));
    }

    private string LegendTitle(Legend l) => Loc.GetString("legend-title-" + l.Kind.ID);
    private string LegendLine(Legend l) => Loc.GetString("legend-entry",
        ("title", LegendTitle(l)), ("item", FormattedMessage.EscapeText(l.Name)));

    private void InspectLegend(Entity<LegendBearerComponent> ent, ref ExaminedEvent ev)
    {
        if (_legends.FirstOrDefault(l => l.Item == ent.Owner) is not { } legend)
            return;
        ev.PushText(Loc.GetString("legend-examine", ("title", LegendTitle(legend)),
            ("hint", Loc.GetString("legend-clue-" + legend.Kind.ID)),
            ("place", Location(legend.Site)), ("state", Loc.GetString("legend-state-" + legend.Stage))));
    }

    private void OnSealExamined(Entity<MedievalLegendSealComponent> ent, ref ExaminedEvent ev)
    {
        if (_legends.FirstOrDefault(l => l.Seal == ent.Owner) is { } legend)
            ev.PushText(LegendLine(legend) + "\n" + legend.Gift);
    }

    private void OnLegendVerb(Entity<LegendBearerComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || HeldLegend(user)?.Item != ent.Owner)
            return;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("legend-read"),
            Act = () => ReadStories(user),
        });
    }

    internal Legend? BindLegend(EntityUid item, ArtifactLegendPrototype kind, Project p)
    {
        if (_legends.Count >= 3 || _legends.Any(l => l.Item == item || l.Kind.ID == kind.ID) ||
            !Available(p) || !TryComp<ArtifactComponent>(item, out var artifact) ||
            MetaData(item).EntityPrototype is not { } proto || artifact.CurrentSprite.Length == 0)
            return null;
        var legend = new Legend(-100 - _legends.Count, item, kind, p, proto.ID,
            MetaData(item).EntityName, artifact.CurrentSprite, artifact.Abilities.Keys.ToList());
        if (TryComp<MedievalMeleeResourceComponent>(item, out var wear))
            legend.Wear = wear.Resource;
        legend.Challenge.Roll(kind.Trial, new Random(_random.Next()));
        EnsureComp<LegendBearerComponent>(item);
        _legends.Add(legend);
        return legend;
    }

    private void UpdateLegends()
    {
        TickPowers();
        if (!_projects.Any(Available))
            return;
        if (_legends.Count < 3)
        {
            // Restrict selection to actual discoveries. A weapon in an unopened chest cannot take a slot.
            var found = new List<(EntityUid User, EntityUid Item)>();
            foreach (var u in People())
            {
                if (_hands.GetActiveItem(u) is { } item && HasComp<ArtifactComponent>(item) &&
                    _legends.All(l => l.Item != item))
                    found.Add((u, item));
            }
            foreach (var (user, item) in found.OrderBy(_ => _random.Next()))
            {
                if (_legends.Count == 3)
                    break;
                var kind = _prototypes.EnumeratePrototypes<ArtifactLegendPrototype>()
                    .Where(k => _legends.All(l => l.Kind.ID != k.ID)).OrderBy(_ => _random.Next()).FirstOrDefault();
                if (kind == null)
                    break;
                var routes = RoutesFrom(user);
                var site = _projects.Where(p => Available(p) && routes.To(p.Center.ToMap(EntityManager, _transform)) != null)
                    .OrderBy(p => _legends.Any(l => l.Site == p)).ThenBy(_ => _random.Next()).FirstOrDefault();
                if (site == null || BindLegend(item, kind, site) is not { } legend ||
                    !_players.TryGetSessionByEntity(user, out var session))
                    continue;
                _messages.DispatchServerMessage(session, Loc.GetString("legend-found", ("title", LegendTitle(legend))));
            }
        }
        foreach (var l in _legends)
        {
            if (TryComp<MedievalMeleeResourceComponent>(l.Item, out var wear))
                l.Wear = wear.Resource;
            if (!Available(l.Site) && l.Stage is LegendStage.Trial or LegendStage.Ready)
            {
                l.Site = _projects.First(Available);
                l.Revision++;
            }
            if (l.Stage == LegendStage.Trial && l.Kind.Trial == StoryTrial.Rush &&
                l.Challenge.Until != default && Now >= l.Challenge.Until)
            {
                l.Challenge.Roll(l.Kind.Trial, new Random(_random.Next()));
                l.Revision++;
            }
        }
        foreach (var (user, route) in _legendGuides.ToArray())
        {
            if (!CanReadStory(user) || HeldLegend(user) != route.Legend ||
                !_players.TryGetSessionByEntity(user, out var session) || session.UserId != route.Owner)
                StopRoute(user);
            else if (Transform(user).MapID != route.Map)
                GuideLegend(user, session, route.Legend);
        }
    }

    private int LegendPost(Legend l) => l.Stage == LegendStage.Trial ? l.Challenge.StationFor(l.Kind.Trial) : 1;

    private void GuideLegend(EntityUid user, ICommonSession session, Legend l)
    {
        StopRoute(user);
        var routes = RoutesFrom(user);
        var post = LegendPost(l);
        var path = routes.To(l.Site.At(post).ToMap(EntityManager, _transform));
        _legendGuides[user] = (session.UserId, l, routes.Origin.MapId);
        RaiseNetworkEvent(new FactionWaypointEvent(GetNetEntity(user), path?.Waypoint), session);
        _messages.DispatchServerMessage(session, Loc.GetString("story-route", ("name", LegendTitle(l)),
            ("place", Location(l.Site)), ("post", Post(post)), ("way", DirectionsTo(routes.Origin, path))));
    }

    private StoryPage LegendPage(EntityUid user, Legend l)
    {
        var actions = new List<StoryOption>();
        var title = LegendLine(l);
        var body = Loc.GetString("legend-clue-" + l.Kind.ID) + "\n" + Loc.GetString("legend-state-" + l.Stage);
        var hint = "";
        var revision = l.Revision * 32;
        var post = LegendPost(l);
        if (l.Stage is LegendStage.Trial or LegendStage.Ready)
        {
            body += "\n" + Loc.GetString("legend-place", ("district", Loc.GetString("road-title-" + l.Kind.District.Id)),
                ("place", Location(l.Site)), ("post", Post(post)));
            if (l.Stage == LegendStage.Trial)
            {
                hint = Loc.GetString("legend-task-" + l.Kind.ID) + "\n" + StoryInstructions(l.Kind.Trial, l.Challenge);
                if (Reach(user, l.Site.Boards[post]))
                    TrialActions(l.Kind.Trial, l.Challenge, post, false, actions);
            }
            else
            {
                var gift = EffectiveStoryGift(l.Site, l.Kind.Gift);
                revision += (int) gift;
                hint = Loc.GetString("legend-choice", ("power", Loc.GetString("legend-power-" + l.Kind.ID)),
                    ("gift", Loc.GetString("story-gift-" + gift)));
                if (Reach(user, l.Site.Boards[1]))
                {
                    actions.Add(StoryButton(StoryAction.Awaken));
                    actions.Add(StoryButton(StoryAction.Install));
                }
            }
            actions.Add(StoryButton(StoryAction.Guide));
        }
        else if (l.Stage == LegendStage.Personal)
        {
            hint = Loc.GetString("legend-power-" + l.Kind.ID);
            actions.Add(StoryButton(StoryAction.Invoke));
        }
        else
            hint = l.Gift ?? "";
        return new StoryPage(l.PageId, revision, title, body, hint, actions);
    }

    internal bool ActOnLegend(Legend l, EntityUid user, ICommonSession session, StoryAction action)
    {
        if (session.AttachedEntity != user || !CanReadStory(user) || HeldLegend(user) != l)
            return false;
        if (action == StoryAction.Guide && l.Stage is LegendStage.Trial or LegendStage.Ready)
        {
            if (CanGuide(user))
                GuideLegend(user, session, l);
            return false;
        }

        if (l.Stage == LegendStage.Personal && action == StoryAction.Invoke)
        {
            if (!UseLegendPower(l, user, session))
            {
                _popup.PopupEntity(Loc.GetString("legend-unavailable"), user, user);
                return false;
            }
            l.Gift = Loc.GetString("legend-power-" + l.Kind.ID);
            l.Stage = LegendStage.Spent;
        }
        else
        {
            var post = LegendPost(l);
            if (!Available(l.Site) || !Reach(user, l.Site.Boards[post]))
                return false;
            if (l.Stage == LegendStage.Trial)
            {
                var old = post;
                switch (l.Challenge.Press(l.Kind.Trial, post, action, Now))
                {
                    case StoryResult.Invalid:
                        return false;
                    case StoryResult.Retry:
                        l.Challenge.Roll(l.Kind.Trial, new Random(_random.Next()));
                        _popup.PopupEntity(Loc.GetString("story-retry", ("name", LegendTitle(l))), user, user);
                        break;
                    case StoryResult.Complete:
                        l.Stage = LegendStage.Ready;
                        break;
                }
                if (old != LegendPost(l))
                    GuideLegend(user, session, l);
            }
            else if (l.Stage == LegendStage.Ready && action is StoryAction.Awaken or StoryAction.Install)
            {
                if (action == StoryAction.Install)
                {
                    l.Stage = LegendStage.Installed;
                    l.Gift = ApplyStoryEffect(l.Site, l.Kind.District.Id, user, l.Kind.Gift, 1);
                    var at = l.Site.Center.Offset(Vector2.UnitY * 2);
                    if (!Open(at))
                        at = l.Site.Center.Offset(Vector2.UnitY);
                    l.Seal = Spawn("MedievalLegendSeal", at);
                    _messages.DispatchServerMessage(session, l.Gift);
                }
                else
                    l.Stage = LegendStage.Personal;
                if (_legendGuides.ContainsKey(user))
                    StopRoute(user);
            }
            else
                return false;
        }
        l.Contributors.Add(FormattedMessage.EscapeText(MetaData(user).EntityName));
        l.Revision++;
        _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", user);
        return true;
    }

    internal bool RestoreLegend(string id)
    {
        var l = _legends.FirstOrDefault(e => e.Kind.ID == id);
        if (l == null || l.Restored || !TerminatingOrDeleted(l.Item) || !Available(l.Site) ||
            !_prototypes.HasIndex<EntityPrototype>(l.Proto) ||
            l.Abilities.Any(a => !_prototypes.HasIndex<EntityPrototype>(a)))
            return false;
        var item = EntityManager.CreateEntityUninitialized(l.Proto, l.Site.At(1));
        var artifact = Comp<ArtifactComponent>(item);
        artifact.StartAbilities = new List<string>(l.Abilities);
        artifact.AmountToRandomize = 0;
        artifact.CurrentSprite = l.Sprite;
        EntityManager.InitializeAndStartEntity(item);
        EntityManager.System<MetaDataSystem>().SetEntityName(item, l.Name);
        if (l.Wear is { } amount && TryComp<MedievalMeleeResourceComponent>(item, out var wear))
        {
            wear.Resource = amount;
            Dirty(item, wear);
        }
        EnsureComp<LegendBearerComponent>(item);
        l.Restored = true;
        l.Item = item;
        l.Revision++;
        return true;
    }

    private void LegendSummary(RoundEndTextAppendEvent args)
    {
        foreach (var l in _legends.Where(l => l.Contributors.Count > 0))
            args.AddLine(Loc.GetString("legend-summary", ("name", LegendLine(l)),
                ("people", string.Join(", ", l.Contributors)),
                ("outcome", Loc.GetString("legend-state-" + l.Stage) + " " + l.Gift)));
    }
}

[RegisterComponent]
public sealed partial class LegendBearerComponent : Component;

[RegisterComponent]
public sealed partial class MedievalLegendSealComponent : Component;
