using System.Linq;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Content.Shared.Verbs;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private sealed class TavernReader(NetUserId id, EntityUid source)
    {
        public readonly NetUserId Id = id;
        public readonly EntityUid Source = source;
        public TimeSpan Next;
    }

    private readonly Dictionary<EntityUid, TavernReader> _tavernReaders = new();

    private void OnTavernWithItem<T>(Entity<T> e, ref InteractUsingEvent ev) where T : Component
    {
        if (!ev.Handled && Reach(ev.User, e.Owner) && _hands.IsHolding(ev.User, ev.Used))
        {
            ev.Handled = true;
            ReadTavern(ev.User, e.Owner);
        }
    }

    private void OnTavernActivate<T>(Entity<T> e, ref ActivateInWorldEvent ev) where T : Component
    {
        if (!ev.Handled && Reach(ev.User, e.Owner))
        {
            ev.Handled = true;
            ReadTavern(ev.User, e.Owner);
        }
    }

    private void AddErrandVerb(EntityUid user, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (_books.Count > 0 && _players.TryGetSessionByEntity(user, out var session) &&
            Errands.Any(o => o.Member(session.UserId)))
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("tavern-diary"),
                Act = () => ReadTavern(user, user),
            });
    }

    internal void ReadTavern(EntityUid user, EntityUid source)
    {
        if (!_players.TryGetSessionByEntity(user, out var session) || !Living(user) ||
            user != source && !Reach(user, source))
            return;
        if (!_books.ContainsKey(source) && HasComp<TavernBookComponent>(source))
            FindTaverns();
        var reader = new TavernReader(session.UserId, source);
        _tavernReaders[user] = reader;
        SendTavern(user, session, reader, true);
    }

    private string AidText(TavernOrder o)
    {
        if (!CanHelpRoad(o))
            return Loc.GetString("tavern-spare");
        var aid = Loc.GetString("tavern-aid-" + o.Kind.Aid);
        return OpenRoads.Any(b => b.Kind.ID == o.Kind.District.Id) ? aid :
            Loc.GetString("tavern-pledge", ("aid", aid));
    }
    private string TaskHint(TavernOrder o)
    {
        if (o.Returning)
            return Loc.GetString("tavern-returning");
        var p = o.Puzzle;
        var task = o.Task;
        var key = "tavern-step-" + task;
        string Sequence(int n) => string.Join(" → ", p.Pattern.Take(n).Select(Station));
        string Swap(int i) => Loc.GetString("tavern-swap", ("left", Station(i)), ("right", Station((i + 1) % 3)));
        switch (task)
        {
            case TavernTask.Highest:
            case TavernTask.Lowest:
            case TavernTask.Odd:
                var readings = Enumerable.Range(0, 3).Where(i => (p.Seen & 1 << i) != 0)
                    .Select(i => Loc.GetString("tavern-reading", ("side", Station(i)), ("n", p.Values[i])));
                return Loc.GetString(key) + "\n" + string.Join(" · ", readings);
            case TavernTask.Lights:
                var lit = Enumerable.Range(0, 3).Where(i => (p.Lights & 1 << i) != 0).Select(Station);
                return Loc.GetString(key, ("list", p.Lights == 0 ? Loc.GetString("tavern-dark") : string.Join(", ", lit)));
            case TavernTask.Scales:
                return Loc.GetString(key, ("target", p.Target), ("n", p.Progress));
            case TavernTask.Cups:
                return Loc.GetString(key, ("first", Station(p.Pattern[0])), ("one", Swap(p.SwapA)), ("two", Swap(p.SwapB)));
            case TavernTask.Relay:
            case TavernTask.Sprint:
                var text = Loc.GetString(key, ("path", Sequence(3)), ("n", p.Progress));
                if (p.Until > Now)
                    text += " " + Loc.GetString("tavern-timer", ("seconds", Left(p.Until)));
                return text;
            case TavernTask.Echo:
            case TavernTask.Mirror:
                return Loc.GetString(key, ("path", Sequence(4)), ("n", p.Progress));
            default:
                return Loc.GetString(key);
        }
    }

    private string OrderText(TavernOrder o)
    {
        var info = Loc.GetString("tavern-terms", ("road", District(o)), ("points", o.Kind.Cost),
            ("minutes", o.Kind.Minutes), ("food", _prototypes.Index(o.Kind.Reward).Name), ("amount", o.Stake));
        return Loc.GetString("tavern-task-" + o.Kind.ID) + "\n" + info + "\n" + AidText(o);
    }

    private TavernOption Option(TavernAction action) => new(action, Loc.GetString("tavern-action-" + action));

    private TavernCard FieldCard(TavernOrder o, NetUserId id, EntityUid source)
    {
        var options = new List<TavernOption>();
        var post = Array.IndexOf(o.Nodes, source);
        if (!o.Member(id))
        {
            if (o.Recruiting && !o.Returning && o.Partner == null && !Errands.Any(other => other.Member(id)))
                options.Add(Option(TavernAction.Join));
            return new TavernCard(o.Id, o.Revision, ErrandName(o), Loc.GetString("tavern-other"), "", options);
        }

        string title = ErrandName(o);
        if (post >= 0)
        {
            title = Loc.GetString("tavern-post", ("name", title), ("side", Station(post)));
            switch (o.Task)
            {
                case TavernTask.Trade:
                case TavernTask.Brace:
                    options.Add(Option(post == 1 ? TavernAction.Work : TavernAction.Partner));
                    break;
                case TavernTask.Highest:
                case TavernTask.Lowest:
                case TavernTask.Odd:
                    if ((o.Puzzle.Seen & 1 << post) == 0)
                        options.Add(Option(TavernAction.Inspect));
                    else if (o.Puzzle.Seen == 7)
                        options.Add(Option(TavernAction.Select));
                    break;
                default:
                    options.Add(Option(TavernAction.Select));
                    if (o.Task is TavernTask.Relay or TavernTask.Sprint && o.Puzzle.Progress > 0)
                        options.Add(Option(TavernAction.Reset));
                    break;
            }
        }
        else
        {
            options.Add(Option(TavernAction.Guide));
            if (o.Owner == id && !o.Returning && !o.Recruiting && o.Partner == null)
                options.Add(Option(TavernAction.Invite));
            options.Add(Option(TavernAction.Abandon));
        }
        var status = ProgressText(o) + "\n" + TaskHint(o);
        return new TavernCard(o.Id, o.Revision, title, Loc.GetString("tavern-task-" + o.Kind.ID), status, options);
    }

    private string ProgressText(TavernOrder o)
    {
        var text = Loc.GetString("tavern-progress", ("done", o.Stage), ("total", o.Kind.Stages.Count),
            ("seconds", Left(o.Deadline)));
        if (o.Warned)
            text += "\n" + Loc.GetString("tavern-warning");
        if (o.Recruiting && o.Partner == null)
            text += "\n" + Loc.GetString("tavern-recruiting");
        return text;
    }

    private TavernCard Notice(TavernOrder o, EntityUid user, NetUserId id, bool staff)
    {
        var options = new List<TavernOption>();
        var status = ProgressText(o);
        if (staff && o.Owner != null && Present(o.Runner))
            status += "\n" + Loc.GetString("tavern-runner", ("name", FormattedMessage.EscapeText(MetaData(o.Runner).EntityName)));
        if (o.Owner == null)
        {
            status = Loc.GetString("tavern-note", ("guest", o.Guest == null ? Loc.GetString("tavern-public") : o.Recipient),
                ("seconds", Left(o.Deadline)));
            if (Present(o.Gear))
                status += "\n" + Loc.GetString("tavern-gear", ("item", FormattedMessage.EscapeText(MetaData(o.Gear).EntityName)));
            if (o.Packed)
                status += "\n" + Loc.GetString("tavern-packed");
            if ((o.Guest == null || o.Guest == id) && !Errands.Any(e => e.Member(id)))
                options.Add(Option(TavernAction.Take));
            if (staff)
            {
                options.Add(Option(TavernAction.Cancel));
                if (!o.Paid && !Present(o.Gear) && _hands.GetActiveItem(user) is { } held && CanPack(held))
                    options.Add(new TavernOption(TavernAction.Equip,
                        Loc.GetString("tavern-equip", ("item", MetaData(held).EntityName)), GetNetEntity(held)));
                if (o.Stake == 0 && !o.Paid)
                    options.Add(Option(TavernAction.Stake));
                if (o.Ledger.Shift == TavernShift.Kitchen && !o.Packed && !o.Paid && o.Kind.Cost > 1 &&
                    !o.Ledger.Orders.Any(e => e.Packed || e.Paid && e.Kind.Cost > 1))
                    options.Add(Option(TavernAction.Pack));
                if (o.Guest != null)
                    options.Add(Option(TavernAction.Public));
                else
                    foreach (var guest in People().Where(g => g != user && InReach(g, o.Ledger.Book, 5)).Take(5))
                        options.Add(new TavernOption(TavernAction.Assign,
                            Loc.GetString("tavern-assign", ("name", MetaData(guest).EntityName)), GetNetEntity(guest)));
            }
        }
        else
        {
            if (o.Member(id))
            {
                if (o.Owner == id && o.Returning)
                    options.Add(Option(TavernAction.Return));
                options.Add(Option(TavernAction.Guide));
                options.Add(Option(TavernAction.Abandon));
            }
            else if (o.Recruiting && !o.Returning && o.Partner == null && !Errands.Any(e => e.Member(id)))
                options.Add(Option(TavernAction.Join));
            if (staff)
            {
                if (o.MissingSince != null)
                    options.Add(Option(TavernAction.Replace));
                if (!o.Warned)
                    options.Add(Option(TavernAction.Warn));
                if (!o.HintSent && !o.Returning && o.Ledger.Shift == TavernShift.Kitchen)
                    options.Add(Option(TavernAction.Hint));
            }
        }
        return new TavernCard(o.Id, o.Revision, ErrandName(o), OrderText(o), status, options);
    }

    private List<TavernCard> BookPages(TavernLedger t, EntityUid user, NetUserId id)
    {
        var staff = Keeper(user);
        var pages = t.Orders.Select(o => Notice(o, user, id, staff)).ToList();
        var actions = new List<TavernOption>();
        var fed = t.Meals.GetValueOrDefault(id) > Now;
        var report = _reports.GetValueOrDefault(id);
        var visit = Loc.GetString(fed ? "tavern-fed" : "tavern-hungry") + " · " +
            (report.Until > Now ? Loc.GetString("tavern-observation", ("area", report.Area)) :
                Loc.GetString("tavern-no-observation"));
        if (fed && report.Until > Now)
            actions.Add(Option(TavernAction.Report));
        if (staff && t.Completed.Count >= 3 && t.Shift == TavernShift.None)
        {
            actions.Add(Option(TavernAction.Table));
            actions.Add(Option(TavernAction.Kitchen));
        }
        if (staff && t.RotateAt <= Now)
            actions.Add(Option(TavernAction.Rotate));
        if (staff || !Staffed(t) && t.Orders.Count == 0 && !Errands.Any(o => o.Member(id)))
        {
            foreach (var idea in t.Ideas.Where(o => staff || o.Kind.Cost == 1).Take(staff ? 3 : 1))
            {
                var ready = t.Fits(idea);
                var state = ready ? "" : Loc.GetString("tavern-full");
                if (OpenRoads.Any(b => b.Kind.ID == idea.Kind.District.Id))
                    state += " " + Loc.GetString("tavern-urgent");
                pages.Add(new TavernCard(idea.Id, idea.Revision, ErrandName(idea), OrderText(idea), state,
                    ready ? [Option(staff ? TavernAction.Post : TavernAction.Take)] : []));
            }
        }
        pages.Add(new TavernCard(0, 0, Loc.GetString("tavern-shift-" + t.Shift),
            Loc.GetString("tavern-rules") + "\n" + visit, string.Join("\n", t.News.Reverse()), actions));
        return pages;
    }

    private List<TavernCard> Pages(EntityUid user, TavernReader reader)
    {
        if (_books.TryGetValue(reader.Source, out var t))
            return BookPages(t, user, reader.Id);
        var order = Errands.FirstOrDefault(o => reader.Source == user ? o.Member(reader.Id) : o.Nodes.Contains(reader.Source));
        return order == null ? [] : [FieldCard(order, reader.Id, reader.Source)];
    }

    private void SendTavern(EntityUid user, ICommonSession session, TavernReader reader, bool open = false)
    {
        var heading = _books.TryGetValue(reader.Source, out var t)
            ? Loc.GetString("tavern-heading", ("n", t.Points), ("held", t.Reserved), ("done", t.Completed.Count))
            : Loc.GetString("tavern-diary");
        var pages = Pages(user, reader);
        if (pages.Count == 0)
            _tavernReaders.Remove(user);
        RaiseNetworkEvent(new TavernJournal(GetNetEntity(user), GetNetEntity(reader.Source), heading, pages, open), session);
    }

    private bool MayRead(EntityUid user, TavernReader reader) => Living(user) && _mobs.IsAlive(user) &&
        (reader.Source == user || Reach(user, reader.Source));

    private void UpdateTavernMenus()
    {
        foreach (var (uid, route) in _errandGuides.ToArray())
        {
            if (!Living(uid) || !_players.TryGetSessionByEntity(uid, out var session) || session.UserId != route.Owner ||
                !route.Order.Member(route.Owner))
                StopRoute(uid);
            else if (Transform(uid).MapID != route.Map)
                TrackErrand(uid, session, route.Order);
        }

        foreach (var (uid, reader) in _tavernReaders.ToArray())
        {
            if (!_players.TryGetSessionByEntity(uid, out var session) || session.UserId != reader.Id)
                _tavernReaders.Remove(uid);
            else if (MayRead(uid, reader))
                SendTavern(uid, session, reader);
            else
            {
                _tavernReaders.Remove(uid);
                RaiseNetworkEvent(new TavernJournal(GetNetEntity(uid), default, "", [], false), session);
            }
        }
    }

    private void OnTavernCommand(TavernCommand msg, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        var id = session.UserId;
        if (session.AttachedEntity is not { } user || !_tavernReaders.TryGetValue(user, out var reader) ||
            reader.Id != id || !Present(reader.Source) || msg.Source != GetNetEntity(reader.Source))
            return;
        if (msg.Action == TavernAction.Close)
        {
            _tavernReaders.Remove(user);
            return;
        }
        if (!MayRead(user, reader) || reader.Next > Now)
            return;
        reader.Next = Now + TimeSpan.FromMilliseconds(200);
        // Recreate the permitted actions from current server state, including proximity and guest identity.
        var card = Pages(user, reader).FirstOrDefault(c => c.Id == msg.Id && c.Revision == msg.Revision);
        if (card == null || !card.Options.Any(a => a.Action == msg.Action && a.Guest == msg.Guest))
            return;
        if (msg.Id == 0 && _books.TryGetValue(reader.Source, out var book))
        {
            switch (msg.Action)
            {
                case TavernAction.Rotate:
                    book.RotateAt = Now + Seconds(120);
                    RefreshIdeas(book, true);
                    break;
                case TavernAction.Table:
                case TavernAction.Kitchen:
                    book.Shift = msg.Action == TavernAction.Table ? TavernShift.Table : TavernShift.Kitchen;
                    break;
                case TavernAction.Report:
                    if (book.Record(id, Now))
                    {
                        book.Write(Loc.GetString("tavern-recorded", ("area", _reports[id].Area)));
                        _reports.Remove(id);
                    }
                    else
                        _popup.PopupEntity(Loc.GetString("tavern-limit"), user, user);
                    break;
            }
        }
        else if (Taverns.SelectMany(t => t.Ideas.Concat(t.Orders)).FirstOrDefault(o => o.Id == msg.Id) is { } o)
        {
            if (o.Nodes.Contains(reader.Source) && msg.Action != TavernAction.Join)
                UsePost(o, user, reader.Source, id, msg.Action);
            else
                HandleNotice(o, user, session, msg);
        }
        if (MayRead(user, reader))
            SendTavern(user, session, reader);
        else
        {
            _tavernReaders.Remove(user);
            RaiseNetworkEvent(new TavernJournal(GetNetEntity(user), default, "", [], false), session);
        }
    }

    private void HandleNotice(TavernOrder o, EntityUid user, ICommonSession session, TavernCommand msg)
    {
        var id = session.UserId;
        if (o.Ledger.Ideas.Contains(o))
        {
            if (!PostErrand(o))
            {
                _popup.PopupEntity(Loc.GetString("tavern-blocked"), user, user);
                return;
            }
            if (msg.Action == TavernAction.Post)
                return;
        }
        if (o.Deadline <= Now)
            return;
        switch (msg.Action)
        {
            case TavernAction.Take:
                TakeErrand(o, user, id);
                return;
            case TavernAction.Abandon:
                if (o.Partner == id)
                {
                    o.Partner = null;
                    StopRoute(user);
                    break;
                }
                CloseErrand(o);
                return;
            case TavernAction.Cancel:
                CloseErrand(o);
                return;
            case TavernAction.Assign:
                if (msg.Guest is not { } net || !_players.TryGetSessionByEntity(GetEntity(net), out var guest))
                    return;
                o.Guest = guest.UserId;
                o.Recipient = FormattedMessage.EscapeText(MetaData(GetEntity(net)).EntityName);
                _messages.DispatchServerMessage(guest, Loc.GetString("tavern-offer", ("title", ErrandName(o))));
                break;
            case TavernAction.Public:
                o.Guest = null;
                break;
            case TavernAction.Stake:
                if (!Market.ReserveRevents(user, 15))
                {
                    _popup.PopupEntity(Loc.GetString("tavern-poor"), user, user);
                    return;
                }
                o.Payer = id;
                o.Stake = 15;
                break;
            case TavernAction.Equip:
                if (msg.Guest is not { } item || !AttachGear(o, user, GetEntity(item)))
                    return;
                break;
            case TavernAction.Pack:
                o.Packed = true;
                break;
            case TavernAction.Return:
                TurnIn(o, user, id);
                return;
            case TavernAction.Invite:
                o.Recruiting = true;
                break;
            case TavernAction.Join:
                o.Partner = id;
                TrackErrand(user, session, o);
                break;
            case TavernAction.Replace:
                ReplaceRunner(o);
                return;
            case TavernAction.Warn:
                o.Warned = true;
                TellCrew(o, Loc.GetString("tavern-warning"));
                break;
            case TavernAction.Hint:
                o.HintSent = true;
                TellCrew(o, KitchenHint(o));
                break;
            case TavernAction.Guide:
                if (CanGuide(user))
                    TrackErrand(user, session, o);
                return;
            default:
                return;
        }
        o.Revision++;
        _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", user);
    }

    private string KitchenHint(TavernOrder o)
    {
        var p = o.Puzzle;
        var next = o.Task switch
        {
            TavernTask.Lights => new[] { 1, 2, 0, 0, 0, 0, 1 }[p.Lights],
            TavernTask.Scales => System.Numerics.BitOperations.TrailingZeroCount((uint)(p.Target ^ p.Progress)),
            TavernTask.Brace or TavernTask.Trade => 1,
            TavernTask.Echo or TavernTask.Mirror or TavernTask.Relay or TavernTask.Sprint => p.Next(o.Task),
            _ => p.Answer,
        };
        return Loc.GetString("tavern-hint", ("side", Station(next)));
    }
}
