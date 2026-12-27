using System.Linq;
using Content.Server.GameTicking;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    internal sealed class Observation(Disaster first, Disaster second, bool beforeFall, bool archive)
    {
        public readonly Disaster First = first;
        public readonly Disaster Second = second;
        public readonly bool BeforeFall = beforeFall;
        public readonly bool Archive = archive;
        public readonly Disaster[] Choices = new Disaster[3];
        public bool Identified;
        public EntityUid Source;
        public TimeSpan LocalAt;
        public Disaster Answer => Identified ? Second : First;
    }

    private readonly HashSet<NetUserId> _lensDonors = new();
    private bool _published;
    private TimeSpan _nextPublication;
    private int _starReports;
    private int _fieldReports;
    private int _lensesShared;

    private void InitializeObservations()
    {
        SubscribeLocalEvent<LastBellStationComponent, GetVerbsEvent<AlternativeVerb>>(ReportFromField);
    }

    private void ResetObservations()
    {
        _published = false;
        _nextPublication = default;
        _lensDonors.Clear();
        _starReports = _fieldReports = _lensesShared = 0;
        _delays.Clear();
        _wards.Clear();
        _delaysUsed = _wardsUsed = 0;
    }

    private void ObservationSummary(RoundEndTextAppendEvent args)
    {
        if (_starReports > 0)
            args.AddLine(Loc.GetString("nine-observation-results", ("reports", _starReports), ("field", _fieldReports),
                ("delays", _delaysUsed), ("wards", _wardsUsed), ("lenses", _lensesShared)));
    }

    private Observation NewObservation()
    {
        PrepareOmens();
        // Keep the two clues stable even if the barrier falls or a group closes a focus mid-journey.
        var live = _fronts.Where(f => !f.Done).OrderBy(f => f.Next).Select(f => f.Kind).Distinct().ToArray();
        var pool = _fallen ? live : _omens.ToArray();
        if (pool.Length == 0)
            pool = _fronts.Select(f => f.Kind).Distinct().ToArray();
        if (pool.Length == 0)
            pool = Enum.GetValues<Disaster>();
        var first = _fallen && live.Length > 0 ? 0 : _random.Next(pool.Length);
        var chart = new Observation(pool[first], pool[(first + 1) % pool.Length], !_fallen, _fallen && live.Length == 0);
        DrawSigns(chart);
        return chart;
    }

    private void DrawSigns(Observation chart)
    {
        var pool = Enum.GetValues<Disaster>().Where(x => x != chart.Answer).ToList();
        var answer = _random.Next(3);
        for (var i = 0; i < 3; i++)
        {
            if (i == answer)
            {
                chart.Choices[i] = chart.Answer;
                continue;
            }
            var choice = _random.Next(pool.Count);
            chart.Choices[i] = pool[choice];
            pool.RemoveAt(choice);
        }
    }

    private bool ChartDestination(Observation chart, EntityUid site, bool guiding = false)
    {
        if (!Present(chart.Source))
            return true;
        var origin = _transform.GetMapCoordinates(chart.Source);
        if (HasDestination(origin))
            return Beyond(origin, site, 12);
        return site == chart.Source && (guiding || Now >= chart.LocalAt);
    }

    private string ObservationText(Pilgrim p, Observation chart)
    {
        if (p.Stage == 2)
            return Scripture(p.God, "step-2");

        var text = p.Stage == 1 ? Scripture(p.God, "step-1") :
            Loc.GetString(chart.Identified ? "nine-observation-remedy" : "nine-observation-sign",
                ("clue", Loc.GetString(Names[(int) chart.Answer] + "-omen")));
        // Keep a ticking forecast out of the action list. Changing a button note rebuilds its control.
        if (p.Stage == 1 && !_published)
            text += "\n" + ForecastText();
        if (p.Stage == 0 && (chart.Archive || chart.BeforeFall && _fallen ||
            !chart.BeforeFall && !_fronts.Any(f => !f.Done && f.Kind == chart.Answer)))
            text = Loc.GetString("nine-observation-archive", ("task", text));
        if (!Present(chart.Source))
            return text;
        var route = RoutesFrom(p.User);
        var origin = _transform.GetMapCoordinates(chart.Source);
        var destination = Actors<NineShrineComponent>().Where(s => Present(s.Uid) && Beyond(origin, s.Uid, 12))
            .Select(s => route.To(_transform.GetMapCoordinates(s.Uid))).OfType<RescueRoutes.Route>()
            .OrderBy(r => r.Cost).FirstOrDefault();
        var way = HasDestination(origin)
            ? Loc.GetString("nine-observation-route", ("route", DirectionsTo(route.Origin,
                destination.Waypoint.MapId == Robust.Shared.Map.MapId.Nullspace ? null : destination)))
            : Loc.GetString("nine-observation-local", ("seconds", Left(chart.LocalAt)),
                ("route", DirectionsTo(route.Origin, route.To(origin))));
        return text + "\n" + way;
    }

    private IEnumerable<ShrineOption> ObservationOptions(Pilgrim p, Observation chart, EntityUid site)
    {
        if (p.Stage < 2 && !ChartDestination(chart, site))
            yield break;
        if (p.Stage == 0)
        {
            for (var i = 0; i < 3; i++)
            {
                var choice = chart.Choices[i];
                var description = chart.Identified ? Loc.GetString("nine-remedy-" + choice) :
                    Loc.GetString("nine-signature-" + choice);
                var label = chart.Identified ? Loc.GetString("nine-method-" + choice) : Title(choice);
                yield return new ShrineOption((ShrineAction) ((int) ShrineAction.SignA + i), label, description);
            }
            yield break;
        }
        if (p.Stage == 1)
        {
            yield return new ShrineOption(ShrineAction.Work, Loc.GetString("nine-report"));
            yield break;
        }
        if (_lensDonors.Contains(p.Vow.Account))
        {
            yield return new ShrineOption(ShrineAction.DelayLens, Loc.GetString("nine-try"),
                Loc.GetString("nine-lens-repeat"));
            yield break;
        }
        if (AvailableLens(p.User) != null)
            yield return new ShrineOption(ShrineAction.ShareLens, Loc.GetString("nine-lens-share"),
                Loc.GetString("nine-lens-artifact"));
        else
        {
            yield return new ShrineOption(ShrineAction.DelayLens, Loc.GetString("nine-lens-delay"),
                LensBenefit(false));
            yield return new ShrineOption(ShrineAction.WardLens, Loc.GetString("nine-lens-ward"),
                LensBenefit(true));
        }
    }

    private bool ReadSign(Pilgrim p, EntityUid site, ShrineAction action)
    {
        var index = (int) action - (int) ShrineAction.SignA;
        if (index is < 0 or > 2 || p is not { God: Patron.Magnus, Stage: 0, Chart: { } chart } ||
            CurrentVow(p.User) != p || !HasComp<NineShrineComponent>(site) || !Reach(p.User, site) ||
            !ChartDestination(chart, site))
            return false;
        if (chart.Choices[index] != chart.Answer)
        {
            DrawSigns(chart);
            Notice(p, Loc.GetString("nine-observation-retry"));
            return true;
        }

        chart.Source = site;
        chart.LocalAt = Now + Seconds(30);
        Notice(p, Loc.GetString("nine-observation-correct", ("name", Title(chart.Answer)),
            ("hint", Hint(chart.Answer))));
        if (!chart.Identified)
        {
            chart.Identified = true;
            DrawSigns(chart);
            _audio.PlayPvs(new SoundPathSpecifier("/Audio/Imperial/Medieval/soft_bell_ding.ogg"), site);
            Notice(p, ObservationText(p, chart));
        }
        else
            CompleteDeed(p, site);
        return true;
    }

    private void ReportFromField(Entity<LastBellStationComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !_stations.ContainsKey(ent.Owner) ||
            CurrentVow(args.User) is not { God: Patron.Magnus, Stage: 1 } p)
            return;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("nine-report-field"),
            Act = () => PublishChart(p, ent.Owner),
        });
    }

    internal bool PublishChart(Pilgrim p, EntityUid site)
    {
        if (p is not { God: Patron.Magnus, Stage: 1, Chart: { } chart } || CurrentVow(p.User) != p ||
            !Reach(p.User, site))
            return false;
        if (_stations.TryGetValue(site, out var focus) && !focus.Done)
            _fieldReports++;
        else if (!HasComp<NineShrineComponent>(site) || !ChartDestination(chart, site))
            return false;
        chart.Source = default;
        _starReports++;
        _published = true;
        if (_starReports == 1 || _nextPublication <= Now)
        {
            PublicForecast();
            _nextPublication = Now + Seconds(60);
        }
        else
            Notice(p, Loc.GetString("nine-report-saved"));
        CompleteDeed(p, site);
        return true;
    }

    private Legend? AvailableLens(EntityUid user) =>
        HeldLegend(user) is { Stage: LegendStage.Personal, Kind.Power: LegendPower.Lens } lens ? lens : null;

    private (bool Delay, bool Ward) LensTargets(ShrineAction action) =>
        (action != ShrineAction.WardLens && LensTarget(false), action != ShrineAction.DelayLens && LensTarget(true));

    private string LensBenefit(bool ward)
    {
        if (!LensTarget(ward))
            return Loc.GetString(ward ? "nine-lens-calm" : "nine-lens-loaf");
        return Loc.GetString(ward ? "nine-lens-ward-effect" : "nine-lens-delay-effect");
    }

    private string LensQuestion(ShrineAction action, Pilgrim p)
    {
        if (_lensDonors.Contains(p.Vow.Account))
            return Loc.GetString("nine-lens-repeat");
        if (action == ShrineAction.ShareLens)
            return Loc.GetString("nine-lens-both", ("first", LensBenefit(false)), ("second", LensBenefit(true)));
        return Loc.GetString("nine-lens-confirm", ("effect", LensBenefit(action == ShrineAction.WardLens)));
    }

    internal bool DedicateLens(Pilgrim p, EntityUid site, ShrineAction action)
    {
        if (p is not { God: Patron.Magnus, Stage: 2, Chart: not null } || p.Vow.Passed ||
            CurrentVow(p.User) != p || !Reach(p.User, site) || !HasComp<NineShrineComponent>(site))
            return false;
        var shared = action == ShrineAction.ShareLens;
        var first = !_lensDonors.Contains(p.Vow.Account);
        if (shared)
        {
            if (!first || AvailableLens(p.User) is not { } lens)
                return false;
            // Spend only the single-use power. Preserve the underlying artefact and its abilities.
            lens.Stage = LegendStage.Spent;
            lens.Gift = Loc.GetString("nine-lens-offered");
            lens.Contributors.Add(FormattedMessage.EscapeText(MetaData(p.User).EntityName));
            lens.Revision++;
            _lensesShared++;
        }
        else if (action is not (ShrineAction.DelayLens or ShrineAction.WardLens) || !Offer(p, Supply.Crystal))
            return false;
        if (_lensDonors.Add(p.Vow.Account))
        {
            if (shared || action == ShrineAction.DelayLens)
                StoreLens(p, site, false);
            if (shared || action == ShrineAction.WardLens)
                StoreLens(p, site, true);
        }
        else
            Notice(p, Loc.GetString("nine-lens-repeat"));
        p.Chart = null;
        FinishDeed(p, site);
        return true;
    }
}
