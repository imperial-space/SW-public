using System.Linq;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Verbs;
using Content.Shared.Examine;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class StoryEvidenceComponent : Component;

public sealed partial class LastBellsSystem
{
    private readonly Dictionary<NetUserId, StoryReader> _stories = new();
    private readonly Dictionary<string, PersonalStory> _startedStories = new();
    private readonly HashSet<string> _endedStories = new();
    private readonly Dictionary<EntityUid, NetUserId> _storyWindows = new();
    private readonly Dictionary<NetUserId, TimeSpan> _storyClicks = new();
    private readonly Dictionary<EntityUid, StoryRoute> _storyGuides = new();
    private sealed record StoryRoute(NetUserId Owner, PersonalStory Story, Project Project, int Station, MapId Map);
    private int _storySerial;
    internal int StoryCount => _endedStories.Count;

    private void InitializeStories()
    {
        InitializeStoryScenes();
        InitializeMemories();
        SubscribeNetworkEvent<StoryCommand>(OnStoryCommand);
        SubscribeLocalEvent<StoryEvidenceComponent, ExaminedEvent>(InspectEvidence);
        SubscribeLocalEvent<RescueBoardComponent, GetVerbsEvent<AlternativeVerb>>(OnStoryBoard);
    }

    private void InspectEvidence(Entity<StoryEvidenceComponent> item, ref ExaminedEvent ev)
    {
        if (Account(ev.Examiner) is { } id && _stories.GetValueOrDefault(id)?.Active is { } s &&
            s.Evidence == item.Owner)
            ev.PushText(StoryName(s.Kind) + " · " + Location(s.Project) + "\n" + StoryNotes(s));
    }

    private void ResetStories()
    {
        ResetMemories();
        foreach (var s in _startedStories.Values)
            ClearScene(s);
        _startedStories.Clear();
        _endedStories.Clear();
        _storyWindows.Clear();
        _storyGuides.Clear();
        _stories.Clear();
        _storyClicks.Clear();
        ResetStoryEffects();
    }

    private bool CanReadStory(EntityUid user) => Living(user) && _mobs.IsAlive(user) &&
        !HasComp<EvacuatedPassengerComponent>(user) && _projects.Any(Available);

    private void OnStoryBoard(Entity<RescueBoardComponent> entity, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (args.CanAccess && args.CanInteract && _boards.TryGetValue(entity.Owner, out var slot) &&
            slot.Station < CityWest && entity.Owner == slot.Project.Boards[slot.Station])
            AddStoryVerb(args.User, ref args);
    }

