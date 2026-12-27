using System.Linq;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private string StoryName(PersonalStoryPrototype p) => Loc.GetString("story-title-" + p.ID);
    private string StoryEnding(PersonalStoryPrototype p, int post) =>
        Loc.GetString((post == 0 ? "story-west-" : "story-east-") + p.ID);
    private string StoryStep(PersonalStory s) => Loc.GetString($"story-step-{s.Kind.ID}-{s.Stage}");
    private string StoryTitle(PersonalStoryPrototype p) => Loc.GetString("story-caption",
        ("title", StoryName(p)), ("calling", Loc.GetString("story-calling-" + p.Calling)));
    private string StoryHook(PersonalStoryPrototype p) => Loc.GetString("story-hook-" + p.ID);
    private string StoryPlace(PersonalStoryPrototype kind, Project project) =>
        Loc.GetString("story-site", ("district", Loc.GetString("road-title-" + kind.District.Id)),
            ("place", Location(project)));
    private StoryOption StoryButton(StoryAction action) => new(action, Loc.GetString("story-action-" + action));

    private string StoryInstructions(StoryTrial trial, StoryChallenge c, bool field = false)
    {
        var key = field && ThreeClues(trial) ? "story-field-" + trial : "story-trial-" + trial;
        string Side(int i) => field ? FieldSide(i) : Post(i);
        string Path(int n) => string.Join(" → ", c.Pattern.Take(n).Select(Side));
        string Sample(int i) => Loc.GetString("story-measure", ("post", Side(i)), ("n", c.Values[i]));
        string Swap(int i) => Loc.GetString("story-exchange", ("a", Side(i)), ("b", Side((i + 1) % 3)));
        switch (trial)
        {
            case StoryTrial.Compare:
                return Loc.GetString(c.Seen == 7 ? field ? "story-field-choose" : "story-choose" : key) + "\n" +
                    string.Join(" · ", Enumerable.Range(0, 3).Where(i => (c.Seen & 1 << i) != 0).Select(Sample));
            case StoryTrial.Weigh:
            case StoryTrial.Balance:
                return Loc.GetString(key, ("n", c.Progress), ("goal", c.Target));
            case StoryTrial.Echo:
            case StoryTrial.Reverse:
                return Loc.GetString(key, ("order", Path(4)), ("n", c.Progress));
            case StoryTrial.Sort:
                return Loc.GetString(key, ("values", string.Join(" · ", Enumerable.Range(0, 3).Select(Sample))),
                    ("n", c.Progress));
            case StoryTrial.Rush:
            case StoryTrial.Trace:
                var line = Loc.GetString(key, ("order", Path(3)), ("n", c.Progress));
                if (c.Until > Now)
                    line += " " + Loc.GetString("story-clock", ("seconds", Left(c.Until)));
                return line;
            case StoryTrial.Swap:
                return Loc.GetString(key, ("start", Side(c.Start)), ("first", Swap(c.SwapA)), ("second", Swap(c.SwapB)));
            case StoryTrial.Heat:
                if (c.Until == default)
                    return Loc.GetString(key, ("n", c.Target));
                if (c.Until > Now)
                    return Loc.GetString("story-heating", ("seconds", Left(c.Until)));
                return Loc.GetString(c.Until + Seconds(4) > Now ? "story-hot" : "story-cold");
            case StoryTrial.Valves:
                var on = Enumerable.Range(0, 3).Where(i => (c.Progress & 1 << i) != 0).Select(Side);
                return Loc.GetString(key, ("open", c.Progress == 0 ? Loc.GetString("story-shut") : string.Join(", ", on)));
            case StoryTrial.Unarmed or StoryTrial.Work when field:
                return Loc.GetString("story-field-" + trial);
            default:
                return Loc.GetString(key);
        }
    }

    private void TrialActions(StoryTrial trial, StoryChallenge challenge, int post, bool companion, List<StoryOption> actions, bool field = false)
    {
        if (trial == StoryTrial.Witness && companion && post is 0 or 2)
        {
            actions.Add(StoryButton(StoryAction.Assist));
            return;
        }
        if (post != challenge.StationFor(trial))
            return;
        if (trial == StoryTrial.Heat && challenge.Until != default)
            actions.Add(new StoryOption(StoryAction.Act, Loc.GetString("story-stop")));
        else if (trial is StoryTrial.Trace or StoryTrial.Rush or StoryTrial.Heat or StoryTrial.Work
                 or StoryTrial.Unarmed or StoryTrial.Witness || trial == StoryTrial.Compare && challenge.Seen != 7)
            actions.Add(StoryButton(StoryAction.Act));
        else
        {
            for (var i = 0; i < 3; i++)
            {
                var label = trial switch
                {
                    StoryTrial.Weigh => Loc.GetString("story-weight", ("n", 1 << i)),
                    StoryTrial.Balance => Loc.GetString("story-adjust-" + i),
                    _ => field ? FieldSide(i) : Post(i),
                };
                actions.Add(new StoryOption((StoryAction) ((int) StoryAction.First + i), label));
            }
        }
    }

    private string EndingText(PersonalStory s, int post)
    {
        var effect = EffectiveStoryGift(s.Project, post == 0 ? s.Kind.West : s.Kind.East);
        return Loc.GetString("story-consequence", ("post", Post(post)), ("ending", StoryEnding(s.Kind, post)),
            ("reward", Loc.GetString("story-gift-" + effect)));
    }

    private string EndingActions(PersonalStory s, EntityUid user, NetUserId id, List<StoryOption> actions)
    {
        var options = EndingText(s, 0) + "\n" + EndingText(s, 2);
        if (!MayConclude(s, id))
            return options + "\n" + Loc.GetString("story-owner-only");
        if (CanDeliverStory(s, user, id, 0))
            actions.Add(StoryButton(StoryAction.DeliverWest));
        if (CanDeliverStory(s, user, id, 2))
            actions.Add(StoryButton(StoryAction.DeliverEast));
        if (!Present(s.Evidence) || !_hands.IsHolding(user, s.Evidence))
        {
            actions.Add(StoryButton(StoryAction.Guide));
            if (Reach(user, s.Project.Boards[1]) && (!Present(s.Evidence) || Now >= s.RecoverAfter))
                actions.Add(StoryButton(StoryAction.Recover));
            return options + "\n" + Loc.GetString("story-reclaim",
                ("seconds", Present(s.Evidence) ? Left(s.RecoverAfter) : 0));
        }
        actions.Add(StoryButton(StoryAction.GuideWest));
        actions.Add(StoryButton(StoryAction.GuideEast));
        return options + "\n" + Loc.GetString("story-choose-side");
    }

    private TavernLedger? AtInn(EntityUid user) => Taverns.FirstOrDefault(t => Reach(user, t.Book));

    private int StoryRevision(PersonalStory s)
    {
        if (!s.Ending || !Available(s.Project))
            return s.Revision;
        return s.Revision * 1024 + (int) EffectiveStoryGift(s.Project, s.Kind.West) * 32 +
            (int) EffectiveStoryGift(s.Project, s.Kind.East);
    }

    private StoryPage ActivePage(PersonalStory s, EntityUid user, NetUserId id)
    {
        var actions = new List<StoryOption>();
        var title = StoryTitle(s.Kind);
        var body = StoryHook(s.Kind);
        string hint;
        if (s.Paused)
            hint = Loc.GetString("story-paused");
        else if (s.Dormant || !Available(s.Project))
            hint = Loc.GetString("story-unavailable");
        else
        {
            body += "\n" + StoryPlace(s.Kind, s.Project);
            if (s.Ending)
                hint = EndingActions(s, user, id, actions);
            else
            {
                var field = s.Scene != null;
                body += "\n" + Loc.GetString(field ? "story-field-stage" : "story-stage",
                    ("n", s.Stage + 1), ("goal", StoryStep(s)),
                    ("post", field ? ClueLabel(s, MemberStation(s, id)) : Post(MemberStation(s, id))));
                hint = StoryInstructions(s.Trial, s.Challenge, field);
                TrialActions(s.Trial, s.Challenge, NearbyStoryPost(s, user), s.Companion != null, actions, field);
                actions.Add(StoryButton(StoryAction.Guide));
            }
        }
        if (s.Stage > s.EntryStage)
            body += "\n" + StoryNotes(s);
        OfferMemory(s, user, id, actions, ref body);
        if (s.Scene != null && !s.Paused && MayConclude(s, id))
            actions.Add(StoryButton(StoryAction.Relocate));
        if (s.Owner == id)
        {
            if (!s.Paused && !s.Shared && AtInn(user) != null)
                actions.Add(StoryButton(StoryAction.Share));
            if (s.Companion != null)
            {
                hint += "\n" + Loc.GetString(s.Handover ? "story-authorised" : "story-helper");
                actions.Add(StoryButton(s.Handover ? StoryAction.Withdraw : StoryAction.Inherit));
                actions.Add(StoryButton(StoryAction.Dismiss));
            }
            else if (!s.Paused && !s.Ending)
                actions.Add(StoryButton(s.Recruiting ? StoryAction.Withdraw : StoryAction.Invite));
            actions.Add(StoryButton(s.Paused ? StoryAction.Resume : StoryAction.Pause));
            if (!s.Ending && s.Companion == null && !Reader(id).Redrawn)
                actions.Add(StoryButton(StoryAction.Redraw));
        }
        else
            actions.Add(StoryButton(StoryAction.Leave));
        return new StoryPage(s.Lead.Id, StoryRevision(s), title, body, hint, actions);
    }

    internal List<StoryPage> StoryPages(EntityUid user, NetUserId id)
    {
        var r = Reader(id);
        if (_memoryVisits.TryGetValue(user, out var visit) && visit.Owner == id)
            return [MemoryPage(user, visit)];
        var pages = new List<StoryPage>();
        if (HeldLegend(user) is { } legend)
            pages.Add(LegendPage(user, legend));
        if (r.Active is { } active)
            pages.Add(ActivePage(active, user, id));
        else
        {
            StoryOffers(r, user);
            foreach (var lead in r.Offers)
                pages.Add(new StoryPage(lead.Id, 0, StoryTitle(lead.Kind), StoryHook(lead.Kind),
                    StoryPlace(lead.Kind, lead.Start), [StoryButton(StoryAction.Adopt)]));
            if (r.Offers.Count > 0 && !r.Redrawn && _prototypes.EnumeratePrototypes<PersonalStoryPrototype>()
                .Any(p => p.Calling != r.FirstCalling && Unclaimed(p) && !r.Seen.Contains(p.ID)))
                pages.Add(new StoryPage(0, r.Offers[0].Id, Loc.GetString("story-exchange-title"),
                    Loc.GetString("story-redraw-hint"), "", [StoryButton(StoryAction.Redraw)]));
            foreach (var s in _startedStories.Values.Where(o => o.Recruiting && o.Companion == null &&
                         !o.Paused && !o.Ending && Available(o.Project) && o.Owner != id))
                pages.Add(new StoryPage(s.Lead.Id, s.Revision, StoryName(s.Kind), StoryPlace(s.Kind, s.Project),
                    Loc.GetString("story-invite"), [StoryButton(StoryAction.Join)]));
        }
        if (r.History.Count != 0 || pages.Count == 0)
            pages.Add(new StoryPage(-1, r.History.Count, Loc.GetString("story-history"),
                string.Join("\n", r.History.AsEnumerable().Reverse()),
                r.Closed ? Loc.GetString("story-finished") : pages.Count == 0 ? Loc.GetString("story-empty") : "", []));
        return pages;
    }

    internal void ReadStories(EntityUid user)
    {
        if (!CanReadStory(user) || !_players.TryGetSessionByEntity(user, out var session))
            return;
        _storyWindows[user] = session.UserId;
        SendStories(user, session, true);
    }

    private void SendStories(EntityUid user, ICommonSession session, bool open = false)
    {
        var reader = Reader(session.UserId);
        var visiting = _memoryVisits.ContainsKey(user);
        var heading = visiting ? "memory-heading" : reader.Active != null ? "story-active" : reader.Closed ? "story-finished" :
            EntryStage(reader) switch { 2 => "story-collapse", 1 => "story-late", _ => "story-pick" };
        RaiseNetworkEvent(new StoryJournal(GetNetEntity(user), Loc.GetString(heading), StoryPages(user, session.UserId), open, visiting), session);
    }

    private void OnStoryCommand(StoryCommand cmd, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        var id = session.UserId;
        if (session.AttachedEntity is not { } user || !_storyWindows.TryGetValue(user, out var owner) || id != owner)
            return;
        if (cmd.Action == StoryAction.Close)
        {
            _storyWindows.Remove(user);
            return;
        }
        if (!CanReadStory(user) || _storyClicks.GetValueOrDefault(id) > Now)
            return;
        _storyClicks[id] = Now + TimeSpan.FromMilliseconds(180);
        var page = StoryPages(user, id).FirstOrDefault(p => p.Id == cmd.Id && p.Revision == cmd.Revision);
        if (page == null || page.Actions.All(a => a.Action != cmd.Action))
            return;
        var reader = Reader(id);
        if (_memoryVisits.TryGetValue(user, out var visit))
            MemoryCommand(user, session, visit, cmd.Action);
        else if (HeldLegend(user) is { } legend && cmd.Id == legend.PageId)
            ActOnLegend(legend, user, session, cmd.Action);
        else if (cmd.Action == StoryAction.Redraw)
            RedrawStories(id);
        else if (cmd.Action == StoryAction.Adopt && reader.Offers.FirstOrDefault(o => o.Id == cmd.Id) is { } lead)
        {
            if (!AdoptStory(user, id, lead))
                _popup.PopupEntity(Loc.GetString("story-unavailable"), user, user);
        }
        else if (cmd.Action == StoryAction.Join && reader.Active == null &&
            _startedStories.Values.FirstOrDefault(o => o.Lead.Id == cmd.Id) is { } host)
        {
            host.Recruiting = false;
            host.Companion = id;
            host.Revision++;
            reader.Active = host;
            TellStory(host, Loc.GetString("story-helper"));
            if (host.Trial == StoryTrial.Witness)
                GuideParty(host);
            else
                GuideStory(user, session, host, StoryStation(host));
        }
        else if (reader.Active is { } s)
            ChangeStory(s, user, session, cmd.Action);
        SendStories(user, session);
    }

    private void ChangeStory(PersonalStory s, EntityUid user, ICommonSession session, StoryAction action)
    {
        var id = session.UserId;
        switch (action)
        {
            case StoryAction.EnterMemory:
                EnterMemory(s, user, session);
                return;
            case StoryAction.Dismiss:
                if (s.Owner == id && s.Companion is { } member)
                {
                    if (_players.TryGetSessionById(member, out var companion))
                        _messages.DispatchServerMessage(companion, Loc.GetString("story-dismissed"));
                    LeaveStory(s, member);
                }
                return;
            case StoryAction.Leave:
                LeaveStory(s, id);
                return;
            case StoryAction.Relocate:
                if (s.Scene != null && MayConclude(s, id))
                    MoveToBoards(s);
                return;
            case StoryAction.Pause:
                ClearScene(s);
                s.Paused = true;
                s.Recruiting = false;
                ClearStoryGuides(s);
                break;
            case StoryAction.Resume:
                s.Paused = false;
                SetScene(s);
                GuideParty(s);
                break;
            case StoryAction.Invite:
                s.Recruiting = true;
                break;
            case StoryAction.Withdraw:
                s.Recruiting = s.Handover = false;
                break;
            case StoryAction.Inherit:
                s.Handover = true;
                TellStory(s, Loc.GetString("story-authorised"));
                break;
            case StoryAction.Recover:
                RecoverEvidence(s, user, id);
                return;
            case StoryAction.DeliverWest:
            case StoryAction.DeliverEast:
                DeliverStory(s, user, id, action == StoryAction.DeliverWest ? 0 : 2);
                return;
            case StoryAction.Share:
                if (AtInn(user) is { } inn && ShareStory(inn, s))
                    s.Shared = true;
                else
                    _popup.PopupEntity(Loc.GetString("story-no-lead"), user, user);
                break;
            case StoryAction.Guide:
            case StoryAction.GuideWest:
            case StoryAction.GuideEast:
                if (CanGuide(user))
                    GuideStory(user, session, s, action switch
                    {
                        StoryAction.GuideWest => 0,
                        StoryAction.GuideEast => 2,
                        _ => MemberStation(s, id),
                    });
                return;
            default:
                ActInStory(s, user, id, action);
                return;
        }
        s.Revision++;
    }

    private bool ShareStory(TavernLedger inn, PersonalStory s)
    {
        var district = s.Kind.District;
        if (inn.Ideas.All(o => o.Kind.District != district))
        {
            var idea = _prototypes.EnumeratePrototypes<TavernErrandPrototype>()
                .Where(o => o.District == district && AvailableErrand(o)).OrderBy(o => o.Cost).FirstOrDefault();
            if (idea == null)
                return false;
            if (inn.Ideas.Count >= 3)
            {
                var old = inn.Ideas.LastOrDefault(o => o.Kind.Cost > 1) ?? inn.Ideas.Last();
                if (idea.Cost != 1 && old.Kind.Cost == 1 && inn.Ideas.Count(o => o.Kind.Cost == 1) == 1)
                    return false;
                inn.Ideas.Remove(old);
            }
            inn.Ideas.Insert(0, new TavernOrder(++_orderSerial, idea, inn));
        }
        inn.Write(Loc.GetString("story-shared", ("district", Loc.GetString("road-title-" + district.Id))));
        return true;
    }
}
