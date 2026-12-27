using System.Linq;
using Content.Server.Botany.Components;
using Content.Server.Light.Components;
using Content.Server.MagicSpellcraft.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Eye.Blinding.Systems;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class LastBellExposureComponent : Component
{
    internal Disaster Kind;
    internal float Speed;
}

public sealed partial class LastBellsSystem
{
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;
    [Dependency] private readonly BlurryVisionSystem _vision = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    private readonly Dictionary<EntityUid, Disaster> _affected = new();

    private void InitializeEffects()
    {
        SubscribeLocalEvent<LastBellExposureComponent, RefreshMovementSpeedModifiersEvent>(
            (_, comp, ev) => ev.ModifySpeed(comp.Speed));
        SubscribeLocalEvent<LastBellExposureComponent, GetBlurEvent>((_, comp, ev) =>
        {
            if (comp.Kind == Disaster.Night)
                ev.Blur += 2.5f;
        });
        SubscribeLocalEvent<LastBellExposureComponent, ManaNaturalRecoveryEvent>(
            (EntityUid _, LastBellExposureComponent comp, ref ManaNaturalRecoveryEvent ev) =>
            {
                if (comp.Kind == Disaster.Storm)
                    ev.Multiplier = 0;
            });
    }

    private bool LivingThreat(EntityUid uid) => Present(uid) && HasComp<MobStateComponent>(uid) && !_mobs.IsDead(uid);

    private void Recall(Focus f)
    {
        foreach (var mob in f.Pack)
            if (LivingThreat(mob) && !_players.TryGetSessionByEntity(mob, out _))
                QueueDel(mob);
        f.Pack.Clear();
    }

    private void Strike(Focus f)
    {
        if (f.Kind == Disaster.Quake)
        {
            // Fallen stones narrow the road without sealing a passage or damaging buildings.
            foreach (var dir in Directions)
            {
                var cell = f.Site.Position.Offset(dir * 2);
                if (Open(cell))
                    f.Signs.Add(Spawn("MedievalLastBellRubble", cell));
            }
        }

        if (!DisasterPlan.Combat(f.Kind) || _population <= 0)
            return;
        var count = _population < 6 ? 1 : _population < 20 ? 2 : 3;
        if (f.Kind == Disaster.Knell && _projects.Any(p => p.Kind == RescueKind.Sun && Outer(p) &&
            p.Center.ToMap(EntityManager, _transform).InRange(f.Site.Position.ToMap(EntityManager, _transform), 48)))
            count = Math.Max(1, count - 1);
        foreach (var direction in Directions)
        {
            var cell = f.Site.Position.Offset(direction * 5);
            if (!Open(cell) || People().Any(u => _transform.GetMapCoordinates(u).InRange(cell.ToMap(EntityManager, _transform), 3)))
                continue;
            var mob = Spawn(f.Kind == Disaster.Hunt ? "MedievalMobWolf" : "MedievalMobSkeletWeak", cell);
            EnsureComp<LastBellThreatComponent>(mob);
            f.Pack.Add(mob);
            if (f.Pack.Count >= count)
                break;
        }
    }

