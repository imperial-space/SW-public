using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee;
using Content.Shared.Imperial.Dash;
using Content.Shared.Imperial.MedievalNotAllowDash.Components;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Standing;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

public sealed class SkillMovementSystem : EntitySystem
{
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly MedievalBlockingSystem _blocking = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private const float Epsilon = 0.001f;
    public readonly record struct SkillMovementPlan(EntityUid Parent, Vector2 Start, Vector2 Direction, float Distance, float Duration);

    public override void Initialize()
    {
        SubscribeLocalEvent<SkillMovementComponent, CanDashEvent>(OnNormalDashAttempt);
    }

    private void OnNormalDashAttempt(Entity<SkillMovementComponent> ent, ref CanDashEvent args)
    {
        if (ent.Comp.Active)
            args.Cancelled = true;
    }

    public bool TryPrepare(EntityUid user, EntityCoordinates target, float maxDistance, float duration, out SkillMovementPlan plan, SkillMovementFlags flags = SkillMovementFlags.RequireGrounded, EntProtoId? skillId = null)
    {
        plan = default;
        if (!float.IsFinite(maxDistance) || maxDistance <= 0f || !float.IsFinite(duration) || duration <= 0f ||
            !target.IsValid(EntityManager) || !TryComp<PhysicsComponent>(user, out var body) ||
            (flags.HasFlag(SkillMovementFlags.RequireGrounded) && body.BodyStatus != BodyStatus.OnGround) || !float.IsFinite(body.Mass) || body.Mass <= 0f ||
            !TryComp<InputMoverComponent>(user, out var mover) || !mover.CanMove ||
            HasComp<RelayInputMoverComponent>(user) || HasComp<MovementRelayTargetComponent>(user) ||
            CompOrNull<PullableComponent>(user)?.BeingPulled == true || !_blocker.CanMove(user) ||
            CompOrNull<StandingStateComponent>(user)?.Standing == false ||
            CompOrNull<MedievalDashComponent>(user)?.IsDashing == true ||
            !TryComp<SkillMovementComponent>(user, out var motion) || motion.Active)
            return false;

        var xform = Transform(user);
        var map = _transform.ToMapCoordinates(target);
        if (map.MapId != xform.MapID || map.MapId == MapId.Nullspace)
            return false;
        foreach (var entity in _lookup.GetEntitiesInRange(xform.Coordinates, 0.35f))
        {
            if (HasComp<MedievalNotAllowDashComponent>(entity))
                return false;
        }
        // This is a weapon technique, not the ordinary agility-gated Spacebar dash.
        // Keep the physical/no-dash-area checks, but do not consume or modify its normal cooldown.

        // Store the destination in the actor's current parent frame (grid or map).
        // A moving grid does not itself consume dash distance.
        var localTarget = _transform.ToCoordinates(xform.ParentUid, map).Position;
        var offset = localTarget - xform.LocalPosition;
        var length = offset.Length();
        if (!float.IsFinite(length) || length <= Epsilon)
            return false;

        var travelDistance = MathF.Min(length, maxDistance);
        var speed = travelDistance / duration;
        if (!float.IsFinite(speed) || speed <= 0f)
            return false;

        plan = new SkillMovementPlan(xform.ParentUid, xform.LocalPosition, offset / length, travelDistance, duration);
        return true;
    }

    public bool Start(EntityUid user, EntityUid source, SkillMovementPlan plan, SkillMovementFlags flags = SkillMovementFlags.RequireGrounded, EntProtoId? skillId = null)
    {
        // This is a second line of defense. Core prevents another movement skill
        // from starting during an active movement sequence; the movement executor
        // must also never overwrite an execution started by another caller.
        if (!TryComp<SkillMovementComponent>(user, out var motion) || motion.Active ||
            !float.IsFinite(plan.Distance) || plan.Distance <= 0f ||
            !float.IsFinite(plan.Duration) || plan.Duration <= 0f ||
            !float.IsFinite(plan.Distance / plan.Duration) || plan.Distance / plan.Duration <= 0f ||
            !float.IsFinite(plan.Direction.X) || !float.IsFinite(plan.Direction.Y))
            return false;

        motion.Active = true;
        motion.Source = source;
        motion.SkillId = skillId;
        motion.Flags = flags;
        motion.Parent = plan.Parent;
        motion.Start = plan.Start;
        motion.LastPosition = plan.Start;
        motion.Direction = plan.Direction;
        motion.Distance = plan.Distance;
        motion.Speed = plan.Distance / plan.Duration;
        motion.RemainingSeconds = plan.Duration;
        motion.ExpectedTravel = 0f;
        Dirty(user, motion);
        RaiseLocalEvent(user, new SkillMovementStartedEvent(source, skillId));
        return true;
    }

