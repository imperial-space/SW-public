using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Hands.EntitySystems;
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
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

public sealed class EvasiveDashSystem : EntitySystem
{
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly MedievalBlockingSystem _blocking = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private const float Epsilon = 0.001f;
    public readonly record struct DashPlan(EntityUid Parent, Vector2 Start, Vector2 Direction, float Distance, float Duration);

    public override void Initialize()
    {
        SubscribeLocalEvent<EvasiveDashMotionComponent, CanDashEvent>(OnNormalDashAttempt);
    }

    private void OnNormalDashAttempt(Entity<EvasiveDashMotionComponent> ent, ref CanDashEvent args)
    {
        if (ent.Comp.Active)
            args.Cancelled = true;
    }

    public bool TryPrepare(EntityUid user, EntityCoordinates target, float maxDistance, float duration, out DashPlan plan)
    {
        plan = default;
        if (!target.IsValid(EntityManager) || !TryComp<PhysicsComponent>(user, out var body) ||
            body.BodyStatus != BodyStatus.OnGround || !float.IsFinite(body.Mass) || body.Mass <= 0f ||
            !TryComp<InputMoverComponent>(user, out var mover) || !mover.CanMove ||
            HasComp<RelayInputMoverComponent>(user) || HasComp<MovementRelayTargetComponent>(user) ||
            CompOrNull<PullableComponent>(user)?.BeingPulled == true || !_blocker.CanMove(user) ||
            CompOrNull<StandingStateComponent>(user)?.Standing == false ||
            CompOrNull<MedievalDashComponent>(user)?.IsDashing == true ||
            !TryComp<EvasiveDashMotionComponent>(user, out var motion) || motion.Active)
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
        plan = new DashPlan(xform.ParentUid, xform.LocalPosition, offset / length, MathF.Min(length, maxDistance), duration);
        return true;
    }

    public void Start(EntityUid user, EntityUid weapon, DashPlan plan)
    {
        var motion = Comp<EvasiveDashMotionComponent>(user);
        motion.Active = true;
        motion.Weapon = weapon;
        motion.Parent = plan.Parent;
        motion.Start = plan.Start;
        motion.LastPosition = plan.Start;
        motion.Direction = plan.Direction;
        motion.Distance = plan.Distance;
        motion.Speed = plan.Distance / plan.Duration;
        motion.RemainingSeconds = plan.Duration;
        motion.ExpectedTravel = 0f;
        Dirty(user, motion);
    }

    /// <summary>Called by the ordinary mover at the actual physics substep, not at an assumed tick rate.</summary>
    public bool TryStep(EntityUid user, TransformComponent xform, PhysicsComponent body, float dt)
    {
        if (!TryComp<EvasiveDashMotionComponent>(user, out var motion) || !motion.Active)
            return false;
        if (dt <= 0f)
            return true;

        if (xform.ParentUid != motion.Parent || body.BodyStatus != BodyStatus.OnGround ||
            !_combat.IsInCombatMode(user) || _hands.GetActiveItem(user) != motion.Weapon ||
            _blocking.HasBlockCommitment(user, _timing.CurTime) || _blocking.HasStance(user) ||
            CompOrNull<PoiseComponent>(user)?.HasPoiseBreakPenalties == true)
        {
            CancelMotion(user, body);
            return true;
        }

        var stepTravel = Vector2.Dot(xform.LocalPosition - motion.LastPosition, motion.Direction);
        // Do not keep pushing against a contact or try to regain lost distance after a collision.
        if (motion.ExpectedTravel > Epsilon && stepTravel + 0.02f < motion.ExpectedTravel * 0.8f)
        {
            CancelMotion(user, body);
            return true;
        }

        var covered = Vector2.Dot(xform.LocalPosition - motion.Start, motion.Direction);
        var remaining = motion.Distance - covered;
        if (remaining <= Epsilon || motion.RemainingSeconds <= Epsilon)
        {
            CancelMotion(user, body);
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

    public void CancelMotion(EntityUid user, PhysicsComponent? body)
    {
        if (!TryComp<EvasiveDashMotionComponent>(user, out var motion) || !motion.Active)
            return;
        motion.Active = false;
        motion.RemainingSeconds = 0f;
        motion.ExpectedTravel = 0f;
        Dirty(user, motion);
        if (body != null)
            _physics.SetLinearVelocity(user, Vector2.Zero, body: body);
    }
}
