using System.Linq;
using Content.Shared.Examine;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private void InitializeMemories()
    {
        SubscribeLocalEvent<StoryMemoryFixtureComponent, ActivateInWorldEvent>(OnRemember);
        SubscribeLocalEvent<StoryMemoryFixtureComponent, InteractUsingEvent>(OnRememberUsing);
        SubscribeLocalEvent<StoryMemoryFixtureComponent, ExaminedEvent>(ExamineMemory);
    }

    private string MemoryName(PersonalStory s) => Loc.GetString("memory-room-" + s.Kind.District.Id);
    private string WitnessName(MemoryRoom room) => Loc.GetString("ent-" + room.Kind.Witness.Id);
    private string Testimony(PersonalStory s) => Loc.GetString("memory-riddle-" + s.Kind.ID);
    private string WitnessAnswer(PersonalStory s) => Loc.GetString("memory-answer-" + s.Kind.ID);

    private string MemoryBenefit(PersonalStory s) => Loc.GetString(s.Promise == StoryAction.TellInn
        ? "memory-benefit-inn" : "memory-benefit-dressing");

    private void OfferMemory(PersonalStory s, EntityUid user, NetUserId id, List<StoryOption> actions, ref string body)
    {
        if (s.Promise != null)
        {
            body += "\n" + WitnessAnswer(s) + " " + MemoryBenefit(s);
            return;
        }
        if (_fallen || !Available(s.Project) || s.Paused || s.Dormant)
            return;
        body += "\n" + Loc.GetString("memory-optional", ("room", MemoryName(s)));
        if (_memoryCooldown.GetValueOrDefault(id) > Now)
            body += " " + Loc.GetString("memory-wait", ("seconds", Left(_memoryCooldown[id])));
        else if (ReadyForMemory(s, user, id) && MemorySource(s, user) != null)
            actions.Add(StoryButton(StoryAction.EnterMemory));
    }

    private StoryPage MemoryPage(EntityUid user, MemoryVisit visit)
    {
        var s = visit.Story;
        var room = visit.Room;
        var actions = new List<StoryOption>();
        var body = Loc.GetString("memory-clock", ("seconds", Left(visit.Until)), ("name", WitnessName(room)));
        string hint;
        if (!s.HeardWitness)
            hint = Loc.GetString("memory-greet");
        else if (s.Recalled < 2)
        {
            body += "\n" + Testimony(s);
            var items = room.Kind.Objects.Select(item => Loc.GetString("ent-" + item.Id))
                .OrderBy(item => item, StringComparer.CurrentCulture);
            hint = Loc.GetString("memory-sequence", ("n", s.Recalled), ("items", string.Join(" · ", items)));
        }
        else
        {
            body += "\n" + WitnessAnswer(s);
            if (s.Promise != null)
                hint = MemoryBenefit(s);
            else if (Reach(user, room.Objects[MemoryWitness]))
            {
                hint = Loc.GetString("memory-choose");
                actions.Add(StoryButton(StoryAction.TellInn));
                actions.Add(StoryButton(StoryAction.TakeDressing));
            }
            else
                hint = Loc.GetString("memory-report");
        }

        actions.Add(StoryButton(StoryAction.ExitMemory));
        return new StoryPage(-1000 - s.Lead.Id, s.MemoryRevision, MemoryName(s), body, hint, actions);
    }

    private bool MayRemember(EntityUid user, NetUserId id, MemoryVisit visit) =>
        !_fallen && visit.Owner == id && Now < visit.Until && Present(visit.Room.Grid) &&
        Transform(user).GridUid == visit.Room.Grid && CanActInStory(visit.Story, user, id);

    private void MemoryCommand(EntityUid user, ICommonSession session, MemoryVisit visit, StoryAction action)
    {
        if (action == StoryAction.ExitMemory)
        {
            LeaveMemory(user, visit);
            return;
        }

        var s = visit.Story;
        if (action is not (StoryAction.TellInn or StoryAction.TakeDressing) || s.Recalled != 2 || s.Promise != null ||
            !MayRemember(user, session.UserId, visit) || !Reach(user, visit.Room.Objects[MemoryWitness]))
            return;
        s.Promise = action;
        s.MemoryRevision++;
        s.Revision++;
        s.Contributed |= s.Companion == session.UserId;
        TellStory(s, WitnessAnswer(s) + " " + MemoryBenefit(s));
        _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", user);
        foreach (var (member, guest) in _memoryVisits.Where(p => p.Value.Story == s).ToArray())
            LeaveMemory(member, guest);
    }

    private void ExamineMemory(Entity<StoryMemoryFixtureComponent> entity, ref ExaminedEvent args)
    {
        if (!_memoryVisits.TryGetValue(args.Examiner, out var visit) ||
            entity.Owner != visit.Room.Objects[entity.Comp.Index])
            return;
        args.PushText(Loc.GetString(entity.Comp.Index switch
        {
            MemoryWitness => "memory-talk",
            MemoryExit => "memory-leave",
            _ => "memory-touch",
        }));
    }

    private void OnRemember(Entity<StoryMemoryFixtureComponent> entity, ref ActivateInWorldEvent args)
    {
        if (!args.Handled)
            args.Handled = TouchMemory(args.User, entity);
    }

    private void OnRememberUsing(Entity<StoryMemoryFixtureComponent> entity, ref InteractUsingEvent args)
    {
        if (!args.Handled && _hands.GetActiveItem(args.User) == args.Used)
            args.Handled = TouchMemory(args.User, entity);
    }

    private bool TouchMemory(EntityUid user, Entity<StoryMemoryFixtureComponent> entity)
    {
        var index = entity.Comp.Index;
        if (!_memoryVisits.TryGetValue(user, out var visit) || entity.Owner != visit.Room.Objects[index] ||
            !_players.TryGetSessionByEntity(user, out var session) || !Reach(user, entity.Owner))
            return false;
        if (index == MemoryExit)
        {
            LeaveMemory(user, visit);
            return true;
        }

        if (!MayRemember(user, session.UserId, visit) || _storyClicks.GetValueOrDefault(session.UserId) > Now)
            return true;
        _storyClicks[session.UserId] = Now + TimeSpan.FromMilliseconds(250);
        var s = visit.Story;
        if (index == MemoryWitness)
        {
            if (!s.HeardWitness)
            {
                s.HeardWitness = true;
                s.MemoryRevision++;
                TellStory(s, WitnessName(visit.Room) + " · " + Testimony(s));
            }
            RaiseNetworkEvent(new FactionWaypointEvent(GetNetEntity(user), null), session);
            _audio.PlayPvs("/Audio/Imperial/Medieval/scroll_use.ogg", user);
            ReadStories(user);
            return true;
        }

        if (!s.HeardWitness || s.Recalled >= 2)
        {
            _popup.PopupEntity(Loc.GetString(s.HeardWitness ? "memory-report" : "memory-greet"), user, user);
            PointAtWitness(user, session, visit.Room);
            return true;
        }

        if (s.Kind.Testimony[s.Recalled] == index)
        {
            s.Recalled++;
            s.Contributed |= s.Companion == session.UserId;
            _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", entity.Owner);
            if (s.Recalled == 2)
                PointAtWitness(user, session, visit.Room);
        }
        else
        {
            s.Recalled = 0;
            _audio.PlayPvs("/Audio/Imperial/Medieval/gate_knock.ogg", entity.Owner);
        }
        s.MemoryRevision++;
        var result = Loc.GetString(s.Recalled switch
        {
            0 => "memory-retry",
            1 => "memory-first",
            _ => "memory-report",
        });
        _popup.PopupEntity(result, user, user);
        TellStory(s, result);
        if (_storyWindows.GetValueOrDefault(user) == session.UserId)
            SendStories(user, session);
        return true;
    }

    // Only the irreversible delivery calls this, after the original evidence has been checked.
    private string HonourPromise(PersonalStory s, int post)
    {
        if (s.Promise == null)
            return "";
        if (s.Promise == StoryAction.TellInn && StoryInn(s.Project) is { Points: < 12 } inn)
        {
            inn.Add(1);
            if (!s.Shared)
                s.Shared = ShareStory(inn, s);
            var report = Loc.GetString("memory-tavern", ("district", Loc.GetString("road-title-" + s.Kind.District.Id)));
            inn.Write(report);
            return " " + report;
        }
        SingleDressing(s.Project.At(post));
        return " " + Loc.GetString("memory-dressing");
    }
}
