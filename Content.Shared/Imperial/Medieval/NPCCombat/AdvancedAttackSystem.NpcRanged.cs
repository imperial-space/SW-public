using Content.Shared.Actions;
using Content.Shared.Imperial.Medieval.Archery;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

public sealed partial class AdvancedAttackSystem
{
    [Dependency] private readonly SharedActionsSystem _rangedActions = default!;
    [Dependency] private readonly SharedAudioSystem _rangedAudio = default!;

    private void InitializeNpcRangedAttacks()
    {
        SubscribeLocalEvent<NpcRangedAttackComponent, RangedWindupReleaseEvent>(OnNpcRangedWindupRelease);
        SubscribeLocalEvent<NpcRangedAttackComponent, RangedWindupFinishedEvent>(OnNpcRangedWindupFinished);
        SubscribeLocalEvent<NpcRangedAttackComponent, ShotAttemptedEvent>(OnNpcShotAttempted);
        SubscribeLocalEvent<NpcRangedAttackComponent, AttemptMeleeEvent>(OnNpcRangedMeleeAttempt);
    }

    public bool TryStartNpcRangedShot(EntityUid user, EntityCoordinates target, GameTick inputTick, EntityUid? targetEntity = null)
    {
        if (!TryComp<NpcRangedAttackComponent>(user, out var npc) ||
            GetNpcRangedReadiness((user, npc)) != NpcRangedReadiness.Ready || IsPending(user))
            return false;

        if (TryComp<MeleeWeaponComponent>(user, out var melee) && melee.NextAttack > _timing.CurTime)
            return false;

        if (!_prototypes.TryIndex(npc.ProjectilePreset, out var preset) ||
            !TryStartRangedWindup(user, target, inputTick, npc.FireDelay, npc.ReleaseCueTime, npc.Recovery,
                npc.WindupMovementMultiplier, npc.WindupAnimation))
            return false;

        npc.AimTarget = targetEntity;
        if (npc.AimTarget == null && (npc.ProjectileBehavior == NpcProjectileBehavior.Homing ||
                preset.SpawnedHitscan is { TrackTarget: true }))
            npc.AimTarget = _lockOn.GetTarget(user);
        _rangedAudio.PlayPredicted(preset.WindupSound, user, user);
        var started = new NpcRangedWindupStartedEvent();
        RaiseLocalEvent(user, ref started);
        return true;
    }

    public NpcRangedReadiness GetNpcRangedReadiness(Entity<NpcRangedAttackComponent> npc)
    {
        if (npc.Comp.Recovery <= 0f || !TryComp<GunComponent>(npc, out var gun))
            return NpcRangedReadiness.Unavailable;
        if (!HasIntrinsicAmmo(npc))
            return NpcRangedReadiness.Depleted;
        return _bowGun.CanShoot(gun) ? NpcRangedReadiness.Ready : NpcRangedReadiness.Recovering;
    }

    public Angle GetNpcRangedAim(Entity<NpcRangedAttackComponent> npc, Entity<TransformComponent> target)
    {
        var origin = _transform.GetWorldPosition(npc.Owner);
        var delta = _transform.GetWorldPosition(target.Comp) - origin;
        if (npc.Comp.UsesTravellingProjectile && TryComp<PhysicsComponent>(target, out var body))
        {
            var speed = CompOrNull<GunComponent>(npc)?.ProjectileSpeedModified ?? npc.Comp.ProjectileSpeed;
            if (speed > 0f)
                delta += body.LinearVelocity * delta.Length() / speed;
        }
        return delta.ToWorldAngle();
    }

    private bool HasIntrinsicAmmo(EntityUid user)
    {
        var ammo = new GetAmmoCountEvent();
        RaiseLocalEvent(user, ref ammo);
        return ammo.Count > 0;
    }

    private void OnNpcShotAttempted(Entity<NpcRangedAttackComponent> npc, ref ShotAttemptedEvent args)
    {
        if (!npc.Comp.Releasing)
            args.Cancel();
    }

    private void OnNpcRangedMeleeAttempt(Entity<NpcRangedAttackComponent> npc, ref AttemptMeleeEvent args)
    {
        if (IsRangedWindingUp(npc))
            args.Cancelled = true;
    }

