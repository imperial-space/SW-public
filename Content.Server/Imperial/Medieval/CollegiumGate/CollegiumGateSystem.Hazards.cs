using System.Numerics;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Body.Systems;
using Content.Shared.Camera;
using Content.Shared.Jittering;
using Content.Shared.Movement.Systems;
using Content.Shared.Stunnable;
using Robust.Shared.Audio.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Imperial.Medieval.CollegiumGate;
using Content.Shared.Mobs.Components;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Server.Imperial.Medieval.CollegiumGate;

public sealed partial class CollegiumGateSystem
{
    [Dependency] private readonly BloodstreamSystem _blood = default!;
    [Dependency] private readonly MovementModStatusSystem _movement = default!;
    [Dependency] private readonly SharedCameraRecoilSystem _camera = default!;
    [Dependency] private readonly SharedJitteringSystem _jitter = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly ExplosionSystem _explosions = default!;
    [Dependency] private readonly SharedAudioSystem _gateAudio = default!;
    [Dependency] private readonly EntityLookupSystem _gateLookup = default!;

    private void UpdateMechanisms(CollegiumGateRun run)
    {
        var now = _timing.CurTime;
        foreach (var uid in run.Mechanisms.Values)
        {
            if (!TryComp<CollegiumGateMechanismComponent>(uid, out var device) || !device.Enabled)
                continue;

            if (device.Kind == GateMechanismKind.Vent)
            {
                UpdatePoisonRoom(run, device);
                continue;
            }

            if (device.Kind == GateMechanismKind.Shutter && device.Blocker == null && now >= device.PoweredUntil)
            {
                var coordinates = BarrierCoordinates(run, device);
                foreach (var occupant in _gateLookup.GetEntitiesInRange<MobStateComponent>(coordinates, 0.8f))
                {
                    if (_mobs.IsDead(occupant.Owner))
                        continue;

                    device.PoweredUntil = now + UIInterval;
                    break;
                }
                if (now >= device.PoweredUntil)
                {
                    GateSound(uid, "gates_close");
                    device.Blocker = Spawn("MedievalCollegiumGateBarrier", coordinates);
                }
            }

            if (device.Kind != GateMechanismKind.Arc || device.ActiveUntil == TimeSpan.Zero)
                continue;
            if (now >= device.ActiveUntil)
            {
                device.ActiveUntil = TimeSpan.Zero;
                device.Cooldown = now + TimeSpan.FromSeconds(5);
                _gateLight.SetEnabled(uid, false);
            }
            else if (now >= device.NextPulse)
            {
                device.NextPulse = now + UIInterval;
                Spawn("MedievalEffectDragonTailTrailThunder", Transform(uid).Coordinates);
                DamageArea(run, uid, "Shock", 10 + run.Offer.Danger, 2.25f);
            }
        }
    }

    private void FireTrap(CollegiumGateRun run, CollegiumGateMechanismComponent device)
    {
        device.FiresAt = TimeSpan.Zero;
        if (device.Kind == GateMechanismKind.Arc)
        {
            GateSound(device.Owner, "lightning_strike_strong");
            device.ActiveUntil = _timing.CurTime + TimeSpan.FromSeconds(8);
            device.NextPulse = _timing.CurTime + UIInterval;
            Spawn("MedievalEffectDragonTailTrailThunder", Transform(device.Owner).Coordinates);
            DamageArea(run, device.Owner, "Shock", 18 + run.Offer.Danger * 2, 2.25f, knockdown: true);
            return;
        }

        var biome = _prototypes.Index<CollegiumBiomePrototype>(run.Offer.Biome);
        if (device.Kind == GateMechanismKind.Alarm)
        {
            GateSound(device.Owner, "gate_knock");
            var enemyCount = run.Offer.Danger >= 3 ? 4 : 3;
            for (var i = 0; i < enemyCount; i++)
            {
                var enemy = biome.Enemies[_random.Next(biome.Enemies.Count)];
                var cell = i % 2 == 0 ? device.Cell : device.OtherSide ?? device.Cell;
                var center = CollegiumLabyrinth.Center(cell);
                var position = At(run.Grid, center + new Vector2i(i < 2 ? -1 : 1, 1));
                Spawn("MedievalEffectDragonTailTrailNecro", position);
                Spawn(enemy, position);
            }
            TellInside(run, "collegium-gate-alarm-fired", ("x", device.Cell.X + 1), ("y", device.Cell.Y + 1));
        }
        else if (device.Kind == GateMechanismKind.Mine)
        {
            Disable(device);
            run.Mechanisms.Remove(device.Id);
            _explosions.QueueExplosion(device.Owner, "Default", 55f, 3f, 5f,
                tileBreakScale: 0f, maxTileBreak: 0, canCreateVacuum: false);
            QueueDel(device.Owner);
            return;
        }
        Disable(device);
    }

