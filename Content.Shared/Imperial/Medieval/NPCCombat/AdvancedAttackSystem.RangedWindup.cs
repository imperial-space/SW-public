using System.Diagnostics.CodeAnalysis;
using Content.Shared.Imperial.Medieval.Archery;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

public sealed partial class AdvancedAttackSystem
{
    [Dependency] private readonly MobStateSystem _rangedMobState = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _rangedMovement = default!;

    private void InitializeRangedWindups()
    {
        SubscribeLocalEvent<RangedAttackWindupComponent, RefreshMovementSpeedModifiersEvent>(OnRangedWindupSpeed);
        SubscribeLocalEvent<RangedAttackWindupComponent, AfterAutoHandleStateEvent>(OnRangedWindupState);
        SubscribeLocalEvent<RangedAttackWindupComponent, EntityPausedEvent>(OnRangedWindupPaused);
    }

    public bool IsRangedWindingUp(EntityUid user)
        => CompOrNull<RangedAttackWindupComponent>(user)?.Pending != null;

    public bool TryStartRangedWindup(EntityUid user, EntityCoordinates target, GameTick inputTick,
        float delaySeconds, float releaseCueSeconds, float recoverySeconds, float movementMultiplier)
    {
        if (inputTick == GameTick.Zero || !TryComp<RangedAttackWindupComponent>(user, out var state))
            return false;
        if (state.Pending != null || state.RecoveryEnds > _timing.CurTime)
            return false;

        var origin = _transform.GetMapCoordinates(user);
        if (!CanContinueRangedWindup(user, origin.MapId) || !target.IsValid(EntityManager))
            return false;

        var destination = _transform.ToMapCoordinates(target);
        var direction = destination.Position - origin.Position;
        if (origin.MapId != destination.MapId || direction.LengthSquared() is not (> 0f and <= float.MaxValue))
            return false;

        var delay = TickDuration(delaySeconds, _timing.TickRate, _timing.TickPeriod);
        var cue = TickDuration(releaseCueSeconds, _timing.TickRate, _timing.TickPeriod);
        var recovery = TickDuration(recoverySeconds, _timing.TickRate, _timing.TickPeriod);
        if (delay <= TimeSpan.Zero || cue <= TimeSpan.Zero || recovery <= TimeSpan.Zero)
            return false;

        var starts = _timing.CurTime;
        var releasesAt = starts + delay;
        var releaseTick = _timing.CurTick + (uint) (delay.Ticks / _timing.TickPeriod.Ticks);
        var releaseCue = cue >= delay ? starts : releasesAt - cue;
        var aim = new BowAimSample(inputTick, direction.ToWorldAngle());
        var playerAim = _net.IsServer ? HasComp<ActorComponent>(user) : _players.LocalEntity == user;
        state.Pending = new RangedAttackWindup(inputTick, releaseTick, origin.MapId, starts, releaseCue, releasesAt,
            recovery, movementMultiplier, playerAim, aim);
        DirtyField(user, state, nameof(RangedAttackWindupComponent.Pending));
        _rangedMovement.RefreshMovementSpeedModifiers(user);

        if (_net.IsServer && playerAim)
        {
            RememberRangedAim(ref state.AimHistory, aim);
            RaiseNetworkEvent(new BowShotQueuedEvent(GetNetEntity(user), inputTick, releaseTick, aim), user);
        }

        return true;
    }

    public void CancelRangedWindup(EntityUid user)
    {
        if (TryComp<RangedAttackWindupComponent>(user, out var state) && state.Pending is { } pending)
            FinishRangedWindup(user, state, pending, released: false);
    }

    private void OnRangedWindupSpeed(Entity<RangedAttackWindupComponent> entity, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (entity.Comp.Pending is { MovementMultiplier: var multiplier })
            args.ModifySpeed(multiplier, multiplier);
    }

    private void OnRangedWindupState(Entity<RangedAttackWindupComponent> entity, ref AfterAutoHandleStateEvent args)
        => _rangedMovement.RefreshMovementSpeedModifiers(entity);

    private void OnRangedWindupPaused(Entity<RangedAttackWindupComponent> entity, ref EntityPausedEvent args)
    {
        if (_net.IsServer || _players.LocalEntity == entity.Owner)
            CancelRangedWindup(entity);
    }

    private bool CanContinueRangedWindup(EntityUid user, MapId map)
        => map != MapId.Nullspace && Transform(user).MapID == map && _combat.IsInCombatMode(user) &&
           !_rangedMobState.IsIncapacitated(user);

    private void UpdateRangedWindups()
    {
        var query = EntityQueryEnumerator<RangedAttackWindupComponent>();
        while (query.MoveNext(out var user, out var state))
        {
            if (state.Pending is not { } pending || (_net.IsClient && _players.LocalEntity != user))
                continue;

            if (!CanContinueRangedWindup(user, pending.Map))
            {
                FinishRangedWindup(user, state, pending, released: false);
                continue;
            }

            if (_timing.CurTick < pending.ReleaseTick)
                continue;

            var release = new RangedWindupReleaseEvent(pending, state.CorrectedAim ?? pending.Aim);
            try
            {
                RaiseLocalEvent(user, ref release);
            }
            finally
            {
                FinishRangedWindup(user, state, pending, release.Released);
            }
        }
    }

    private void FinishRangedWindup(EntityUid user, RangedAttackWindupComponent state, RangedAttackWindup pending, bool released)
    {
        state.Pending = null;
        state.CorrectedAim = null;
        state.AimHistory?.Clear();
        if (released)
        {
            state.RecoveryEnds = _timing.CurTime + pending.Recovery;
            DirtyField(user, state, nameof(RangedAttackWindupComponent.RecoveryEnds));
        }

        DirtyField(user, state, nameof(RangedAttackWindupComponent.Pending));
        _rangedMovement.RefreshMovementSpeedModifiers(user);
        var finished = new RangedWindupFinishedEvent(pending.InputTick, released);
        RaiseLocalEvent(user, ref finished);
    }

    private bool TryGetRangedWindup(EntityUid user, NetEntity source, GameTick inputTick,
        [NotNullWhen(true)] out RangedAttackWindupComponent? state, out RangedAttackWindup pending)
    {
        pending = default;
        state = null;
        if (GetNetEntity(user) != source || !TryComp(user, out state))
            return false;
        if (state.Pending is not { } attack || attack.InputTick != inputTick)
            return false;

        pending = attack;
        return true;
    }
}
