using System.Linq;
using Robust.Shared.Map;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private readonly Queue<EntityCoordinates> _delays = new();
    private readonly Queue<EntityCoordinates> _wards = new();
    private int _delaysUsed;
    private int _wardsUsed;
    internal (int Delays, int Wards, int Delayed, int Protected) LensStock =>
        (_delays.Count, _wards.Count, _delaysUsed, _wardsUsed);

    // A shifted focus returns home after its current impact. Its next impact is at home,
    // even while the temporary site is still lit.
    private Site NextSite(Focus f) => f.Until != default && f.Site != f.Home ? f.Home : f.Site;

    private bool Upcoming(Focus f) => !f.Done && f.Waves < DisasterPlan.Waves(f.Kind) &&
        Present(NextSite(f).Position.EntityId);

    private IEnumerable<Focus> Predictions() => _fronts.Where(Upcoming).OrderBy(f => f.Next).Take(2);

    private string Prediction(Focus f) => Loc.GetString("nine-forecast", ("kind", Title(f.Kind)),
        ("place", Coordinates(NextSite(f).Position)), ("seconds", Left(f.Next)));

    internal string ForecastText()
    {
        if (!_fallen)
        {
            PrepareOmens();
            return Loc.GetString("nine-omens", ("list", string.Join(", ", _omens.Select(Title))));
        }
        var events = Predictions().Select(Prediction).ToArray();
        if (events.Length != 0)
            return string.Join("\n", events);
        var current = _fronts.Where(f => !f.Done && f.Until > Now && Present(f.Site.Position.EntityId))
            .Select(Status).ToArray();
        return current.Length == 0 ? Loc.GetString("nine-report-calm") :
            Loc.GetString("nine-report-final", ("active", string.Join("\n", current)));
    }

    private void PublicForecast()
    {
        if (!_fallen)
            _omensAnnounced = true;
        Announce(Loc.GetString("nine-report-published", ("report", ForecastText())));
    }

    internal string ObservatoryReport(EntityUid user)
    {
        var lines = new List<string> { ForecastText() };
        if (!_fallen)
        {
            foreach (var kind in _omens)
                lines.Add(Loc.GetString("nine-report-plan", ("name", Title(kind)), ("hint", Hint(kind))));
        }
        else
        {
            var routes = RoutesFrom(user);
            foreach (var f in Predictions())
            {
                var place = _transform.ToMapCoordinates(NextSite(f).Position);
                lines.Add(Loc.GetString("nine-report-way", ("name", Title(f.Kind)),
                    ("route", DirectionsTo(routes.Origin, routes.To(place))), ("hint", Hint(f.Kind))));
            }
            foreach (var f in _fronts.Where(f => !f.Done && f.WardUntil > Now))
                lines.Add(WardStatus(f));
        }
        if (_delays.Count + _wards.Count > 0)
            lines.Add(Loc.GetString("nine-report-stock", ("delays", _delays.Count), ("wards", _wards.Count)));
        return string.Join("\n", lines);
    }

    private void ReadReport(EntityUid user)
    {
        if (_published && Living(user))
            TellGuest(user, ObservatoryReport(user));
    }

    private bool LensTarget(bool ward) => !_fallen || _fronts.Any(f => Upcoming(f) &&
        (ward ? f.Kind != Disaster.Blight : !f.Delayed || f.Waves + 1 < DisasterPlan.Waves(f.Kind)));

    private void StoreLens(Pilgrim p, EntityUid site, bool ward)
    {
        var at = Transform(site).Coordinates;
        Notice(p, LensBenefit(ward));
        if (!LensTarget(ward))
        {
            SalvageLens(at, ward);
            return;
        }
        (ward ? _wards : _delays).Enqueue(at);
        DispatchLenses();
    }

    private void SalvageLens(EntityCoordinates at, bool ward)
    {
        if (ward)
            SingleDressing(at);
        else
            Spawn("MedievalFoodBreadRye", at);
    }

    private void ReturnLenses(bool ward)
    {
        var stores = ward ? _wards : _delays;
        while (stores.TryDequeue(out var position))
            if (Present(position.EntityId))
                SalvageLens(position, ward);
    }

    private void PostponeImpact(Focus f, TimeSpan until)
    {
        f.Next = until;
        if (until - Now > Seconds(20 + _earlyWarning))
            f.Warned = false;
    }

    private void DispatchLenses()
    {
        if (!_fallen || _delays.Count + _wards.Count == 0)
            return;
        if (_wards.Count > 0 && !LensTarget(true))
            ReturnLenses(true);
        if (_delays.Count == 0)
            return;

        if (!LensTarget(false))
        {
            ReturnLenses(false);
            return;
        }

        // Each impact can be moved only once by the public reserve. Keep the original
        // spacing of the first warnings, including on maps with several simultaneous sites.
        foreach (var f in _fronts.Where(f => Upcoming(f) && !f.Delayed).OrderBy(f => f.Next))
        {
            if (!_delays.TryDequeue(out _))
                break;
            _delaysUsed++;
            f.Delayed = true;
            var old = f.Next;
            PostponeImpact(f, old + Seconds(30));
            if (f.Waves == 0)
            {
                var previous = f.Next;
                foreach (var other in _fronts.Where(other => other != f && other.Waves == 0 &&
                    !other.Done && other.Next >= old).OrderBy(other => other.Next))
                {
                    if (other.Next < previous + Seconds(30))
                        PostponeImpact(other, previous + Seconds(30));
                    previous = other.Next;
                }
            }
            Announce(Loc.GetString("nine-delay-used", ("report", Prediction(f))));
        }
    }

    private void OpenWard(Focus f)
    {
        if (f.Kind == Disaster.Blight || f.Stations.Count != 3 || !_wards.TryDequeue(out _))
            return;

        _wardsUsed++;
        f.WardUntil = Now + Seconds(Math.Min(45, DisasterPlan.Duration(f.Kind)));
        for (var i = 0; i <= 2; i += 2)
            f.WardLights.Add(Spawn("MedievalGateDoorLight", Transform(f.Stations[i]).Coordinates));
        Announce(WardStatus(f));
    }

    private void CloseWard(Focus f)
    {
        f.WardUntil = default;
        foreach (var light in f.WardLights)
            if (Present(light))
                QueueDel(light);
        f.WardLights.Clear();
    }

    private string WardStatus(Focus f) => Loc.GetString("nine-ward-active", ("name", Title(f.Kind)),
        ("place", Coordinates(f.Site.Position)), ("seconds", Left(f.WardUntil)));

    private bool InsideWard(Focus f, EntityUid user) =>
        !f.Done && f.WardUntil > Now && f.Stations.Count == 3 &&
        (InReach(user, f.Stations[0], 2) || InReach(user, f.Stations[2], 2));

    private bool WardBlocks(EntityUid user, EntityUid attacker) =>
        HasComp<LastBellThreatComponent>(attacker) && Account(attacker) == null && Account(user) != null &&
        _fronts.Any(f => InsideWard(f, user) && f.Pack.Contains(attacker));
}