    public bool IsMoving(EntityUid user) => TryComp<SkillMovementComponent>(user, out var motion) && motion.Active;

    /// <summary>Called by the ordinary mover at the actual physics substep, not at an assumed tick rate.</summary>
    public bool TryStep(EntityUid user, TransformComponent xform, PhysicsComponent body, float dt)
    {
        if (!TryComp<SkillMovementComponent>(user, out var motion) || !motion.Active)
            return false;
        if (dt <= 0f)
            return true;

        var flags = motion.Flags;
        if (xform.ParentUid != motion.Parent || HasComp<StunnedComponent>(user) || HasComp<KnockedDownComponent>(user) || !_blocker.CanMove(user) ||
            flags.HasFlag(SkillMovementFlags.RequireGrounded) && body.BodyStatus != BodyStatus.OnGround ||
            flags.HasFlag(SkillMovementFlags.RequireCombatMode) && !_combat.IsInCombatMode(user) ||
            flags.HasFlag(SkillMovementFlags.RequireHeldSource) && !_melee.IsAdvancedWeaponHeldOrSelected(user, motion.Source) ||
            flags.HasFlag(SkillMovementFlags.CancelOnBlock) && (_blocking.HasBlockCommitment(user, _timing.CurTime) || _blocking.HasStance(user)) ||
            flags.HasFlag(SkillMovementFlags.CancelOnPoiseBreak) && CompOrNull<PoiseComponent>(user)?.HasPoiseBreakPenalties == true)
        {
            CancelMotion(user, body);
            return true;
        }

        var stepTravel = Vector2.Dot(xform.LocalPosition - motion.LastPosition, motion.Direction);
        // Do not keep pushing against a contact or try to regain lost distance after a collision.
        if (motion.ExpectedTravel > Epsilon && stepTravel + 0.02f < motion.ExpectedTravel * 0.8f)
        {
            CancelMotion(user, body, SkillMovementEndReason.Collision);
            return true;
        }

        var covered = Vector2.Dot(xform.LocalPosition - motion.Start, motion.Direction);
        var remaining = motion.Distance - covered;
        if (remaining <= Epsilon || motion.RemainingSeconds <= Epsilon)
        {
            CancelMotion(user, body, SkillMovementEndReason.Completed);
            return true;
        }

        var stepDistance = MathF.Min(remaining, motion.Speed * MathF.Min(dt, motion.RemainingSeconds));
        var worldDirection = Vector2.TransformNormal(motion.Direction, _transform.GetWorldMatrix(motion.Parent));
        var desiredVelocity = worldDirection * (stepDistance / dt);
        // J = m * (target velocity - current velocity). The mover does not apply ordinary
        // acceleration/friction while this state is active. Physics still solves contacts.
        var impulse = body.Mass * (desiredVelocity - body.LinearVelocity);
        _physics.ApplyLinearImpulse(user, impulse, body: body);
        motion.LastPosition = xform.LocalPosition;
        motion.ExpectedTravel = stepDistance;
        motion.RemainingSeconds = MathF.Max(0f, motion.RemainingSeconds - dt);
        Dirty(user, motion);
        return true;
    }

    public void CancelMotion(EntityUid user, PhysicsComponent? body = null, SkillMovementEndReason reason = SkillMovementEndReason.Cancelled)
    {
        if (!TryComp<SkillMovementComponent>(user, out var motion) || !motion.Active)
            return;
        motion.Active = false;
        motion.RemainingSeconds = 0f;
        motion.ExpectedTravel = 0f;
        Dirty(user, motion);
        body ??= CompOrNull<PhysicsComponent>(user);
        if (body != null)
            _physics.SetLinearVelocity(user, Vector2.Zero, body: body);
        RaiseLocalEvent(user, new SkillMovementEndedEvent(motion.Source, motion.SkillId, reason));
    }
}
