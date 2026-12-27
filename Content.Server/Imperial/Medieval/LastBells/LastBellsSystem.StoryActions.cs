using System.Linq;
using Content.Shared.DoAfter;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private bool CanActInStory(PersonalStory s, EntityUid user, NetUserId id) =>
        _startedStories.GetValueOrDefault(s.Kind.ID) == s && !s.Paused && !s.Dormant && Available(s.Project) &&
        (_stories.GetValueOrDefault(id)?.Active == s) && (s.Owner == id || s.Companion == id) &&
        CanReadStory(user) && _players.TryGetSessionByEntity(user, out var session) && session.UserId == id;

    private int NearbyStoryPost(PersonalStory s, EntityUid user)
    {
        for (var i = 0; i < 3; i++)
            if (Reach(user, s.Target(i)))
                return i;
        return -1;
    }

    private void TellStory(PersonalStory s, string line)
    {
        foreach (var member in new[] { s.Owner, s.Companion })
            if (member is { } id && _players.TryGetSessionById(id, out var session))
                _messages.DispatchServerMessage(session, line);
    }

    internal void ActInStory(PersonalStory s, EntityUid user, NetUserId id, StoryAction action)
    {
        if (!CanActInStory(s, user, id) || s.Ending)
            return;
        var post = NearbyStoryPost(s, user);
        if (post < 0)
            return;
        if (s.Trial is StoryTrial.Work or StoryTrial.Unarmed or StoryTrial.Witness)
        {
            if (post == 1 && action == StoryAction.Act)
            {
                if (s.Trial == StoryTrial.Unarmed && _hands.EnumerateHeld(user).Any())
                {
                    _popup.PopupEntity(Loc.GetString("story-free-hands"), user, user);
                    return;
                }
                WorkStory(s, user, id);
            }
            else if (s.Trial == StoryTrial.Witness && post != 1 && action == StoryAction.Assist && s.Companion != null)
            {
                var p = s.Challenge;
                if (p.Witness is { } other && other != id && p.Until > Now && p.Start != post &&
                    _players.TryGetSessionById(other, out var session) && session.AttachedEntity is { } body &&
                    CanActInStory(s, body, other) && Reach(body, s.Target(p.Start)))
                {
                    s.Contributed = true;
                    AdvanceStory(s, id);
                    return;
                }
                p.Witness = id;
                p.Start = post;
                p.Until = Now + Seconds(12);
                s.Revision++;
                GuideParty(s);
                TellStory(s, s.Scene == null ? Loc.GetString("story-witness", ("post", Post(2 - post))) :
                    Loc.GetString("story-field-assist", ("item", ClueLabel(s, 2 - post))));
            }
            return;
        }
        switch (s.Challenge.Press(s.Trial, post, action, Now))
        {
            case StoryResult.Changed:
                s.Revision++;
                s.Contributed |= s.Companion == id;
                if (s.Trial is StoryTrial.Trace or StoryTrial.Rush or StoryTrial.Compare)
                    GuideParty(s);
                _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", user);
                break;
            case StoryResult.Retry:
                RetryStory(s);
                break;
            case StoryResult.Complete:
                AdvanceStory(s, id);
                break;
        }
    }

    private async void WorkStory(PersonalStory s, EntityUid user, NetUserId id)
    {
        var board = s.Target(1);
        var revision = s.Revision;
        var work = new DoAfterArgs(EntityManager, user, s.Trial == StoryTrial.Witness ? 15 : 8,
            new AwaitedDoAfterEvent(), null, board)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };
        if (await _doAfter.WaitDoAfter(work) != DoAfterStatus.Finished || revision != s.Revision ||
            !CanActInStory(s, user, id) || !Reach(user, board) || board != s.Target(1) ||
            s.Trial == StoryTrial.Unarmed && _hands.EnumerateHeld(user).Any())
            return;
        AdvanceStory(s, id);
    }

    private void RetryStory(PersonalStory s)
    {
        RollStory(s);
        TellStory(s, Loc.GetString("story-retry", ("name", StoryName(s.Kind))));
        GuideParty(s);
    }

    private void AdvanceStory(PersonalStory s, NetUserId actor)
    {
        s.Contributed |= s.Companion == actor;
        var source = s.Scene ?? s.Project.Boards;
        var note = Loc.GetString($"story-note-{s.Kind.ID}-{s.Stage}");
        EntityUid? recipient = null;
        if (s.Stage == 2 && _players.TryGetSessionById(s.Owner, out var owner) &&
            owner.AttachedEntity is { } body && CanActInStory(s, body, s.Owner) &&
            source.Any(uid => Present(uid) && Reach(body, uid)))
            recipient = body;
        s.Stage++;
        s.Revision++;
        if (!Available(s.Project) && _projects.FirstOrDefault(Available) is { } replacement)
            s.Route[s.Stage] = replacement;
        s.AtBoards = false;
        SetScene(s);
        if (!s.Ending)
            RollStory(s);
        else if (recipient is { } user)
            IssueEvidence(s, user);

        TellStory(s, Loc.GetString(s.Ending ? "story-ready" : "story-advanced", ("name", StoryName(s.Kind)),
            ("n", s.Ending ? s.Stage - s.EntryStage : s.Stage)) + " " + note);
        GuideParty(s);
    }

    private void IssueEvidence(PersonalStory s, EntityUid user)
    {
        if (Present(s.Evidence))
            QueueDel(s.Evidence);
        s.Evidence = Spawn("MedievalStoryEvidence", Transform(user).Coordinates);
        _hands.PickupOrDrop(user, s.Evidence);
        s.RecoverAfter = Now + Seconds(30);
        s.Revision++;
    }

    private bool MayConclude(PersonalStory s, NetUserId id) => s.HasChoice(id, Now) &&
        (s.Owner == id || !IsWorkerHere(s.Owner));

    internal bool RecoverEvidence(PersonalStory s, EntityUid user, NetUserId id)
    {
        if (!s.Ending || !CanActInStory(s, user, id) || !MayConclude(s, id) ||
            !Reach(user, s.Project.Boards[1]) || Present(s.Evidence) &&
            (s.RecoverAfter > Now || _hands.IsHolding(user, s.Evidence)))
            return false;
        IssueEvidence(s, user);
        if (_hands.IsHolding(user, s.Evidence))
            ClearStoryGuides(s, id);
        return true;
    }

    private bool CanDeliverStory(PersonalStory s, EntityUid user, NetUserId id, int post) =>
        s.Ending && post is 0 or 2 && CanActInStory(s, user, id) && MayConclude(s, id) &&
        Present(s.Evidence) && _hands.IsHolding(user, s.Evidence) && Reach(user, s.Project.Boards[post]);

    internal bool DeliverStory(PersonalStory s, EntityUid user, NetUserId id, int post)
    {
        if (!CanDeliverStory(s, user, id, post) || !_endedStories.Add(s.Kind.ID))
            return false;
        _startedStories.Remove(s.Kind.ID);
        QueueDel(s.Evidence);
        ClearStoryGuides(s);
        var effect = post == 0 ? s.Kind.West : s.Kind.East;
        var result = StoryEnding(s.Kind, post) + " " + ApplyStoryEffect(s.Project, s.Kind.District.Id, user, effect, post)
            + HonourPromise(s, post);
        var line = Loc.GetString("story-epilogue", ("name", StoryName(s.Kind)), ("result", result));
        var owner = Reader(s.Owner);
        owner.Completed++;
        owner.FirstCalling ??= s.Kind.Calling;
        owner.Active = null;
        owner.Remember(line + "\n" + StoryNotes(s));
        if (_players.TryGetSessionById(s.Owner, out var session))
            _messages.DispatchServerMessage(session, line);

        if (s.Companion is { } other)
        {
            var helper = Reader(other);
            helper.Active = null;
            var note = Loc.GetString(s.Contributed || id == other ? "story-assisted" : "story-witnessed",
                ("name", StoryName(s.Kind)), ("result", result));
            helper.Remember(note + "\n" + StoryNotes(s));
            if (_players.TryGetSessionById(other, out var partner))
                _messages.DispatchServerMessage(partner, note);
        }
        _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", user);
        return true;
    }
}
