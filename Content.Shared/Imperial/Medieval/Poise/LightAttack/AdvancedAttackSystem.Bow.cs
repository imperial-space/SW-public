using System.Diagnostics.CodeAnalysis;
using Content.Shared.Imperial.Medieval.Archery;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

public sealed partial class AdvancedAttackSystem
{
    public const int MaxBowAimTickDifference = 2;
    public const double MinBowAimCorrectionDegrees = 0.05;
    public const double MaxBowAimCorrectionDegrees = 2;

    [Dependency] private readonly MedievalBowChargeSystem _bowCharge = default!;
    [Dependency] private readonly SharedGunSystem _bowGun = default!;

    private void InitializeBowAttacks()
    {
        SubscribeAllEvent<MedievalBowChargeRelease>(OnBowRelease);
        SubscribeAllEvent<BowShotAimEvent>(OnBowAim);
        SubscribeNetworkEvent<BowAimCorrectionEvent>(OnBowAimCorrection);
        SubscribeLocalEvent<MedievalBowChargeComponent, EntityPausedEvent>(OnBowPaused);
    }

    private void OnBowPaused(Entity<MedievalBowChargeComponent> bow, ref EntityPausedEvent args)
    {
        if (_net.IsServer || bow.Comp.ChargingUser == _players.LocalEntity)
            _bowCharge.CancelCharging(bow, bow.Comp);
    }

    private void OnBowRelease(MedievalBowChargeRelease message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user)
            return;

        if (!TryGetEntity(message.Bow, out var item) ||
            !TryComp<MedievalBowChargeComponent>(item, out var charge))
        {
            _bowGun.RejectProjectilePrediction(user, message.Bow, message.Aim.InputTick);
            return;
        }

        var bow = item.Value;
        if (charge.QueuedShot is { } existing)
        {
            if (charge.ChargingUser != user || message.Aim.InputTick != existing.InputTick)
                _bowGun.RejectProjectilePrediction(user, message.Bow, message.Aim.InputTick);
            return;
        }

        if (charge.Crossbow)
        {
            if (!TryQueueCrossbowRelease(user, bow, charge, message))
                _bowGun.RejectProjectilePrediction(user, message.Bow, message.Aim.InputTick);
            return;
        }

        if (!charge.IsCharging || charge.ChargingUser != user)
        {
            _bowGun.RejectProjectilePrediction(user, message.Bow, message.Aim.InputTick);
            return;
        }

        var multiplier = _bowCharge.GetChargeMultiplier(charge);
        if (!IsValidReleaseAim(user, message) || multiplier is not (> 0f and <= float.MaxValue))
        {
            RejectBowRelease(user, bow, charge, message.Aim.InputTick);
            return;
        }

        if (!_bowCharge.CanKeepDrawing(user, bow) || _bowCharge.GetNockedArrow(bow) is not { } arrow)
        {
            RejectBowRelease(user, bow, charge, message.Aim.InputTick);
            return;
        }