    private void OnNpcRangedWindupRelease(Entity<NpcRangedAttackComponent> npc, ref RangedWindupReleaseEvent args)
    {
        var user = npc.Owner;
        var aim = args.Aim;
        if (!TryComp<GunComponent>(user, out var gun) || !HasIntrinsicAmmo(user))
            return;

        if (!TryPrepareNpcRangedRelease(user, npc.Comp, ref aim))
            return;

        var origin = _transform.GetMapCoordinates(user);
        npc.Comp.Releasing = true;
        try
        {
            if (npc.Comp.UsesTravellingProjectile)
            {
                var target = new MapCoordinates(origin.Position + aim.Direction.ToWorldVec(), origin.MapId);
                var coordinates = _transform.ToCoordinates(user, target);
                args.Released = HasComp<NpcPlayerCombatComponent>(user)
                    ? _bowGun.AttemptPredictedShoot(user, user, gun, coordinates, args.Attack.InputTick)
                    : _bowGun.AttemptShoot(user, user, gun, coordinates, npc.Comp.AimTarget);
            }
            else
            {
                args.Released = TryReleaseNpcRangedDelivery(npc, gun, args.Attack, aim, origin);
            }

            if (!args.Released)
                return;

            FinishNpcRangedRelease(user, npc.Comp, gun, args.Attack.Recovery);
            if (npc.Comp.UsesTravellingProjectile && _net.IsClient && _timing.IsFirstTimePredicted)
                RaiseLocalEvent(new PredictedBowLaunchEvent(GetNetEntity(user), args.Attack.InputTick, _timing.CurTick, aim));
        }
        finally
        {
            npc.Comp.Releasing = false;
        }
    }

    private bool TryReleaseNpcRangedDelivery(Entity<NpcRangedAttackComponent> npc, GunComponent gun,
        RangedAttackWindup attack, BowAimSample aim, MapCoordinates origin)
    {
        if (!_bowGun.CanReleaseIntrinsicRanged(npc, gun))
            return false;

        var target = GetCoordinates(attack.TargetPoint);
        if (_net.IsServer && !attack.UseAimHeading && npc.Comp.AimTarget is { } aiTarget && Exists(aiTarget))
            target = Transform(aiTarget).Coordinates;

        if (!target.IsValid(EntityManager))
            return false;

        var point = _transform.ToMapCoordinates(target);
        var delta = point.Position - origin.Position;
        if (point.MapId != origin.MapId || delta.LengthSquared() is not (> 0f and <= float.MaxValue))
            return false;

        if (attack.UseAimHeading && aim.Direction != attack.Aim.Direction)
            target = _transform.ToCoordinates(new MapCoordinates(origin.Position + aim.Direction.ToWorldVec() * delta.Length(), origin.MapId));

        if (_net.IsServer)
        {
            var release = new NpcRangedDeliveryEvent(target, npc.Comp.AimTarget);
            RaiseLocalEvent(npc.Owner, ref release);
            if (!release.Released)
                return false;
        }

        return _bowGun.SpendIntrinsicRangedAmmo(npc);
    }

    private void OnNpcRangedWindupFinished(Entity<NpcRangedAttackComponent> npc, ref RangedWindupFinishedEvent args)
    {
        npc.Comp.AimTarget = null;
        if (npc.Comp.UsesTravellingProjectile && !args.Released)
            _bowGun.RejectProjectilePrediction(npc.Owner, GetNetEntity(npc.Owner), args.InputTick);
    }

    private bool TryPrepareNpcRangedRelease(EntityUid user, NpcRangedAttackComponent npc, ref BowAimSample aim)
    {
        if (_net.IsServer)
        {
            var validation = new NpcRangedReleaseEvent(aim.Direction, npc.AimTarget);
            RaiseLocalEvent(user, ref validation);
            if (validation.Cancelled)
                return false;

            aim = aim with { Direction = validation.Aim };
        }

        if (!HasComp<NpcPlayerCombatComponent>(user) || npc.PlayerShotStaminaCost <= 0f)
            return true;

        return _stamina.CanTakeStamina(user, npc.PlayerShotStaminaCost);
    }

    private void FinishNpcRangedRelease(EntityUid user, NpcRangedAttackComponent npc, GunComponent gun, TimeSpan recovery)
    {
        _bowGun.SetIntrinsicRangedRecovery(user, gun, recovery);

        if (HasComp<NpcPlayerCombatComponent>(user) && npc.PlayerShotStaminaCost > 0f)
            _stamina.TryTakeStamina(user, npc.PlayerShotStaminaCost, ignoreResist: true, log: false);

        if (TryComp<RangedAttackInputComponent>(user, out var input))
            _rangedActions.SetCooldown(input.ActionEntity, _timing.CurTime, gun.NextFire);
    }
}