    private void Affect(Focus f, EntityUid[] people, Dictionary<EntityUid, Disaster> effects)
    {
        var pos = f.Site.Position;
        if (f.Kind == Disaster.Blight)
        {
            if (f.Site.Field is not { } field || !TryComp<PlantHolderComponent>(field, out var plant) ||
                plant.Dead || plant.Seed == null || !Actors<PlantHolderComponent>().Any(pair =>
                    pair.Uid != field && pair.Comp.Seed != null && !pair.Comp.Dead &&
                    Transform(pair.Uid).MapID == Transform(field).MapID &&
                    !_fronts.Any(other => !other.Done && other.Kind == Disaster.Blight && other.Site.Field == pair.Uid)))
            {
                Finish(f, false);
                return;
            }

            if (_projects.Any(p => p.Kind == RescueKind.Grove && Outer(p) && Near(p, field, 48)))
            {
                Finish(f, true);
                return;
            }

            // Do not touch the harvest flag, the seed, or food that was already harvested.
            if (plant.NextUpdate < Now + Seconds(2))
                plant.NextUpdate = Now + Seconds(2);
            return;
        }

        if (DisasterPlan.Combat(f.Kind))
            return;

        if (f.Kind is Disaster.Ash or Disaster.Storm)
        {
            foreach (var target in _lookup.GetEntitiesInRange(pos, 7))
            {
                if (f.Kind == Disaster.Storm && TryComp<MagicSpellcraftComponent>(target, out var bench))
                {
                    if (bench.EndTime < Now + Seconds(2))
                        bench.EndTime = Now + Seconds(2);
                }
                else if (f.Kind == Disaster.Ash && TryComp<ExpendableLightComponent>(target, out var torch) &&
                         torch.Activated && InAsh(f, target))
                    torch.StateExpiryTime = 0;
            }
        }

        if (f.Kind == Disaster.Flood && !f.Deep && Left(f.Until) <= 60)
        {
            f.Deep = true;
            Mark(f, false);
            Ring(f);
        }

        var origin = pos.ToMap(EntityManager, _transform);
        var radius = f.Kind == Disaster.Flood && !f.Deep ? 4f : 7f;
        var hit = f.LastHit <= Now;
        foreach (var uid in people)
        {
            if (!origin.InRange(_transform.GetMapCoordinates(uid), radius) ||
                !_interaction.InRangeUnobstructed(f.Stations[1], uid, radius + 1, overlapCheck: false))
                continue;
            if (InsideWard(f, uid) || Shielded(uid, f.Kind) || f.Kind == Disaster.Night && HasLight(uid))
                continue;
            if (f.Kind == Disaster.Ash)
            {
                if (!hit || !InAsh(f, uid))
                    continue;
                Hurt(uid, "Heat", 4);
                continue;
            }
            if (f.Kind == Disaster.Quake && hit && Left(f.Until) >= 44)
                Hurt(uid, "Blunt", 8);
            effects[uid] = f.Kind;
        }
        if (hit)
            f.LastHit = Now + Seconds(4);
    }

    private bool InAsh(Focus f, EntityUid target)
    {
        var origin = f.Site.Position.ToMap(EntityManager, _transform);
        var point = _transform.GetMapCoordinates(target);
        return Math.Abs(point.Position.Y - origin.Position.Y) <= 2.5f &&
            _interaction.InRangeUnobstructed(origin, point, 7.5f);
    }

    private void Hurt(EntityUid uid, string type, int amount) =>
        _damage.TryChangeDamage(uid, new DamageSpecifier(_prototypes.Index<DamageTypePrototype>(type), amount));

    private bool HasLight(EntityUid uid)
    {
        if (_hands.GetActiveItem(uid) is { } item && TryComp<PointLightComponent>(item, out var carried) && carried.Enabled)
            return true;
        foreach (var light in _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(uid), 4))
        {
            if (TryComp<PointLightComponent>(light, out var point) && point.Enabled &&
                !HasComp<LastBellStationComponent>(light) &&
                _interaction.InRangeUnobstructed(uid, light, Math.Min(point.Radius, 4), overlapCheck: false))
                return true;
        }
        return false;
    }

    private void ApplyEffects(Dictionary<EntityUid, Disaster> next)
    {
        foreach (var (uid, old) in _affected.ToArray())
        {
            if (next.TryGetValue(uid, out var kind) && old == kind)
                continue;
            _affected.Remove(uid);
            if (!Present(uid))
                continue;
            RemComp<LastBellExposureComponent>(uid);
            Refresh(uid, old);
        }
        foreach (var (uid, kind) in next)
        {
            if (!Present(uid) || !_affected.TryAdd(uid, kind))
                continue;
            var comp = EnsureComp<LastBellExposureComponent>(uid);
            comp.Kind = kind;
            comp.Speed = kind switch
            {
                Disaster.Flood => 0.55f,
                Disaster.Quake => 0.7f,
                _ => 1,
            };
            Refresh(uid, kind);
            _popup.PopupEntity(Hint(kind), uid, uid);
        }
    }

    private void Refresh(EntityUid uid, Disaster kind)
    {
        if (kind == Disaster.Night)
            _vision.UpdateBlurMagnitude(uid);
        if (kind is Disaster.Flood or Disaster.Quake)
            _movement.RefreshMovementSpeedModifiers(uid);
    }
}