        var cueDelay = TickDuration(InputDelay, _timing.TickRate, _timing.TickPeriod);
        QueueArcheryRelease(user, bow, charge, message.Aim, message.Map, new QueuedArcheryAmmo(GetNetEntity(arrow)),
            multiplier, cueDelay, GetReleaseWindup(charge));
    }

    private bool TryQueueCrossbowRelease(EntityUid user, EntityUid weapon, MedievalBowChargeComponent charge,
        MedievalBowChargeRelease message)
    {
        if (!IsValidReleaseAim(user, message) || !_bowCharge.CanUseCrossbow(user, weapon) ||
            _bowGun.IsCrossbowLoading(charge))
            return false;

        if (!TryComp<GunComponent>(weapon, out var gun) || !_bowGun.TryPeekCrossbowBolt(weapon, out var bolt))
            return false;

        var windup = GetReleaseWindup(charge);
        if (gun.NextFire > _timing.CurTime + windup)
            return false;

        QueueArcheryRelease(user, weapon, charge, message.Aim, message.Map, bolt, 1f, TimeSpan.Zero, windup);
        return true;
    }

    private bool IsValidReleaseAim(EntityUid user, MedievalBowChargeRelease message) =>
        message.Aim.InputTick != GameTick.Zero && IsValidBowAim(message.Aim) &&
        message.Map != MapId.Nullspace && Transform(user).MapID == message.Map;

    private TimeSpan GetReleaseWindup(MedievalBowChargeComponent charge)
    {
        var seconds = charge.ReleaseWindup is > 0f and <= 30f ? charge.ReleaseWindup : 0.4f;
        return TickDuration(seconds, _timing.TickRate, _timing.TickPeriod);
    }

    private void QueueArcheryRelease(EntityUid user, EntityUid weapon, MedievalBowChargeComponent charge,
        BowAimSample aim, MapId map, QueuedArcheryAmmo ammo, float multiplier, TimeSpan cueDelay, TimeSpan windup)
    {
        var delay = cueDelay + windup;
        var fireTick = _timing.CurTick + (uint) (delay.Ticks / _timing.TickPeriod.Ticks);
        var now = _timing.CurTime;
        var firesAt = now + delay;
        var shot = new QueuedBowShot(aim.InputTick, fireTick, now, now + cueDelay, firesAt, map, ammo, multiplier, aim);

        charge.QueuedShot = shot;
        if (charge.Crossbow)
        {
            charge.IsCharging = true;
            charge.ChargingUser = user;
            DirtyFields(weapon, charge, null, nameof(charge.QueuedShot), nameof(charge.IsCharging), nameof(charge.ChargingUser));
        }
        else
        {
            DirtyField(weapon, charge, nameof(charge.QueuedShot));
        }

        if (_net.IsServer && HasComp<ActorComponent>(user))
        {
            RememberRangedAim(ref charge.AimHistory, aim);
            RaiseNetworkEvent(new BowShotQueuedEvent(GetNetEntity(weapon), shot.InputTick, shot.FireTick, shot.Aim), user);
        }
    }

    private void RejectBowRelease(EntityUid user, EntityUid bow, MedievalBowChargeComponent charge, GameTick inputTick)
    {
        _bowCharge.CancelCharging(bow, charge);
        _bowGun.RejectProjectilePrediction(user, GetNetEntity(bow), inputTick);
    }

    private void OnBowAim(BowShotAimEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user)
            return;

        if (TryGetRangedWindup(user, message.Bow, message.ShotInputTick, out var windup, out var pending))
        {
            if (!CanUpdateRangedAim(message.Aim, pending.Aim, pending.ReleaseTick))
                return;

            windup.Pending = pending with { Aim = message.Aim };
            DirtyField(user, windup, nameof(windup.Pending));
            if (_net.IsServer)
                RememberRangedAim(ref windup.AimHistory, message.Aim);
            return;
        }

        if (!TryGetQueuedBowShot(user, message.Bow, message.ShotInputTick, out var bow, out var charge, out var shot) ||
            !CanUpdateRangedAim(message.Aim, shot.Aim, shot.FireTick))
            return;

        charge.QueuedShot = shot with { Aim = message.Aim };
        DirtyField(bow, charge, nameof(charge.QueuedShot));
        if (_net.IsServer)
            RememberRangedAim(ref charge.AimHistory, message.Aim);
    }

    private static bool IsValidBowAim(BowAimSample aim) => Math.Abs(aim.Direction.Theta) <= Math.Tau;

    private static bool CanUpdateRangedAim(BowAimSample next, BowAimSample previous, GameTick releaseTick) =>
        next.InputTick > previous.InputTick && next.InputTick <= releaseTick && IsValidBowAim(next);

    private static void RememberRangedAim(ref List<BowAimSample>? history, BowAimSample aim)
    {
        // One sample per input tick. This covers the correction window and
        // a few newer samples that may have arrived ahead of the correction.
        const int capacity = 8;
        history ??= new List<BowAimSample>(capacity);
        if (history.Count == capacity)
            history.RemoveAt(0);
        history.Add(aim);
    }

    private void OnBowAimCorrection(BowAimCorrectionEvent message, EntitySessionEventArgs args)
    {
        if (!_net.IsServer || args.SenderSession.AttachedEntity is not { } user)
            return;

        if (TryGetRangedWindup(user, message.Bow, message.ShotInputTick, out var windup, out var pending))
        {
            CorrectRangedAim(message, pending.ReleaseTick, pending.Aim, windup.AimHistory, ref windup.CorrectedAim);
            return;
        }

        if (TryGetQueuedBowShot(user, message.Bow, message.ShotInputTick, out _, out var charge, out var shot))
            CorrectRangedAim(message, shot.FireTick, shot.Aim, charge.AimHistory, ref charge.CorrectedAim);
    }

    private void CorrectRangedAim(BowAimCorrectionEvent message, GameTick releaseTick, BowAimSample aim,
        List<BowAimSample>? history, ref BowAimSample? corrected)
    {
        if (corrected != null || _timing.CurTick >= releaseTick || history == null)
            return;

        var ticksEarly = (long) releaseTick.Value - message.PredictedFireTick.Value;
        var sampleAge = (long) message.PredictedFireTick.Value - message.AimInputTick.Value;
        if (ticksEarly is < 1 or > MaxBowAimTickDifference ||
            sampleAge is < 0 or > MaxBowAimTickDifference)
            return;

        foreach (var sample in history)
        {
            if (sample.InputTick != message.AimInputTick)
                continue;

            var delta = Math.Abs(Angle.ShortestDistance(aim.Direction, sample.Direction).Degrees);
            // Even a zero-degree correction pins this sample against newer aim packets.
            if (delta <= MaxBowAimCorrectionDegrees)
                corrected = sample;
            return;
        }
    }

    private bool TryGetQueuedBowShot(EntityUid user, NetEntity netBow, GameTick inputTick,
        out EntityUid bow, [NotNullWhen(true)] out MedievalBowChargeComponent? charge, out QueuedBowShot shot)
    {
        bow = default;
        charge = null;
        shot = default;
        if (!TryGetEntity(netBow, out var uid) ||
            !TryComp(uid, out charge) || charge.ChargingUser != user)
            return false;

        if (charge.QueuedShot is not { } queued || queued.InputTick != inputTick)
            return false;

        bow = uid.Value;
        shot = queued;
        return true;
    }

    private void UpdateBowAttacks()
    {
        var bows = EntityQueryEnumerator<MedievalBowChargeComponent>();
        while (bows.MoveNext(out var bow, out var charge))
        {
            if (!charge.IsCharging || (_net.IsClient && charge.ChargingUser != _players.LocalEntity))
                continue;

            if (charge.ChargingUser is not { } user || TerminatingOrDeleted(user) || Paused(user))
            {
                _bowCharge.CancelCharging(bow, charge);
                continue;
            }

            if (charge.QueuedShot is not { } shot)
            {
                _bowCharge.UpdateDraw(bow, user, charge);
                continue;
            }

            if (Transform(user).MapID != shot.Map || !CanContinueArcheryRelease(user, bow, charge, shot.Ammo))
            {
                _bowCharge.CancelCharging(bow, charge);
                continue;
            }

            if (_timing.CurTick < shot.FireTick)
                continue;

            if (!TryComp<GunComponent>(bow, out var gun))
            {
                _bowCharge.CancelCharging(bow, charge);
                continue;
            }

            var aim = charge.CorrectedAim ?? shot.Aim;
            var origin = _transform.GetMapCoordinates(user);
            var target = new MapCoordinates(origin.Position + aim.Direction.ToWorldVec(), origin.MapId);
            var coordinates = _transform.ToCoordinates(user, target);
            charge.AllowShot = true;
            try
            {
                var fired = _bowGun.AttemptPredictedShoot(user, bow, gun, coordinates, shot.InputTick);
                if (fired && _net.IsClient && _timing.IsFirstTimePredicted)
                    RaiseLocalEvent(new PredictedBowLaunchEvent(GetNetEntity(bow), shot.InputTick, _timing.CurTick, aim));
            }
            finally
            {
                _bowCharge.CancelCharging(bow, charge);
            }
        }
    }

    private bool CanContinueArcheryRelease(EntityUid user, EntityUid weapon, MedievalBowChargeComponent charge,
        QueuedArcheryAmmo ammo)
    {
        if (charge.Crossbow)
            return _bowCharge.CanUseCrossbow(user, weapon) && !_bowGun.IsCrossbowLoading(charge) &&
                _bowGun.TryPeekCrossbowBolt(weapon, out var bolt) && bolt == ammo;

        return _bowCharge.CanKeepDrawing(user, weapon) && _bowCharge.GetNockedArrow(weapon) is { } arrow &&
            GetNetEntity(arrow) == ammo.Item;
    }
}
