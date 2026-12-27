using System.Linq;
using Content.Server.GameTicking;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Content.Shared.Stacks;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private const ShrineKey Oaths = ShrineKey.Oaths;
    private readonly Dictionary<EntityUid, ShrineView> _worshippers = new();
    private int _shrineVersion;

    private sealed class ShrineView(EntityUid shrine, Patron page)
    {
        public readonly EntityUid Shrine = shrine;
        public Patron Page = page;
        public int Version;
        public TimeSpan Next;
        public ShrineAction? Prompt;
        public EntityUid? Item;
        public MiraclePlan? Plan;
        public StoryEffect? RiteBenefit;
        public (bool Delay, bool Ward)? LensTargets;
        public Watch? Guard;
        public Supper? Table;
        public LateMeal? Late;

        public void Reset()
        {
            Version++;
            Prompt = null;
            Item = null;
            Plan = null;
            RiteBenefit = null;
            LensTargets = null;
        }
    }

    private void InitializeShrines()
    {
        SubscribeLocalEvent<NineShrineComponent, ActivateInWorldEvent>(OpenShrine);
        SubscribeLocalEvent<NineShrineComponent, InteractUsingEvent>(BringGift);
        SubscribeLocalEvent<NineShrineComponent, ShrineRequest>(HandleShrine);
    }

    private void OpenShrine(Entity<NineShrineComponent> shrine, ref ActivateInWorldEvent args)
    {
        if (!args.Handled)
            args.Handled = Visit(shrine.Owner, args.User);
    }

    private void BringGift(Entity<NineShrineComponent> shrine, ref InteractUsingEvent args)
    {
        if (!args.Handled && args.Used == _hands.GetActiveItem(args.User))
            args.Handled = Visit(shrine.Owner, args.User);
    }

    private bool Visit(EntityUid site, EntityUid user)
    {
        if (!Reach(user, site) || _ticker.RunLevel != GameRunLevel.InRound ||
            !_players.TryGetSessionByEntity(user, out var session) || _evacuated.Contains(session.UserId) ||
            !_rescueUi.IsUiOpen(site, Oaths, user) && !_rescueUi.TryOpenUi(site, Oaths, user))
            return false;
        var view = new ShrineView(site, FirstPage(user)) { Version = ++_shrineVersion };
        _worshippers[user] = view;
        ShowShrine(user, view);
        return true;
    }

    private bool AtShrine(EntityUid user, ShrineView view) =>
        Present(view.Shrine) && HasComp<NineShrineComponent>(view.Shrine) && Reach(user, view.Shrine) &&
        _rescueUi.IsUiOpen(view.Shrine, Oaths, user) &&
        _players.TryGetSessionByEntity(user, out var session) && !_evacuated.Contains(session.UserId);

    private void ResetOathPrompt(Pilgrim p)
    {
        if (_worshippers.TryGetValue(p.User, out var view))
            view.Reset();
    }

    private void UpdateShrines()
    {
        foreach (var (user, view) in _worshippers.ToArray())
        {
            if (!AtShrine(user, view))
            {
                _worshippers.Remove(user);
                continue;
            }
            ShowShrine(user, view);
        }
    }

    private string Score(Pilgrim p) => Loc.GetString("nine-score",
        ("points", p.Vow.Merits.Count), ("earned", string.Join(", ", Enum.GetValues<Merit>().Select(m =>
            Loc.GetString(p.Vow.Merits.Contains(m) ? "nine-earned" : "nine-pending",
                ("merit", Loc.GetString("nine-merit-" + (int) m)))))));

    private string StepText(Pilgrim p)
    {
        if (p.Vow.Passed)
        {
            if (_election.Chosen == p.Vow)
                return Loc.GetString(_election.Spent ? "nine-spent" : _fallen ? "nine-ready" : "nine-winner");
            if (_election.Phase == ElectionPhase.Closed)
                return Loc.GetString("nine-served");
            return Loc.GetString(p.Vow.Consents ? "nine-agreed" : "nine-declined");
        }
        if (p.God == Patron.Magnus && p.Chart is { } chart)
            return ObservationText(p, chart);
        if (p.God == Patron.Pirks)
            return WorkshopText(p);
        if (p.God == Patron.Terra && p.Crop is { } crop)
            return CultivationText(p, crop);
        if (p.Inquiry is { } inquiry)
            return InquiryText(p, inquiry);
        if (p.Load != null)
        {
            if (p.Load.Escort)
                return Loc.GetString("nine-escort-carry");
            if (!Present(p.Load.Item))
                return Loc.GetString("nine-load-missing");
            if (p.God == Patron.Zaigo && !p.Load.Lured)
                return Loc.GetString("nine-decoy-trail");
        }
        if (p.Watch is { Signal: false } watch)
        {
            if (watch.Account != null)
                return Loc.GetString("nine-watch-wait", ("guest", GuestName(watch.Traveller)),
                    ("seconds", Left(p.Started + Seconds(12))), ("limit", Left(p.Started + Seconds(30))));
            return Loc.GetString(p.Stage == 0 ? "nine-hold" : "nine-watch-open",
                ("seconds", Left(p.Started + Seconds(p.Stage == 0 ? 20 : 12))));
        }
        if (p.Table is { } table && SharedCount(table))
            return Loc.GetString("nine-table-count", ("guest", GuestName(table.Guest)),
                ("count", p.Number), ("seconds", Left(table.Until)));
        return Scripture(p.God, (p.Carrying ? "carry-" : "step-") + p.Stage);
    }

    private IEnumerable<ShrineOption> Options(Pilgrim? p, ShrineView v)
    {
        ShrineOption Option(ShrineAction action, string key) => new(action, Loc.GetString(key));
        if (v.Prompt != null)
        {
            yield return Option(ShrineAction.Confirm, "nine-confirm");
            yield return Option(ShrineAction.Cancel, "nine-cancel");
            yield break;
        }
        if (p == null || p.God != v.Page)
        {
            if (p == null || !p.Vow.Passed)
                yield return Option(ShrineAction.Bind, p == null ? "nine-bind" : "nine-change");
            yield break;
        }
        if (p.Vow.Passed)
        {
            if (_election.CanConsent(Now))
                yield return p.Vow.Consents ? Option(ShrineAction.Withdraw, "nine-withdraw") :
                    Option(ShrineAction.Consent, "nine-consent");
            if (_election.Charged(p.Vow))
                yield return Option(ShrineAction.Invoke, "nine-preview");
        }
        else if (Puzzle(p))
        {
            for (var i = 0; i < 3; i++)
                yield return new ShrineOption((ShrineAction) ((int) ShrineAction.SignA + i),
                    Loc.GetString("nine-sign", ("id", i + 1), ("number", SealNumber(p, i))));
        }
        else if (p.Load != null)
        {
            if (AtDelivery(p, v.Shrine))
                yield return Option(ShrineAction.Work, p.Load.Escort ? "nine-escort-finish" : "nine-load-finish");
            if (CanReissue(p, v.Shrine))
                yield return Option(ShrineAction.Reissue, "nine-reissue");
            yield return Option(ShrineAction.Abandon, "nine-abandon");
        }
        else if (p.Watch != null)
        {
            if (p.Watch.Signal && Road(p, v.Shrine))
                yield return Option(ShrineAction.Work, "nine-watch-report");
        }
        else if (p is { God: Patron.Nexar, Stage: 0 })
        {
            if (!p.Carrying || Road(p, v.Shrine))
                yield return Option(ShrineAction.Work, p.Carrying ? "nine-table-second" : "nine-table-first");
        }
        else if (p is { God: Patron.Nexar, Stage: 2 })
        {
            if (FoodNeeded(v.Shrine) != null)
                yield return Option(ShrineAction.SupplyFood, "nine-table-supply");
            yield return Option(ShrineAction.Work, "nine-late-leave");
        }
        else if (p.God == Patron.Magnus && p.Chart is { } chart)
        {
            foreach (var option in ObservationOptions(p, chart, v.Shrine))
                yield return option;
        }
        else if (p.God == Patron.Pirks)
        {
            foreach (var option in WorkshopOptions(p, v.Shrine))
                yield return option;
        }
        else if (p.God == Patron.Terra)
        {
            foreach (var option in CultivationOptions(p, v.Shrine))
                yield return option;
        }
        else if (p.Inquiry is { } inquiry)
        {
            foreach (var option in MemorialOptions(p, inquiry, v.Shrine))
                yield return option;
        }
        else if (p is not { God: Patron.Morbius, Stage: 0 })
            yield return Option(ShrineAction.Work, p.Stage == 2 ? "nine-try" : "nine-act");

        if (p.Carrying && p.Table != null)
            yield return Option(ShrineAction.Abandon, "nine-table-clear");
        else if (p.Carrying && p.Load == null)
            yield return Option(ShrineAction.Cancel, "nine-drop");
        if (!p.Reserve && !p.Vow.Merits.Contains(Merit.Aid) && !People().Skip(1).Any() &&
            OnProject(v.Shrine, out _) && _election.Phase != ElectionPhase.Closed)
            yield return Option(ShrineAction.Reserve, "nine-reserve");
    }

    private void HandleShrine(Entity<NineShrineComponent> site, ref ShrineRequest args)
    {
        var user = args.Actor;
        if (_ticker.RunLevel != GameRunLevel.InRound || !_worshippers.TryGetValue(user, out var view) ||
            view.Shrine != site.Owner || !AtShrine(user, view) || view.Next > Now)
            return;
        RefreshInvitations(user, view);
        var action = args.Action;
        var p = CurrentVow(user);
        if (action == ShrineAction.Read || action != ShrineAction.Browse && args.Version != view.Version)
        {
            ShowShrine(user, view);
            return;
        }
        view.Next = Now + TimeSpan.FromMilliseconds(140);
        if (action == ShrineAction.Browse && args.Page is >= 0 and < 9)
        {
            view.Reset();
            view.Page = (Patron) args.Page;
        }
        else if (args.Page == (int) view.Page && view.Prompt == null &&
            action is ShrineAction.JoinGuard or ShrineAction.JoinTable or ShrineAction.EatLate)
        {
            view.Version++;
            var accepted = action switch
            {
                ShrineAction.JoinGuard => view.Guard != null && JoinWatch(view.Guard, user, site.Owner),
                ShrineAction.JoinTable => view.Table != null && JoinTable(view.Table, user, site.Owner),
                _ => view.Late != null && EatLate(site.Owner, user),
            };
            if (!accepted)
                _popup.PopupEntity(Loc.GetString("nine-unmet"), user, user);
        }
        else if (args.Page == (int) view.Page && Options(p, view).Any(o => o.Action == action))
        {
            view.Version++;
            var ok = true;
            switch (action)
            {
                case ShrineAction.Bind when p == null:
                    ok = Swear(user, view.Page) != null;
                    break;
                case ShrineAction.Bind or ShrineAction.Work or ShrineAction.Reserve or ShrineAction.Reissue
                    or ShrineAction.Abandon or ShrineAction.SupplyFood
                    or ShrineAction.DelayLens or ShrineAction.WardLens or ShrineAction.ShareLens
                    or ShrineAction.RepairKits or ShrineAction.ReliefClamps
                    or ShrineAction.MarkFruit or ShrineAction.SeedFund or ShrineAction.FieldKitchen:
                    view.Prompt = action;
                    view.Item = _hands.GetActiveItem(user);
                    if (action is ShrineAction.DelayLens or ShrineAction.WardLens or ShrineAction.ShareLens)
                        view.LensTargets = LensTargets(action);
                    break;
                case ShrineAction.StrikeLeft or ShrineAction.StrikeCenter or ShrineAction.StrikeRight:
                    ok = StrikeBracket(p!, site.Owner, action);
                    break;
                case ShrineAction.TraceTool or ShrineAction.TraceSeal:
                    ok = MemorialAction(p!, site.Owner, action);
                    break;
                case ShrineAction.WriteA or ShrineAction.WriteB or ShrineAction.WriteC or ShrineAction.WriteD
                    or ShrineAction.Warn or ShrineAction.Toll:
                    view.Prompt = action;
                    view.Item = _hands.GetActiveItem(user);
                    if (action is ShrineAction.Toll or ShrineAction.Warn)
                        view.RiteBenefit = RiteEffect(p!, site.Owner, action);
                    break;
                case ShrineAction.Invoke:
                    view.Plan = PreviewMiracle(p!, site.Owner);
                    if (view.Plan != null)
                        view.Prompt = action;
                    else
                        ok = false;
                    break;
                case ShrineAction.Cancel:
                    if (view.Prompt == null && p != null)
                        DropLoad(p);
                    view.Reset();
                    break;
                case ShrineAction.Confirm:
                    ok = Confirm(user, p, view);
                    view.Reset();
                    break;
                case ShrineAction.SignA or ShrineAction.SignB or ShrineAction.SignC:
                    ok = ResolveSeal(p!, site.Owner, action);
                    break;
                case ShrineAction.Consent or ShrineAction.Withdraw:
                    SetConsent(p!, action == ShrineAction.Consent);
                    break;
            }
            if (!ok)
                _popup.PopupEntity(Loc.GetString("nine-unmet"), user, user);
        }
        ShowShrine(user, view);
    }

    private bool Confirm(EntityUid user, Pilgrim? p, ShrineView view)
    {
        if (view.Prompt == ShrineAction.Bind)
            return Swear(user, view.Page) != null;
        if (p == null || p.God != view.Page)
            return false;
        if (view.Prompt == ShrineAction.Invoke)
            return view.Plan is { } plan && InvokeAt(p, plan);
        if (view.Prompt == ShrineAction.Reissue)
            return Reissue(p, view.Shrine);
        if (view.Prompt == ShrineAction.Abandon && (p.Load != null || p.Table != null && p.Carrying))
        {
            DropLoad(p);
            return true;
        }
        if (view.Prompt == ShrineAction.Work && p.Load != null)
            return DoDeed(p, view.Shrine);
        if (view.Item != _hands.GetActiveItem(user))
            return false;
        if (view.Prompt is ShrineAction.DelayLens or ShrineAction.WardLens or ShrineAction.ShareLens)
            return view.LensTargets == LensTargets(view.Prompt.Value) && DedicateLens(p, view.Shrine, view.Prompt.Value);
        if (view.Prompt is ShrineAction.RepairKits or ShrineAction.ReliefClamps)
            return SmithTrial(p, view.Shrine, view.Prompt.Value);
        if (view.Prompt is ShrineAction.MarkFruit or ShrineAction.SeedFund or ShrineAction.FieldKitchen)
            return HarvestAction(p, view.Shrine, view.Prompt.Value);
        if (view.Prompt is ShrineAction.WriteA or ShrineAction.WriteB or ShrineAction.WriteC or ShrineAction.WriteD)
            return MemorialAction(p, view.Shrine, view.Prompt.Value);
        if (view.Prompt is ShrineAction.Toll or ShrineAction.Warn)
            return view.RiteBenefit == RiteEffect(p, view.Shrine, view.Prompt.Value) &&
                MemorialAction(p, view.Shrine, view.Prompt.Value);
        if (view.Prompt == ShrineAction.SupplyFood)
            return p is { God: Patron.Nexar, Stage: 2 } && DoDeed(p, view.Shrine, toProject: true);
        if (view.Prompt == ShrineAction.Reserve)
        {
            if (p.Reserve || People().Skip(1).Any() || !OnProject(view.Shrine, out var project) ||
                _election.Phase == ElectionPhase.Closed || !Offer(p, Supply.Planks, 4))
                return false;
            p.Reserve = true;
            p.Vow.Merits.Add(Merit.Aid);
            project!.Expansion++;
            Changed(project, user);
            return true;
        }
        return view.Prompt == ShrineAction.Work && DoDeed(p, view.Shrine);
    }

    private void ShowShrine(EntityUid user, ShrineView view)
    {
        var p = CurrentVow(user);
        RefreshInvitations(user, view);
        if (view.LensTargets is { } preview && view.Prompt is { } action && preview != LensTargets(action))
        {
            // The last eligible focus can be sealed while a donation prompt is open.
            view.Reset();
            _popup.PopupEntity(Loc.GetString("nine-lens-changed"), user, user);
        }
        var page = view.Page;
        var current = p?.God == page;
        var details = new List<string>();
        var caption = Loc.GetString("nine-heading", ("god", GodName(page)),
            ("oath", p == null ? Loc.GetString("nine-none") : GodName(p.God)));
        var task = current ? StepText(p!) : Scripture(page, "step-0");
        if (view.Prompt == ShrineAction.Bind)
            task = Loc.GetString("nine-switch", ("god", GodName(page)));
        else if (view.Prompt == ShrineAction.Invoke && view.Plan != null)
            task = Loc.GetString("nine-final", ("target", view.Plan.Description), ("gift", Scripture(page, "gift")));
        else if (view.Prompt == ShrineAction.Reserve)
            task = Loc.GetString("nine-reserve-confirm");
        else if (view.Prompt == ShrineAction.Reissue)
            task = Loc.GetString("nine-reissue-check");
        else if (view.Prompt == ShrineAction.Abandon)
            task = Loc.GetString(p?.Table != null ? "nine-table-clear-check" :
                p?.Load?.Escort == true ? "nine-escort-abandon" : "nine-abandon-check");
        else if (p?.Inquiry is { } m && view.Prompt is ShrineAction.WriteA or ShrineAction.WriteB or
                     ShrineAction.WriteC or ShrineAction.WriteD or ShrineAction.Toll or ShrineAction.Warn)
            task = MemorialQuestion(p, m, view.Prompt.Value, view.Shrine, view.RiteBenefit);
        else if (p != null && view.Prompt is ShrineAction.DelayLens or ShrineAction.WardLens or ShrineAction.ShareLens)
            task = LensQuestion(view.Prompt.Value, p);
        else if (view.Prompt == ShrineAction.Work && p?.God == Patron.Magnus)
            task = Loc.GetString("nine-report-confirm", ("report", ForecastText()));
        else if (p != null && view.Prompt is ShrineAction.RepairKits or ShrineAction.ReliefClamps)
            task = SmithQuestion(p, view.Prompt.Value, view.Shrine);
        else if (view.Prompt == ShrineAction.Work && p is { God: Patron.Pirks })
            task = Loc.GetString(p.Stage == 1 ? "nine-smith-coal-confirm" :
                p.Carrying ? "nine-smith-wood-confirm" : "nine-smith-metal-confirm");
        else if (view.Prompt is ShrineAction.MarkFruit or ShrineAction.SeedFund or ShrineAction.FieldKitchen)
            task = p != null && view.Prompt != ShrineAction.MarkFruit && _terraDonors.Contains(p.Vow.Account)
                ? Loc.GetString("nine-crop-repeat") : CultivationQuestion(view.Prompt.Value, view.Shrine);
        else if (view.Prompt == ShrineAction.SupplyFood)
            task = Loc.GetString("nine-table-confirm");
        else if (view.Prompt == ShrineAction.Work && p is { God: Patron.Nexar, Stage: 2 })
            task = Loc.GetString("nine-late-confirm");
        else if (view.Prompt == ShrineAction.Work && p is { God: Patron.Valtor, Stage: 0 or 2 })
            task = Loc.GetString("nine-watch-confirm", ("task", task));
        else if (view.Prompt == ShrineAction.Work)
            task = p?.Load != null ? Loc.GetString(p.Load.Escort ? "nine-escort-check" : "nine-load-check") :
                Loc.GetString("nine-check", ("task", task));

        if (current && p != null)
        {
            if (Puzzle(p) && (p.Table == null || !SharedCount(p.Table)))
                details.Add(Loc.GetString(p.God == Patron.Zaigo ? "nine-fake" : "nine-sum",
                    ("a", p.Number), ("b", p.Right)));
            if (p.Load is { Escort: false } order)
            {
                if (view.Shrine != p.Origin && Present(p.Origin))
                {
                    var routes = RoutesFrom(user);
                    var path = routes.To(_transform.GetMapCoordinates(p.Origin));
                    details.Add(Loc.GetString("nine-return-path", ("route", DirectionsTo(routes.Origin, path))));
                }
                if (Present(order.Item) && order.RecallAt > Now)
                    details.Add(Loc.GetString("nine-reissue-wait", ("seconds", Left(order.RecallAt))));
                else
                    details.Add(Loc.GetString("nine-reissue-ready"));
            }
            if (p.Stage == 2)
                details.Add(Loc.GetString("nine-price"));
            if (p.Blessing)
                details.Add(Loc.GetString("nine-blessed"));
            details.Add(Score(p));
        }
        else
        {
            details.Add(Scripture(page, "step-1"));
            details.Add(Loc.GetString("nine-sacrifice", ("trial", Scripture(page, "step-2"))));
        }

        if (page == Patron.Magnus && _published)
            details.Insert(0, ObservatoryReport(user));
        if (page == Patron.Morbius && _inscriptions.TryGetValue(view.Shrine, out var names))
        {
            var (warning, diversions) = WarningReserves;
            details.Add(Loc.GetString("nine-bells-ready", ("seconds", warning), ("waves", diversions)));
            details.Add(Loc.GetString("nine-inscribed"));
            details.AddRange(names.TakeLast(3).Reverse());
        }
        details.Add(Scripture(page, "gift"));
        details.Add(Loc.GetString("nine-rules"));
        _rescueUi.ServerSendUiMessage(view.Shrine, Oaths, new ShrineReport((int) page, view.Version,
            caption, ElectionStatus(), task, details.ToArray(), Options(p, view).ToArray(),
            current && p?.Load != null ? DeliveryReport(p, view.Shrine) : null, Invitations(user, view).ToArray()), user);
    }
}
