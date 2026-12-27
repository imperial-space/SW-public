using System.Linq;
using System.Numerics;
using Content.Server.Imperial.Medieval.TempInvincibility;
using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Additions;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Physics;
using Content.Shared.StepTrigger.Components;
using Content.Shared.Verbs;
using Robust.Shared.Map;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class FreePassageComponent : Component
{
    public TimeSpan Until;
}

public sealed partial class LastBellsSystem
{
    private sealed record MiraclePlan(Project Project, string Description, Focus? Front = null,
        Site? Target = null, int Wave = 0, EntityCoordinates? Roots = null, bool Delay = false);
    private sealed record Sanctuary(Patron Patron, EntityCoordinates Center, float Radius, TimeSpan Until);
    private Sanctuary? _sanctuary;
    private readonly List<EntityUid> _halos = new();
    private EntityUid _passage;
    private TimeSpan _passageConfirm;

    private static readonly Type[] FreeProtections = [typeof(ShieldOnStartupSystem), typeof(TempInvincibilitySystem)];

    private void InitializeMiracles()
    {
        SubscribeLocalEvent<MobStateComponent, BeforeDamageChangedEvent>(SanctuaryDamage, after: FreeProtections);
    }

    private void ClearMiracles()
    {
        _sanctuary = null;
        _halos.Clear();
        _passage = default;
        _passageConfirm = default;
    }