    private void AddStoryVerb(EntityUid user, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (CanReadStory(user))
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("story-journal"),
                Act = () => ReadStories(user),
            });
    }

    internal StoryReader Reader(NetUserId id)
    {
        if (!_stories.TryGetValue(id, out var r))
            _stories.Add(id, r = new StoryReader { JoinedAt = (int) _ticker.RoundDuration().TotalSeconds });
        return r;
    }

    private bool Unclaimed(PersonalStoryPrototype p) => !_startedStories.ContainsKey(p.ID) &&
        !_endedStories.Contains(p.ID) && p.Trials.Count == 3 && p.Clues.Count == 3 && p.West != p.East;

    internal void StoryOffers(StoryReader r, EntityUid user)
    {
        if (r.Active != null || r.Closed)
            return;
        r.Offers.RemoveAll(o => !Available(o.Start) || !Unclaimed(o.Kind));
        if (r.Offers.Count == 3)
            return;
        var routes = RoutesFrom(user);
        var places = _projects.Where(Available).Select(p => (Project: p,
                Path: routes.To(p.Center.ToMap(EntityManager, _transform))))
            .Where(x => x.Path != null).OrderBy(x => x.Path!.Value.Cost).Select(x => x.Project).ToList();
        if (places.Count == 0)
            return;

        var pool = _prototypes.EnumeratePrototypes<PersonalStoryPrototype>()
            .Where(p => Unclaimed(p) && p.Calling != r.FirstCalling && !r.Seen.Contains(p.ID))
            .OrderByDescending(p => OpenRoads.Any(b => b.Kind.ID == p.District.Id))
            .ThenBy(_ => _random.Next()).ToList();
        while (r.Offers.Count < 3)
        {
            var next = pool.Where(p => r.Offers.All(o => o.Kind.ID != p.ID))
                .OrderBy(p => r.Offers.Any(o => o.Kind.Calling == p.Calling))
                .ThenBy(p => r.Offers.Any(o => o.Kind.District == p.District))
                .FirstOrDefault();
            if (next == null)
                break;
            var start = places.FirstOrDefault(p => r.Offers.All(o => o.Start != p)) ?? places[0];
            r.Offers.Add(new StoryLead(++_storySerial, next, start));
            r.Seen.Add(next.ID);
        }
    }

    internal int EntryStage(StoryReader r) => _fallen ? 2 : r.JoinedAt >= 3600 ? 1 : 0;

    internal bool AdoptStory(EntityUid user, NetUserId id, StoryLead lead)
    {
        var r = Reader(id);
        if (!CanReadStory(user) || r.Active != null || r.Closed || !r.Offers.Contains(lead) ||
            !Unclaimed(lead.Kind) || !Available(lead.Start) || lead.Kind.Calling == r.FirstCalling)
            return false;
        var routes = RoutesFrom(user);
        var places = _projects.Where(p => Available(p) &&
            routes.To(p.Center.ToMap(EntityManager, _transform)) != null).OrderBy(p => p != lead.Start).ToArray();
        if (!places.Contains(lead.Start))
            return false;

        var stage = EntryStage(r);
        var path = Enumerable.Range(0, 4).Select(i => places[Math.Max(0, i - stage) % places.Length]).ToArray();
        var story = new PersonalStory(lead, id, path, stage);
        _startedStories.Add(lead.Kind.ID, story);
        r.Offers.Clear();
        r.Active = story;
        RollStory(story);
        SetScene(story);
        GuideParty(story);
        return true;
    }

    private void RollStory(PersonalStory s)
    {
        s.Challenge.Roll(s.Trial, new Random(_random.Next()));
        s.Revision++;
    }

    private void LeaveStory(PersonalStory s, NetUserId id)
    {
        if (id == s.Owner || s.Companion != id)
            return;
        Reader(id).Active = null;
        s.Companion = null;
        s.Contributed = s.Handover = false;
        s.Challenge.Witness = null;
        s.Revision++;
        ClearStoryGuides(s, id);
        if (!s.Ending && s.Trial == StoryTrial.Witness)
            GuideParty(s);
    }

    private void RedrawStories(NetUserId id)
    {
        var r = Reader(id);
        if (r.Redrawn || r.Closed)
            return;
        if (r.Active is { } s)
        {
            if (s.Owner != id || s.Ending || s.Companion != null)
                return;
            ClearScene(s);
            _startedStories.Remove(s.Kind.ID);
            ClearStoryGuides(s);
            r.Active = null;
        }
        r.Offers.Clear();
        r.Redrawn = true;
    }

    private void ClearStoryGuides(PersonalStory s, NetUserId? who = null)
    {
        foreach (var (uid, route) in _storyGuides.ToArray())
            if (route.Story == s && (who == null || route.Owner == who))
                StopRoute(uid);
    }

    private int StoryStation(PersonalStory s) => s.Ending ? 1 : s.Challenge.StationFor(s.Trial);

    private int MemberStation(PersonalStory s, NetUserId id)
    {
        if (s.Ending || s.Trial != StoryTrial.Witness || s.Companion is not { } partner ||
            !IsWorkerHere(id == s.Owner ? partner : s.Owner))
            return StoryStation(s);
        if (s.Challenge.Witness is { } first && s.Challenge.Until > Now)
            return first == id ? s.Challenge.Start : 2 - s.Challenge.Start;
        return s.Owner == id ? 0 : 2;
    }

    private void GuideParty(PersonalStory s)
    {
        foreach (var id in new[] { s.Owner, s.Companion })
            if (id is { } member && _players.TryGetSessionById(member, out var session) &&
                session.AttachedEntity is { } actor && CanReadStory(actor))
                GuideStory(actor, session, s, MemberStation(s, member));
    }

    private void GuideStory(EntityUid user, ICommonSession session, PersonalStory s, int post)
    {
        if (s.Paused || !Available(s.Project) || _memoryVisits.ContainsKey(user))
            return;
        // The middle post is a replacement source. A party carrying the original
        // chooses a destination in the journal instead of walking back for a copy.
        if (s.Ending && post == 1 && (!MayConclude(s, session.UserId) ||
            Present(s.Evidence) && _hands.IsHolding(user, s.Evidence)))
        {
            ClearStoryGuides(s, session.UserId);
            return;
        }
        StopRoute(user);
        var routes = RoutesFrom(user);
        var clue = s.Scene?[post] ?? EntityUid.Invalid;
        var point = Present(clue) ? _transform.GetMapCoordinates(clue) :
            s.Project.At(post).ToMap(EntityManager, _transform);
        var path = routes.To(point);
        _storyGuides[user] = new StoryRoute(session.UserId, s, s.Project, post, routes.Origin.MapId);
        RaiseNetworkEvent(new FactionWaypointEvent(GetNetEntity(user), path?.Waypoint), session);
        _messages.DispatchServerMessage(session, Loc.GetString("story-route", ("name", StoryName(s.Kind)),
            ("place", Location(s.Project)), ("post", Present(clue) ? ClueLabel(s, post) : Post(post)), ("way", DirectionsTo(routes.Origin, path))));
    }

    private void UpdateStories()
    {
        UpdateMemories();
        if (_projects.Count == 0)
            return;
        foreach (var user in People())
        {
            if (!_players.TryGetSessionByEntity(user, out var session) || !CanReadStory(user))
                continue;
            var reader = Reader(session.UserId);
            if (reader.Notified)
                continue;
            reader.Notified = true;
            _messages.DispatchServerMessage(session, Loc.GetString("story-intro"));
        }
        foreach (var story in _startedStories.Values)
        {
            if (story.Companion != null && !IsWorkerHere(story.Owner))
                story.MissingSince ??= Now;
            else
                story.MissingSince = null;

            if (story.Paused)
                continue;
            if (!Available(story.Project) && _projects.FirstOrDefault(Available) is { } fallback)
            {
                story.Route[story.Stage] = fallback;
                SetScene(story);
                story.Revision++;
                GuideParty(story);
            }
            MaintainScene(story);
            if (!story.Ending && story.Trial == StoryTrial.Rush && story.Challenge.Until != default &&
                Now >= story.Challenge.Until)
                RetryStory(story);
        }
        foreach (var (user, route) in _storyGuides.ToArray())
        {
            if (!CanReadStory(user) || !_players.TryGetSessionByEntity(user, out var session) ||
                session.UserId != route.Owner || Reader(route.Owner).Active != route.Story || route.Story.Paused ||
                !Available(route.Story.Project))
                StopRoute(user);
            else if (Transform(user).MapID != route.Map || route.Project != route.Story.Project)
                GuideStory(user, session, route.Story, route.Station);
        }
        foreach (var (user, id) in _storyWindows.ToArray())
        {
            if (!_players.TryGetSessionByEntity(user, out var session) || id != session.UserId)
                _storyWindows.Remove(user);
            else if (!CanReadStory(user))
            {
                _storyWindows.Remove(user);
                RaiseNetworkEvent(new StoryJournal(GetNetEntity(user), "", [], false), session);
            }
            else
                SendStories(user, session);
        }
    }
}
