using System.Linq;
using System.Numerics;
using Content.Shared.Imperial.Medieval.ArmorIntegrity;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Movement.Systems;
using Content.Shared.Stacks;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class LegendHobbledComponent : Component;

public sealed partial class LastBellsSystem
{
    private sealed class Power(LegendPower kind, EntityUid bearer, TimeSpan until, MapCoordinates origin)
    {
        internal readonly LegendPower Kind = kind;
        internal readonly EntityUid Bearer = bearer;
        internal readonly TimeSpan Until = until;
        internal readonly MapCoordinates Origin = origin;
        internal EntityUid Patient;
        internal readonly List<EntityUid> Lights = new();
        internal readonly List<EntityUid> Hobbled = new();
    }

    private readonly Dictionary<NetUserId, Power> _powers = new();

    private bool LegendFoe(EntityUid uid) => Present(uid) &&
        (HasComp<LastBellThreatComponent>(uid) || HasComp<RoadThreatComponent>(uid)) &&
        Account(uid) == null;

    private bool LegendBlocks(EntityUid user, EntityUid attacker)
    {
        if (_powers.Count == 0 || !LegendFoe(attacker) || Account(user) == null)
            return false;
        foreach (var power in _powers.Values)
        {
            if (power.Until <= Now || !Living(power.Bearer))
                continue;
            if (power.Kind switch
                {
                    LegendPower.Needle => power.Patient == user,
                    LegendPower.Bell => power.Bearer != user && InReach(power.Bearer, user, 5),
                    LegendPower.Crest => power.Origin.InRange(_transform.GetMapCoordinates(user), 4),
                    _ => false,
                })
                return true;
        }
        return false;
    }

    private bool LegendWarm(EntityUid user, Disaster kind) => kind is Disaster.Night or Disaster.Ash &&
        _powers.Values.Any(p => p.Kind == LegendPower.Ember && p.Bearer == user && p.Until > Now);

    private bool UseLegendPower(Legend l, EntityUid user, ICommonSession session)
    {
        if (_powers.ContainsKey(session.UserId))
            return false;
        var pos = Transform(user).Coordinates;
        var origin = _transform.GetMapCoordinates(user);
        var other = _hands.EnumerateHeld(user).FirstOrDefault(u => u != l.Item && Present(u));
        var power = new Power(l.Kind.Power, user, Now + Seconds(l.Kind.Power switch
        {
            LegendPower.Buckle or LegendPower.Needle => 60,
            LegendPower.Horn => 20,
            LegendPower.Ember => 120,
            _ => 15,
        }), origin);
        switch (power.Kind)
        {
            case LegendPower.Harvest:
                if (!Present(other) || MetaData(other).EntityPrototype?.ID != "MedievalFoodBreadRyeSlice")
                    return false;
                QueueDel(other);
                for (var i = 0; i < 3; i++)
                    Spawn("MedievalFoodBreadRyeSlice", pos);
                return true;
            case LegendPower.Tongs:
                if (!TryComp<MedievalArmorIntegrityComponent>(other, out var armor) || armor.CurrentArmorHP >= armor.MaxArmorHP)
                    return false;
                EntityManager.System<MedievalArmorIntegritySystem>().SetCurrentArmorHP((other, armor),
                    armor.CurrentArmorHP + armor.MaxArmorHP * 0.3f);
                return true;
            case LegendPower.Buckle:
                power.Lights.Add(Spawn("MedievalGateDoorLight", pos));
                break;
            case LegendPower.Needle:
                var patient = Survivors().Where(u => u != user && _mobs.IsCritical(u) && Reach(user, u))
                    .OrderBy(u => Vector2.DistanceSquared(_transform.GetMapCoordinates(u).Position, origin.Position))
                    .FirstOrDefault();
                if (!Present(patient) || !TryComp<StackComponent>(other, out var stack) ||
                    MetaData(other).EntityPrototype?.ID != "MedievalBeeHoneyBandage" || stack.Count < 2 ||
                    !_stacks.Use(other, 2, stack))
                    return false;
                power.Patient = patient;
                break;
            case LegendPower.Bell:
                if (!Survivors().Any(u => u != user && InReach(user, u, 5)))
                    return false;
                _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", user);
                break;
            case LegendPower.Lens:
                if (_fallen && !Predictions().Any())
                    return false;
                _messages.DispatchServerMessage(session, ForecastText());
                return true;
            case LegendPower.Horn:
                foreach (var mob in _lookup.GetEntitiesInRange(pos, 8).Where(LegendFoe).ToArray())
                {
                    if (HasComp<LegendHobbledComponent>(mob) || !Living(mob))
                        continue;
                    EnsureComp<LegendHobbledComponent>(mob);
                    _movement.RefreshMovementSpeedModifiers(mob);
                    power.Hobbled.Add(mob);
                }
                if (power.Hobbled.Count == 0)
                    return false;
                _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", user);
                break;
            case LegendPower.Scales:
                if (!Market.ReserveRevents(user, 15))
                    return false;
                for (var i = 0; i < 2; i++)
                {
                    Spawn("MedievalFoodBreadRyeSlice", pos);
                    SingleDressing(pos);
                }
                return true;
            case LegendPower.Crest:
                foreach (var dir in Directions)
                    if (Open(pos.Offset(dir * 4)))
                        power.Lights.Add(Spawn("MedievalVotiveTrail", pos.Offset(dir * 4)));
                break;
            case LegendPower.Ember:
                power.Lights.Add(Spawn("MedievalLegendFlame", new EntityCoordinates(user, Vector2.Zero)));
                break;
            default:
                return false;
        }
        _powers.Add(session.UserId, power);
        return true;
    }

    private void TickPowers()
    {
        if (_powers.Count == 0)
            return;
        foreach (var (owner, p) in _powers.ToArray())
        {
            if (p.Until > Now && Living(p.Bearer) && Account(p.Bearer) == owner)
            {
                if (p.Kind == LegendPower.Buckle && p.Lights.Count < 24 &&
                    !InReach(p.Bearer, p.Lights[^1], 3) && Transform(p.Bearer).GridUid is { } grid)
                {
                    var at = _transform.ToCoordinates(grid, _transform.GetMapCoordinates(p.Bearer));
                    if (Open(at))
                        p.Lights.Add(Spawn("MedievalGateDoorLight", at));
                }
                continue;
            }
            foreach (var lamp in p.Lights)
                if (Present(lamp))
                    QueueDel(lamp);
            foreach (var mob in p.Hobbled)
            {
                if (!Present(mob))
                    continue;
                RemComp<LegendHobbledComponent>(mob);
                _movement.RefreshMovementSpeedModifiers(mob);
            }
            _powers.Remove(owner);
        }
    }
}