    private void FirePressurePlate(CollegiumGateRun run, CollegiumGateMechanismComponent device, EntityUid target)
    {
        var type = _prototypes.Index<CollegiumBiomePrototype>(run.Offer.Biome).TrapDamage;
        var (effect, sound, message) = type switch
        {
            "Cold" => ("MedievalEffectDragonTailTrailIce", "icebeam_shot", "collegium-gate-hit-ice"),
            "Heat" => ("MedievalEffectDragonTailTrailFire", "fireball_cast", "collegium-gate-hit-fire"),
            "Piercing" => ("MedievalBloodSplatterEffect2", "ES_Knife_Stab_2_-_SFX_Producer", "collegium-gate-hit-spikes"),
            "Poison" => ("MedievalEffectDragonTailTrailAcid", "magic-shipenie", "collegium-gate-hit-venom"),
            _ => ("MedievalBarrierChargeSparks", "trap-activated", "collegium-gate-trap-hit"),
        };
        Spawn(effect, Transform(device.Owner).Coordinates);
        GateSound(device.Owner, sound);
        DamageExplorer(target, device.Owner, type, 21 + run.Offer.Danger * 3);
        _camera.KickCamera(target, new Vector2(0.25f, -0.3f));
        _popup.PopupEntity(Loc.GetString(message), target, target);

        switch (type)
        {
            case "Cold":
                _movement.TryUpdateMovementSpeedModDuration(target, "MedievalGateFrost", TimeSpan.FromSeconds(5), 0.5f);
                break;
            case "Heat":
                Robust.Shared.Timing.Timer.Spawn(TimeSpan.FromSeconds(1.5), () =>
                {
                    if (!Exists(device.Owner) || !device.Enabled ||
                        !TryGetRun(device.Gate, device.Revision, out _, out var current) || !CanManagePuzzle(current))
                        return;

                    Spawn(effect, Transform(device.Owner).Coordinates);
                    GateSound(device.Owner, "fireball_blast");
                    DamageArea(current, device.Owner, "Heat", 15 + current.Offer.Danger * 2, 2.5f);
                });
                break;
            case "Piercing":
                _blood.TryModifyBleedAmount(target, 2f);
                break;
            case "Poison":
                _jitter.DoJitter(target, TimeSpan.FromSeconds(5), true, amplitude: 5f);
                _movement.TryUpdateMovementSpeedModDuration(target, "MedievalGateVenom", TimeSpan.FromSeconds(4), 0.7f);
                break;
        }
    }

    private void DamageArea(CollegiumGateRun run, EntityUid source, string type, int amount, float radius, bool knockdown = false)
    {
        var center = _transform.GetMapCoordinates(source);
        foreach (var explorer in run.Inside)
        {
            if (!IsInside(run, explorer) || _mobs.IsDead(explorer))
                continue;

            var position = _transform.GetMapCoordinates(explorer);
            if (Vector2.DistanceSquared(center.Position, position.Position) <= radius * radius &&
                _interaction.InRangeUnobstructed(center, position, radius, predicate: entity => entity == source || entity == explorer))
            {
                DamageExplorer(explorer, source, type, amount);
                if (type == "Shock")
                    _jitter.DoJitter(explorer, TimeSpan.FromSeconds(1), true, amplitude: 6f);
                if (knockdown)
                {
                    _stun.TryKnockdown(explorer, TimeSpan.FromSeconds(1), drop: false);
                    _popup.PopupEntity(Loc.GetString("collegium-gate-hit-shock"), explorer, explorer);
                }
            }
        }
    }

    private void DamageExplorer(EntityUid explorer, EntityUid source, string type, int amount)
    {
        var damageType = _prototypes.Index<DamageTypePrototype>(type);
        _damage.TryChangeDamage(explorer, new DamageSpecifier(damageType, amount), origin: source);
    }
}
