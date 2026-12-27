using System.Linq;
using System.Numerics;
using Content.Shared.Examine;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class StoryClueComponent : Component
{
    internal PersonalStory? Story;
    internal int Index;
}

public sealed partial class LastBellsSystem
{
    private void InitializeStoryScenes()
    {
        SubscribeLocalEvent<StoryClueComponent, ExaminedEvent>(ExamineClue);
        SubscribeLocalEvent<StoryClueComponent, ActivateInWorldEvent>(OpenClue);
        SubscribeLocalEvent<StoryClueComponent, InteractUsingEvent>(UseClue);
    }

    private static bool ThreeClues(StoryTrial trial) => trial is StoryTrial.Trace or StoryTrial.Rush
        or StoryTrial.Compare or StoryTrial.Witness;

    private string FieldSide(int index) => Loc.GetString("story-field-side-" + index);

    private string ClueLabel(PersonalStory s, int index)
    {
        var name = Loc.GetString("ent-" + s.Kind.Clues[s.Stage].Id);
        return ThreeClues(s.Trial)
            ? Loc.GetString("story-field-label", ("side", FieldSide(index)), ("item", name))
            : name;
    }

    private string StoryNotes(PersonalStory s) => string.Join("\n", Enumerable.Range(s.EntryStage, s.Stage - s.EntryStage)
        .Select(i => Loc.GetString($"story-note-{s.Kind.ID}-{i}")));

    private void ExamineClue(Entity<StoryClueComponent> entity, ref ExaminedEvent args)
    {
        if (entity.Comp.Story is not { } s || Account(args.Examiner) is not { } id ||
            _stories.GetValueOrDefault(id)?.Active != s || s.Scene?[entity.Comp.Index] != entity.Owner)
        {
            args.PushText(Loc.GetString("story-field-other"));
            return;
        }

        args.PushText(Loc.GetString("story-field-examine", ("title", StoryName(s.Kind)),
            ("item", ClueLabel(s, entity.Comp.Index)), ("goal", StoryStep(s))));
    }

    private void OpenClue(Entity<StoryClueComponent> entity, ref ActivateInWorldEvent args)
    {
        if (!args.Handled)
            args.Handled = VisitClue(entity, args.User);
    }

    private void UseClue(Entity<StoryClueComponent> entity, ref InteractUsingEvent args)
    {
        if (!args.Handled && _hands.GetActiveItem(args.User) == args.Used)
            args.Handled = VisitClue(entity, args.User);
    }

    private bool VisitClue(Entity<StoryClueComponent> entity, EntityUid user)
    {
        var index = entity.Comp.Index;
        if (!Reach(user, entity.Owner) || !_players.TryGetSessionByEntity(user, out var session))
            return false;
        var id = session.UserId;
        if (entity.Comp.Story is not { } s || s.Scene?[index] != entity.Owner || !CanActInStory(s, user, id))
        {
            _popup.PopupEntity(Loc.GetString("story-field-other"), user, user);
            return true;
        }

        if (_storyClicks.GetValueOrDefault(id) > Now)
            return true;
        _storyClicks[id] = Now + TimeSpan.FromMilliseconds(180);
        var stage = s.Stage;
        if (s.Trial == StoryTrial.Witness && index != 1 && s.Companion != null)
            ActInStory(s, user, id, StoryAction.Assist);
        else if (index == StoryStation(s) && (s.Trial is StoryTrial.Trace or StoryTrial.Rush
                 or StoryTrial.Unarmed or StoryTrial.Work or StoryTrial.Witness ||
                 s.Trial == StoryTrial.Compare && s.Challenge.Seen != 7))
            ActInStory(s, user, id, StoryAction.Act);
        else if (index != StoryStation(s))
        {
            _popup.PopupEntity(Loc.GetString("story-field-wrong", ("item", ClueLabel(s, StoryStation(s)))), user, user);
            return true;
        }
        else
        {
            ReadStories(user);
            return true;
        }

        // Do not reopen a closed window on top of a runner's next target.
        if (stage != s.Stage)
            _popup.PopupEntity(Loc.GetString($"story-note-{s.Kind.ID}-{stage}"), user, user);
        else if (s.Trial is (StoryTrial.Trace or StoryTrial.Rush or StoryTrial.Compare) && s.Scene != null &&
                 index != StoryStation(s))
            _popup.PopupEntity(Loc.GetString("story-field-next", ("item", ClueLabel(s, StoryStation(s)))), user, user);
        if (_storyWindows.GetValueOrDefault(user) == id)
            SendStories(user, session);
        return true;
    }

