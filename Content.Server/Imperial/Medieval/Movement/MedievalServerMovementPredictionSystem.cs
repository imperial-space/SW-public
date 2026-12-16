using System.Numerics;
using Content.Shared.Buckle.Components;
using Content.Shared.CCVar;
using Content.Shared.Gravity;
using Content.Shared.Imperial.Medieval.Grab.Components;
using Content.Shared.Imperial.Medieval.CombatSkills;
using Content.Shared.Imperial.Medieval.Sprint;
using Content.Shared.Maps;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using ServerTransformSystem = Robust.Server.GameObjects.TransformSystem;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using PhysicsTransform = Robust.Shared.Physics.Transform;

namespace Content.Server.Imperial.Medieval.Movement;

/// <summary>
/// Bounded server-only position lead for ordinary ground movement.
/// Applies changes in the lead, never the full lead on successive ticks.
/// </summary>
public sealed class MedievalServerMovementPredictionSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly ServerTransformSystem _transform = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly ITileDefinitionManager _tiles = default!;
    [Dependency] private readonly SharedGravitySystem _gravity = default!;
    [Dependency] private readonly SharedMoverController _mover = default!;
    [Dependency] private readonly RayCastSystem _casts = default!;

    private const float MaxLeadSeconds = 0.0666667f;
    private const float MaxLeadDistance = 0.25f;
    private const float MaxAdjustmentSpeed = 3f;
    private const float Epsilon = 0.0001f;
    private bool _enabled;
    private bool _debug;
    private float _leadTime;
    private float _safetyMargin;
    private bool _limitLeadByStoppingDistance;
    private float _fallbackSpeed;
    private float _minimumFriction;
    private float _physicsStep;
    private uint _physicsStepTick;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(SharedPhysicsSystem));
        Subs.CVar(_cfg, CCVars.MedievalServerMovementPrediction, value => _enabled = value, true);
        Subs.CVar(_cfg, CCVars.MedievalServerMovementPredictionTime, value =>
            _leadTime = float.IsFinite(value) ? Math.Clamp(value, 0f, MaxLeadSeconds) : 0f, true);
        Subs.CVar(_cfg, CCVars.MedievalServerMovementPredictionDebug, value => _debug = value, true);
        Subs.CVar(_cfg, CCVars.MedievalServerMovementPredictionSafetyMargin, value =>
            _safetyMargin = float.IsFinite(value) ? Math.Clamp(value, 0f, MaxLeadDistance) : 0.1f, true);
        Subs.CVar(_cfg, CCVars.MedievalServerMovementPredictionLimitByStoppingDistance, value =>
            _limitLeadByStoppingDistance = value, true);
        Subs.CVar(_cfg, CCVars.MedievalServerMovementPredictionFallbackSpeed, value =>
            _fallbackSpeed = float.IsFinite(value) ? Math.Clamp(value, 0.1f, MaxAdjustmentSpeed) : 1f, true);
        Subs.CVar(_cfg, CCVars.MinFriction, value => _minimumFriction = value, true);
        SubscribeLocalEvent<PhysicsUpdateAfterSolveEvent>(OnAfterSolve);
        _transform.OwnerNetworkLocalPosition += OnOwnerNetworkLocalPosition;
    }

    public override void Shutdown()
    {
        _transform.OwnerNetworkLocalPosition -= OnOwnerNetworkLocalPosition;
        base.Shutdown();
    }

    // Called during owner snapshot serialization. Read-only: PVS can generate states in parallel.
    // Do not gate on _enabled: a residual lead must still be excluded while it retires.
    private void OnOwnerNetworkLocalPosition(EntityUid uid, TransformComponent xform, ref Vector2 position)
    {
        if (TryComp<ServerMovementLeadComponent>(uid, out var lead) && lead.Parent == xform.ParentUid)
            position -= lead.Offset;
    }

    private void OnAfterSolve(ref PhysicsUpdateAfterSolveEvent ev)
    {
        if (ev.Prediction)
            return;

        // The actual physics substep can differ from the server tick duration.
        _physicsStep = ev.DeltaTime;
        _physicsStepTick = _timing.CurTick.Value;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (!_timing.InSimulation || frameTime <= 0f)
            return;

        // Create bookkeeping only for controlled medieval movers while enabled.
        if (_enabled)
        {
            var players = EntityQueryEnumerator<ActorComponent, MedievalSprintComponent, InputMoverComponent>();
            while (players.MoveNext(out var uid, out _, out _, out _))
            {
                if (!HasComp<ServerMovementLeadComponent>(uid))
                    EnsureComp<ServerMovementLeadComponent>(uid);
            }
        }

        // Existing leads must be retired even after the CVar is disabled or a player detaches.
        var query = EntityQueryEnumerator<ServerMovementLeadComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var lead, out var xform))
        {
            var status = UpdateLead(uid, lead, xform, frameTime);
            if (_debug && HasComp<ActorComponent>(uid) &&
                (_timing.CurTick.Value % 10 == 0 || status.StartsWith("retiring_", StringComparison.Ordinal)))
                Log.Info($"SERVER_MOVEMENT_LEAD tick={_timing.CurTick.Value} entity={GetNetEntity(uid)} " +
                    $"actual={xform.LocalPosition} owner={xform.LocalPosition - lead.Offset} " +
                    $"lead={lead.Offset} length={lead.Offset.Length():F4} status={status}");
            if (lead.Offset == Vector2.Zero && (!_enabled || !HasComp<ActorComponent>(uid)))
                RemCompDeferred<ServerMovementLeadComponent>(uid);
        }
    }

    private string UpdateLead(EntityUid uid, ServerMovementLeadComponent lead, TransformComponent xform, float dt)
    {
        var tick = _timing.CurTick.Value;
        if (!lead.Sampled || lead.Parent != xform.ParentUid)
        {
            // A new coordinate space is a new baseline, not a transferable movement offset.
            ResetSample(uid, lead, xform, tick);
            return "resampled";
        }

        // Skill motion is a real predicted displacement, not ordinary walking lead.
        // Keep the existing owner-snapshot offset coherent; retire it through the original path later.
        if (TryComp<EvasiveDashMotionComponent>(uid, out var dash) && dash.Active)
        {
            Remember(lead, xform, tick);
            return "skill_dash";
        }

        var displacement = xform.LocalPosition - lead.LastPosition;
        var contiguous = tick == lead.LastTick + 1;
        var discontinuity = displacement.LengthSquared() > MathF.Pow(MathF.Max(0.5f, 8f * dt), 2);
        if (!float.IsFinite(displacement.X) || !float.IsFinite(displacement.Y) || discontinuity)
        {
            // Teleports and large external displacements cannot be treated as normal movement.
            ResetSample(uid, lead, xform, tick);
            return "resampled";
        }

        if (!CanAdjust(uid, xform, out var body, out var grid, out var gridComp))
        {
            Remember(lead, xform, tick);
            return "ineligible_or_contact";
        }

        var target = Vector2.Zero;
        var stopping = false;
        if (_enabled && contiguous && TryComp<ActorComponent>(uid, out var actor) &&
            HasComp<MedievalSprintComponent>(uid) && TryComp<InputMoverComponent>(uid, out var input))
        {
            var buttons = SharedMoverController.GetNormalizedMovement(input.HeldMoveButtons);
            stopping = (buttons & MoveButtons.AnyDirection) == MoveButtons.None;
            target = DesiredLead(uid, input, body, grid, gridComp, xform, displacement, dt,
                actor.PlayerSession.Channel.Ping);
        }

        if (target == Vector2.Zero && lead.Offset != Vector2.Zero)
        {
            var status = RetireLead(uid, lead, xform, body, grid, gridComp,
                contiguous ? displacement : Vector2.Zero, dt, stopping);
            Remember(lead, xform, tick);
            return status;
        }

        var adjusted = false;
        var delta = target - lead.Offset;
        var distance = delta.Length();
        if (distance > Epsilon)
        {
            var limit = MaxAdjustmentSpeed * dt;
            if (distance > limit)
                delta *= limit / distance;
            adjusted = TryAdjust(uid, lead, xform, grid, gridComp, delta);
        }

        Remember(lead, xform, tick);
        if (adjusted)
            return "adjusted";
        return distance <= Epsilon ? "stable" : "sweep_blocked";
    }

    private Vector2 DesiredLead(EntityUid uid, InputMoverComponent input, PhysicsComponent body,
        EntityUid grid, MapGridComponent gridComp, TransformComponent xform,
        Vector2 displacement, float dt, int pingMs)
    {
        if (!_mover.CanApplyMobMovement(uid, input, body, out var helpless) || helpless)
            return Vector2.Zero;

        var buttons = SharedMoverController.GetNormalizedMovement(input.HeldMoveButtons);
        if ((buttons & MoveButtons.AnyDirection) == MoveButtons.None)
            return Vector2.Zero;

        // Use the actual server mover's wish vector and the measured solved motion.
        // A force, collision, or abrupt change in direction must not become extra speed.
        var wish = Vector2.TransformNormal(input.WishDir, _transform.GetInvWorldMatrix(grid));
        var travelled = displacement.Length();
        var wishSpeed = wish.Length();
        var solvedSpeed = body.LinearVelocity.Length();
        if (!float.IsFinite(wishSpeed) || !float.IsFinite(solvedSpeed) ||
            travelled <= Epsilon || wishSpeed <= Epsilon || solvedSpeed <= Epsilon)
            return Vector2.Zero;

        var direction = displacement / travelled;
        if (Vector2.Dot(direction, wish / wishSpeed) < 0.95f)
            return Vector2.Zero;

        var measuredSpeed = travelled / dt;
        if (measuredSpeed > wishSpeed + 0.2f || solvedSpeed > wishSpeed + 0.2f)
            return Vector2.Zero;

        var speed = MathF.Min(measuredSpeed, MathF.Min(solvedSpeed, wishSpeed));
        // Half RTT estimates the owner's lead; it is not an observed owner position.
        // Leave a configurable gap before applying the existing time/distance caps.
        var estimatedOwnerLead = speed * MathF.Max(0f, pingMs) / 2000f;
        var requested = MathF.Max(0f, estimatedOwnerLead - _safetyMargin);
        var distance = MathF.Min(requested, MathF.Min(MaxLeadDistance, speed * _leadTime));
        // Optional conservative cap. Retirement still uses stopping distance even when disabled.
        if (_limitLeadByStoppingDistance)
            distance = MathF.Min(distance, StoppingDistance(uid, grid, gridComp, xform, speed));
        return direction * distance;
    }

    private string RetireLead(EntityUid uid, ServerMovementLeadComponent lead, TransformComponent xform,
        PhysicsComponent body, EntityUid grid, MapGridComponent gridComp, Vector2 displacement,
        float dt, bool stopping)
    {
        var length = lead.Offset.Length();
        var direction = lead.Offset / length;

        // The ordinary physics step has already advanced the baseline. Spend that movement
        // reducing the lead instead of letting the actual server position overshoot farther.
        var forward = MathF.Max(0f, Vector2.Dot(displacement, direction));
        var natural = MathF.Min(length, forward);
        var remaining = length - natural;

        // If normal braking is still in progress, reserve the estimated future travel.
        // If that cannot cover the remaining lead, slowly repay the excess backwards.
        var future = 0f;
        if (stopping && remaining > 0f)
        {
            var speed = MathF.Min(body.LinearVelocity.Length(), forward / dt);
            future = StoppingDistance(uid, grid, gridComp, xform, speed);
        }

        var excess = MathF.Max(0f, remaining - future);
        var fallback = MathF.Min(excess, _fallbackSpeed * dt);
        var repayment = MathF.Min(length, natural + fallback);
        if (repayment <= 0f)
            return "retiring_wait";

        // Exact zero at the end avoids keeping a tiny hidden offset indefinitely.
        var delta = repayment >= length ? -lead.Offset : -direction * repayment;
        if (!TryAdjust(uid, lead, xform, grid, gridComp, delta))
            return "retiring_blocked";

        return fallback > Epsilon ? "retiring_backward" : "retiring_forward";
    }

    private float StoppingDistance(EntityUid uid, EntityUid grid, MapGridComponent gridComp,
        TransformComponent xform, float speed)
    {
        if (_physicsStepTick != _timing.CurTick.Value || !float.IsFinite(_physicsStep) ||
            _physicsStep <= 0f || !float.IsFinite(speed) || speed <= Epsilon)
            return 0f;

        if (!_map.TryGetTileRef(grid, gridComp, xform.Coordinates, out var tile) || tile.Tile.IsEmpty)
            return 0f;

        TryComp<MovementSpeedModifierComponent>(uid, out var movement);
        var tileDef = (ContentTileDefinition) _tiles[tile.Tile.TypeId];
        var friction = (movement?.FrictionNoInput ?? MovementSpeedModifierComponent.DefaultFrictionNoInput)
            * tileDef.Friction;
        friction = MathF.Max(friction, _minimumFriction);
        var minimum = movement?.MinimumFrictionSpeed ?? MovementSpeedModifierComponent.DefaultMinimumFrictionSpeed;
        if (!float.IsFinite(friction) || !float.IsFinite(minimum) || speed <= MathF.Max(0f, minimum))
            return 0f;

        // Same discrete friction as SharedMoverController. For ordinary kinematic controllers
        // the audit shows no extra solver damping. Sum the geometric travel after friction,
        // conservatively excluding the tiny low-speed tail. Surface changes/contacts can
        // shorten real travel; the measured-displacement retirement and fallback handle that.
        var retain = Math.Clamp(1f - _physicsStep * friction, 0f, 1f);
        if (retain >= 1f)
            return MaxLeadDistance;

        var distance = MathF.Max(0f, speed * retain - MathF.Max(0f, minimum))
            * _physicsStep / (1f - retain);
        return MathF.Min(MaxLeadDistance, distance);
    }

    private bool CanAdjust(EntityUid uid, TransformComponent xform, out PhysicsComponent body,
        out EntityUid grid, out MapGridComponent gridComp)
    {
        body = default!;
        grid = default;
        gridComp = default!;
        if (TerminatingOrDeleted(uid) || xform.Anchored || xform.MapUid == null)
            return false;

        if ((MetaData(uid).Flags & (MetaDataFlags.InContainer | MetaDataFlags.Detached)) != 0)
            return false;

        if (xform.GridUid is not { } gridUid || xform.ParentUid != gridUid ||
            !TryComp<MapGridComponent>(gridUid, out var mapGrid))
            return false;

        if (!TryComp<PhysicsComponent>(gridUid, out var gridBody) ||
            gridBody.LinearVelocity.LengthSquared() > Epsilon * Epsilon ||
            MathF.Abs(gridBody.AngularVelocity) > Epsilon)
            return false;

        if (!TryComp<PhysicsComponent>(uid, out var physics) ||
            physics.BodyType != BodyType.KinematicController || !physics.CanCollide ||
            physics.BodyStatus != BodyStatus.OnGround || _gravity.IsWeightless(uid))
            return false;

        if (HasComp<RelayInputMoverComponent>(uid) || HasComp<MovementRelayTargetComponent>(uid))
            return false;
        if (TryComp<BuckleComponent>(uid, out var buckle) && buckle.Buckled)
            return false;
        if (TryComp<JointComponent>(uid, out var joint) && joint.JointCount > 0)
            return false;
        if (TryComp<GrabbableComponent>(uid, out var grab) && grab.Grabber != null)
            return false;
        if (TryComp<Content.Shared.Movement.Pulling.Components.PullableComponent>(uid, out var pullable) && pullable.BeingPulled)
            return false;

        // Shape casts do not reliably resolve initial overlap. Refuse adjustment near existing contacts.
        if (_physics.IsInContact(physics, approximate: true))
            return false;

        body = physics;
        grid = gridUid;
        gridComp = mapGrid;
        return true;
    }

    private bool TryAdjust(EntityUid uid, ServerMovementLeadComponent lead, TransformComponent xform,
        EntityUid grid, MapGridComponent gridComp, Vector2 delta)
    {
        if (delta == Vector2.Zero || !float.IsFinite(delta.X) || !float.IsFinite(delta.Y))
            return false;

        var position = xform.LocalPosition;
        var baseline = position - lead.Offset;
        if (!HasFloor(grid, gridComp, position + delta) || !HasFloor(grid, gridComp, baseline))
            return false;
        if (!CanSweep(uid, xform, grid, delta))
            return false;

        // Never transfer an already-applied lead into the client's snapshot baseline.
        // Actual physics velocity is not changed. Only this tick's lead difference is moved.
        _transform.SetLocalPosition(uid, position + delta, xform);
        if (xform.ParentUid != grid)
        {
            ResetSample(uid, lead, xform, _timing.CurTick.Value);
            return false;
        }

        lead.Offset = xform.LocalPosition - baseline;
        return true;
    }

    private bool HasFloor(EntityUid grid, MapGridComponent comp, Vector2 position)
    {
        return _map.TryGetTileRef(grid, comp, new EntityCoordinates(grid, position), out var tile) &&
            !tile.Tile.IsEmpty;
    }

    private bool CanSweep(EntityUid uid, TransformComponent xform, EntityUid grid, Vector2 delta)
    {
        if (!TryComp<FixturesComponent>(uid, out var fixtures) ||
            !TryComp<BroadphaseComponent>(grid, out var gridBroadphase) ||
            xform.MapUid is not { } map || !TryComp<BroadphaseComponent>(map, out var mapBroadphase))
            return false;

        var (worldPosition, worldRotation) = _transform.GetWorldPositionRotation(xform);
        var worldDelta = Vector2.TransformNormal(delta, _transform.GetWorldMatrix(grid));
        var worldOrigin = new PhysicsTransform(worldPosition, worldRotation);
        var gridOrigin = new PhysicsTransform(xform.LocalPosition, xform.LocalRotation);
        var (_, mapRotation) = _transform.GetWorldPositionRotation(map);
        var mapOrigin = new PhysicsTransform(Vector2.Transform(worldPosition, _transform.GetInvWorldMatrix(map)),
            worldRotation - mapRotation);
        var mapDelta = Vector2.TransformNormal(worldDelta, _transform.GetInvWorldMatrix(map));
        var filter = new QueryFilter { MaskBits = -1, IsIgnored = other => other == uid };
        var foundHard = false;

        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (!fixture.Hard)
                continue;
            // Restrict the first experiment to the normal circular character body.
            if (fixture.Shape is not PhysShapeCircle circle)
                return false;
            foundHard = true;

            // Conservative: any hard fixture blocks the extra displacement, even if normal movement
            // could pass it. Query the current grid and map explicitly (older map casts can miss these).
            var gridHit = new RayResult();
            _casts.CastShape((grid, gridBroadphase), ref gridHit, circle, gridOrigin, delta, filter,
                RayCastSystem.RayCastAllCallback);
            if (gridHit.Hit)
                return false;

            var mapHit = new RayResult();
            _casts.CastShape((map, mapBroadphase), ref mapHit, circle, mapOrigin, mapDelta, filter,
                RayCastSystem.RayCastAllCallback);
            if (mapHit.Hit)
                return false;

            // Also look for nearby other grids in map space.
            if (_casts.CastShape(xform.MapID, circle, worldOrigin, worldDelta, filter,
                    RayCastSystem.RayCastAllCallback).Hit)
                return false;
        }
        return foundHard;
    }

    private void ResetSample(EntityUid uid, ServerMovementLeadComponent lead, TransformComponent xform, uint tick)
    {
        if (lead.Offset != Vector2.Zero)
        {
            lead.Offset = Vector2.Zero;
            Dirty(uid, xform);
        }
        Remember(lead, xform, tick);
    }

    private static void Remember(ServerMovementLeadComponent lead, TransformComponent xform, uint tick)
    {
        lead.Parent = xform.ParentUid;
        lead.LastPosition = xform.LocalPosition;
        lead.LastTick = tick;
        lead.Sampled = true;
    }
}