    private void FreeJourney(Entity<WaystoneComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !ent.Comp.IsEnable || ent.Comp.User != null ||
            CurrentVow(args.User) is not { God: Patron.Kreza } p || !_election.Charged(p.Vow))
            return;
        var confirm = _passage == ent.Owner && _passageConfirm > Now;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(confirm ? "nine-free-confirm" : "nine-free"),
            Act = () =>
            {
                if (CurrentVow(p.User) != p || !Reach(p.User, ent.Owner) || !_election.Charged(p.Vow) ||
                    !ent.Comp.IsEnable || ent.Comp.User != null)
                    return;
                if (!confirm)
                {
                    _passage = ent.Owner;
                    _passageConfirm = Now + Seconds(15);
                    Notice(p, Loc.GetString("nine-free-prompt", ("place", Coordinates(Transform(ent.Owner).Coordinates))));
                    return;
                }
                if (_passage != ent.Owner || _passageConfirm <= Now)
                    return;
                if (_election.TryInvoke(p.Vow, () =>
                {
                    EnsureComp<FreePassageComponent>(ent.Owner).Until = Now + Seconds(90);
                    return true;
                }))
                    Announce(Loc.GetString("nine-free-start", ("place", Coordinates(Transform(ent.Owner).Coordinates))));
            },
        });
    }

    private void TickMiracles()
    {
        if (_sanctuary == null || _sanctuary.Until > Now)
            return;
        foreach (var light in _halos)
            if (Present(light))
                QueueDel(light);
        _halos.Clear();
        _sanctuary = null;
    }

    private bool ProtectedBy(EntityUid uid, Patron god) =>
        _sanctuary is { } zone && zone.Patron == god && zone.Until > Now && Present(zone.Center.EntityId) &&
        _transform.ToMapCoordinates(zone.Center).InRange(_transform.GetMapCoordinates(uid), zone.Radius);

    private void SanctuaryDamage(EntityUid uid, MobStateComponent comp, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled || !args.Damage.AnyPositive())
            return;
        if (_sanctuary != null && ProtectedBy(uid, _sanctuary.Patron) && Account(uid) != null)
        {
            switch (_sanctuary.Patron)
            {
                case Patron.Soma when _mobs.IsCritical(uid):
                case Patron.Valtor when (args.Origin is not { } attacker || Account(attacker) == null) &&
                    args.Damage.DamageDict.Keys.All(key => key is "Piercing" or "Slash" or "Blunt"):
                case Patron.Morbius when args.Origin is { } mob && HasComp<LastBellThreatComponent>(mob):
                    args.Cancelled = true;
                    return;
            }
        }
        // A persistent shield always takes precedence over a traveller's single charge.
        if (args.Origin is { } source && (WardBlocks(uid, source) || LegendBlocks(uid, source) || CoverBlow(uid, source)))
            args.Cancelled = true;
    }

    private void BlessArea(Patron god, EntityCoordinates pos, int radius, int seconds)
    {
        _sanctuary = new Sanctuary(god, pos, radius, seconds > 0 ? Now + Seconds(seconds) : TimeSpan.MaxValue);
        for (var i = 0; i < 24; i++)
        {
            var a = MathF.Tau * i / 24;
            var at = pos.Offset(new Vector2(MathF.Round(MathF.Cos(a) * radius), MathF.Round(MathF.Sin(a) * radius)));
            if (Open(at))
                _halos.Add(Spawn("MedievalVotiveTrail", at));
        }
    }

    private string Coordinates(EntityCoordinates pos) => Loc.GetString("nine-location",
        ("x", (int) MathF.Floor(pos.X)), ("y", (int) MathF.Floor(pos.Y)));

    private bool Unoccupied(Site site) => Present(site.Position.EntityId) && Safe(site.Position) &&
        !Survivors().Any(uid => _transform.ToMapCoordinates(site.Position).InRange(_transform.GetMapCoordinates(uid), 10)) &&
        !_fronts.Any(f => !f.Done && _transform.ToMapCoordinates(f.Site.Position)
            .InRange(_transform.ToMapCoordinates(site.Position), 21));

    private MiraclePlan? PreviewMiracle(Pilgrim p, EntityUid site)
    {
        if (!_election.Charged(p.Vow) || !OnProject(site, out var project) || project == null)
            return null;
        var place = Location(project);
        var nearby = _fronts.Where(f => !f.Done && f.Site.Position.EntityId == project.Center.EntityId)
            .OrderBy(f => Vector2.DistanceSquared(project.Center.Position, f.Site.Position.Position)).ToArray();
        if (p.God == Patron.Terra)
        {
            var root = nearby.FirstOrDefault(f => f.Kind is Disaster.Flood or Disaster.Quake)?.Site.Position
                       ?? project.Center;
            return new MiraclePlan(project, Loc.GetString("nine-roots", ("site", place),
                ("point", Coordinates(root))), Roots: root);
        }
        var combat = nearby.FirstOrDefault(f => f.Until > Now && DisasterPlan.Combat(f.Kind) &&
            (p.God != Patron.Morbius || f.Kind == Disaster.Knell) &&
            f.Pack.Any(u => LivingThreat(u) && Account(u) == null));
        if (p.God is Patron.Morbius or Patron.Zaigo && combat != null)
            return new MiraclePlan(project, Loc.GetString("nine-wave", ("kind", Title(combat.Kind)),
                ("place", Coordinates(combat.Site.Position))), combat, Wave: combat.Waves);

        if (p.God == Patron.Magnus && Present(_surfaceBarrier))
        {
            var shift = nearby.FirstOrDefault(f => f.Until == default && !f.Warned && Left(f.Next) > 20 &&
                f.Kind is not (Disaster.Blight or Disaster.Flood));
            if (shift != null)
            {
                var target = FindSites(_surfaceBarrier, new Random(_random.Next()))
                    .FirstOrDefault(s => !s.Lowland && s.Field == null && Unoccupied(s));
                if (target != null)
                    return new MiraclePlan(project, Loc.GetString("nine-redirect", ("kind", Title(shift.Kind)),
                        ("old", Coordinates(shift.Site.Position)), ("place", Coordinates(target.Position))),
                        shift, target, shift.Waves);
            }
        }

        if (p.God == Patron.Zaigo && nearby.FirstOrDefault(f => f.Until == default && f.Next > Now) is { } danger)
            return new MiraclePlan(project, Loc.GetString("nine-delay", ("kind", Title(danger.Kind)),
                ("place", Coordinates(danger.Site.Position))), danger, Wave: danger.Waves, Delay: true);

        if (p.God == Patron.Nexar && project.Kind == RescueKind.Gate &&
            (!project.Live || project.Trips == 0 || project.Step != 0))
            return null;
        return new MiraclePlan(project, place);
    }

    private bool InvokeAt(Pilgrim p, MiraclePlan plan)
    {
        if (!Eligible(p.Vow) || !Reach(p.User, plan.Project.Shrine) ||
            !OnProject(plan.Project.Shrine, out var project) || project != plan.Project)
            return false;
        if (!_election.TryInvoke(p.Vow, () => ApplyMiracle(p, plan)))
            return false;
        Changed(plan.Project, p.User);
        Announce(Loc.GetString("nine-invoked", ("god", GodName(p.God)), ("target", plan.Description),
            ("gift", Scripture(p.God, "gift"))));
        return true;
    }

    private bool ApplyMiracle(Pilgrim p, MiraclePlan plan)
    {
        var pr = plan.Project;
        if (plan.Front is { } f)
        {
            if (f.Done || f.Waves != plan.Wave || !Present(f.Site.Position.EntityId))
                return false;
            if (plan.Target != null)
            {
                if (f.Until != default || f.Warned || Left(f.Next) <= 20 || !Unoccupied(plan.Target))
                    return false;
                MoveFront(f, plan.Target);
                PublicForecast();
            }
            else if (plan.Delay)
            {
                if (f.Until != default || f.Next <= Now)
                    return false;
                f.Next += Seconds(60);
                f.Warned = false;
                ClearSigns(f);
            }
            else
            {
                if (f.Until <= Now || !DisasterPlan.Combat(f.Kind) ||
                    !f.Pack.Any(u => LivingThreat(u) && Account(u) == null))
                    return false;
                Recall(f);
                f.Until = Now;
            }
            return true;
        }

        switch (p.God)
        {
            case Patron.Kreza:
                pr.Expansion += 2;
                break;
            case Patron.Terra:
                if (plan.Roots is not { } roots || !Present(roots.EntityId) || !Open(roots))
                    return false;
                GrowBridge(roots);
                BlessArea(p.God, roots, 12, 0);
                pr.Expansion += 2;
                break;
            case Patron.Pirks:
                if (pr.Reinforced || pr.Kind == RescueKind.Grove)
                    DonateClamps();
                else
                    pr.Reinforced = true;
                pr.Expansion++;
                break;
            case Patron.Soma:
                BlessArea(p.God, pr.Center, 7, 45);
                break;
            case Patron.Magnus:
                PublicForecast();
                for (var i = 0; i < 3; i++)
                    Spawn("MedievalGateDoorLight", pr.At(i));
                pr.Expansion++;
                break;
            case Patron.Morbius:
                BlessArea(p.God, pr.Center, 14, 60);
                break;
            case Patron.Zaigo:
                pr.Reinforced = true;
                pr.Expansion++;
                break;
            case Patron.Valtor:
                BlessArea(p.God, pr.Center, 8, 40);
                break;
            case Patron.Nexar:
                if (pr.Kind == RescueKind.Gate)
                {
                    if (!pr.Live || pr.Trips == 0 || pr.Step != 0)
                        return false;
                    OpenPassage(pr, 45);
                }
                else
                {
                    pr.Revelry = Now + Seconds(45);
                    if (pr.Kind is RescueKind.Sun or RescueKind.City)
                    {
                        ResetMirrors(pr);
                        pr.Missed = 0;
                        pr.Next = Now + Seconds(90);
                        UpdateLights(pr);
                    }
                }
                break;
        }
        return true;
    }

    internal void GrowBridge(EntityCoordinates origin)
    {
        // Only cover contiguous, already walkable water between two open banks.
        // Never create a tile, remove walls, open doors or bypass collision.
        foreach (var dir in Directions)
        {
            var water = new List<(EntityUid Pool, EntityCoordinates Position)>();
            for (var n = 1; n <= 12; n++)
            {
                var cell = origin.Offset(dir * n);
                if (!_turf.TryGetTileRef(cell, out var tile) || tile.Value.Tile.IsEmpty ||
                    _turf.IsTileBlocked(tile.Value, CollisionGroup.MobMask))
                    break;
                var pool = _lookup.GetEntitiesInRange(cell, 0.4f).FirstOrDefault(uid =>
                    MetaData(uid).EntityPrototype?.ID is "FloorWaterEntity" or "FloorWaterEntityNoSound" &&
                    _transform.GetMapCoordinates(uid).InRange(_transform.ToMapCoordinates(cell), 0.4f));
                if (Present(pool))
                {
                    water.Add((pool, cell));
                    continue;
                }
                if (!Open(cell))
                    break;
                if (water.Count == 0)
                    continue;
                foreach (var (uid, at) in water)
                {
                    RemComp<SpeedModifierContactsComponent>(uid);
                    RemComp<StepTriggerComponent>(uid);
                    Spawn("MedievalRootBridge", at);
                }
                return;
            }
        }
        // A dry road can also be held through a quake.
        foreach (var dir in Directions)
            for (var step = 1; step <= 3; step++)
            {
                var cell = origin.Offset(dir * step);
                if (!Open(cell))
                    break;
                Spawn("MedievalRootBridge", cell);
            }
    }

    private void MoveFront(Focus f, Site target)
    {
        foreach (var uid in f.Stations)
        {
            _stations.Remove(uid);
            if (Present(uid))
                QueueDel(uid);
        }
        f.Stations.Clear();
        ClearSigns(f);
        f.Site = target;
        PlaceStations(f);
        Mark(f, true);
    }
}