    // Only search walkable cells connected to this public project. Never pick an arbitrary point
    // on the grid, move existing props or open a route through a locked door.
    private EntityCoordinates[]? FindClueSite(Project p, bool three)
    {
        var start = p.Center;
        if (!TryComp<MapGridComponent>(start.EntityId, out var grid) || !Open(start))
            return null;

        var occupied = new List<Vector2>();
        foreach (var active in _startedStories.Values)
        {
            if (active.Scene == null)
                continue;
            foreach (var uid in active.Scene)
                if (Present(uid) && Transform(uid).GridUid == start.EntityId)
                    occupied.Add(_transform.ToCoordinates(start.EntityId, _transform.GetMapCoordinates(uid)).Position);
        }

        var checkedTiles = new Dictionary<Vector2, bool>();
        bool Walkable(Vector2 offset)
        {
            if (!checkedTiles.TryGetValue(offset, out var ok))
                checkedTiles.Add(offset, ok = Open(start.Offset(offset)));
            return ok;
        }

        bool Free(Vector2 offset)
        {
            var point = start.Offset(offset);
            return !occupied.Any(other => Vector2.DistanceSquared(point.Position, other) < 9) &&
                !_projects.Any(project => project.Center.EntityId == start.EntityId &&
                    Vector2.DistanceSquared(project.Center.Position, point.Position) < 36) &&
                !_mapSystem.GetAnchoredEntities((start.EntityId, grid), point).Any();
        }

        // A short dogleg is fine, but the left and right targets must stay unambiguous and
        // close enough to run the full timed sequence. Check every intervening tile.
        Vector2? Side(Vector2 middle, int sign)
        {
            var dy = _random.Next(2) == 0 ? 1 : -1;
            var east = Vector2.UnitX * sign;
            foreach (var rise in new[] { 0, dy, -dy, dy * 2, -dy * 2 })
            {
                var goal = middle + east * 4 + Vector2.UnitY * rise;
                if (!Walkable(goal) || !Free(goal))
                    continue;

                for (var turn = 0; turn <= (rise == 0 ? 0 : 4); turn++)
                {
                    var path = middle;
                    var clear = true;
                    for (var x = 0; x <= 4 && clear; x++)
                    {
                        if (x != 0)
                            clear = Walkable(path += east);
                        if (x != turn)
                            continue;
                        for (var y = 0; y < Math.Abs(rise) && clear; y++)
                            clear = Walkable(path += Vector2.UnitY * Math.Sign(rise));
                    }
                    if (clear)
                        return goal;
                }
            }
            return null;
        }

        var queue = new Queue<(Vector2 Offset, int Steps)>();
        var seen = new HashSet<Vector2> { Vector2.Zero };
        queue.Enqueue((Vector2.Zero, 0));
        var options = new List<Vector2>();
        while (queue.TryDequeue(out var current))
        {
            if (current.Offset.LengthSquared() >= 64)
                options.Add(current.Offset);
            if (current.Steps >= 16)
                continue;
            foreach (var dir in Directions)
            {
                var next = current.Offset + dir;
                if (seen.Add(next) && Walkable(next))
                    queue.Enqueue((next, current.Steps + 1));
            }
        }

        for (var i = options.Count - 1; i >= 0; i--)
        {
            var n = _random.Next(i + 1);
            var point = options[n];
            options[n] = options[i];
            if (!Free(point))
                continue;
            if (!three)
                return [default, start.Offset(point), default];
            if (Side(point, -1) is { } west && Side(point, 1) is { } east)
                return [start.Offset(west), start.Offset(point), start.Offset(east)];
        }
        return null;
    }

    private void ClearScene(PersonalStory s)
    {
        if (s.Scene == null)
            return;
        foreach (var uid in s.Scene)
        {
            if (!Present(uid))
                continue;
            if (TryComp<StoryClueComponent>(uid, out var clue))
                clue.Story = null;
            QueueDel(uid);
        }
        s.Scene = null;
    }

    private void SetScene(PersonalStory s)
    {
        ClearScene(s);
        s.Dormant = false;
        s.AwaySince = null;
        if (s.Ending || s.Paused || s.AtBoards || !Available(s.Project))
            return;

        var three = ThreeClues(s.Trial);
        if (FindClueSite(s.Project, three) is not { } points)
        {
            s.AtBoards = true;
            return;
        }
        s.Scene = new EntityUid[3];
        for (var i = 0; i < 3; i++)
        {
            if (!three && i != 1)
                continue;
            var uid = Spawn(s.Kind.Clues[s.Stage], points[i]);
            var clue = Comp<StoryClueComponent>(uid);
            clue.Story = s;
            clue.Index = i;
            s.Scene[i] = uid;
        }
    }

    private void MoveToBoards(PersonalStory s)
    {
        ClearScene(s);
        s.AtBoards = true;
        s.Dormant = false;
        s.Revision++;
        TellStory(s, Loc.GetString("story-field-backup"));
        GuideParty(s);
    }

    private void MaintainScene(PersonalStory s)
    {
        if (s.Ending || s.AtBoards || !Available(s.Project))
            return;

        if (!IsWorkerHere(s.Owner) && (s.Companion is not { } helper || !IsWorkerHere(helper)))
        {
            s.AwaySince ??= Now;
            if (!s.Dormant && Now >= s.AwaySince + Seconds(120))
            {
                ClearScene(s);
                s.Dormant = true;
                s.Revision++;
            }
            return;
        }
        s.AwaySince = null;
        if (s.Dormant)
        {
            SetScene(s);
            s.Revision++;
            GuideParty(s);
        }
        if (s.Scene != null && s.Scene.Any(u => u.IsValid() && (!Present(u) || !HasComp<StoryClueComponent>(u) ||
                !Transform(u).Anchored || !Open(Transform(u).Coordinates))))
            MoveToBoards(s);
    }
}
