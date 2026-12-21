using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.Alert;
using Content.Shared.Damage.Systems;
using Content.Shared.Friction;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.MedievalNotAllowDash.Components;
using Content.Shared.Imperial.PhaseSpace;
using Content.Shared.Input;
using Content.Shared.Movement.Systems;
using Content.Shared.Standing;
using Robust.Shared.Input.Binding;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Dash;

public sealed partial class MedievalDashSystem : EntitySystem
{
    [Dependency] private readonly ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly RayCastSystem _rayCast = default!;
    [Dependency] private readonly SharedHandsSystem _handsSystem = default!;
    [Dependency] private readonly SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private readonly SharedStaminaSystem _staminaSystem = default!;
    [Dependency] private readonly SharedTransformSystem _transformSystem = default!;
    [Dependency] private readonly AlertsSystem _alerts = default!;

    private EntityQuery<FixturesComponent> _fixturesQuery;
    private EntityQuery<MedievalNotAllowDashComponent> _notAllowDashQuery;
    private EntityQuery<PhysicsComponent> _physicsQuery;
    private EntityQuery<StandingStateComponent> _standingQuery;
    private EntityQuery<TransformComponent> _xformQuery;

    private const float SkinWidth = 0.01f;
    private const float StopSpeedSquared = 0.04f;

    public override void Initialize()
    {
        base.Initialize();

        _fixturesQuery = GetEntityQuery<FixturesComponent>();
        _notAllowDashQuery = GetEntityQuery<MedievalNotAllowDashComponent>();
        _physicsQuery = GetEntityQuery<PhysicsComponent>();
        _standingQuery = GetEntityQuery<StandingStateComponent>();
        _xformQuery = GetEntityQuery<TransformComponent>();

        CommandBinds.Builder
            .Bind(ContentKeyFunctions.MedievalDash, new PointerInputCmdHandler(DashButtonPressed))
            .Register<MedievalDashSystem>();

        SubscribeLocalEvent<PhysicsUpdateBeforeSolveEvent>(
            OnPhysicsBeforeSolve,
            after: [typeof(SharedMoverController), typeof(TileFrictionController)]);
        SubscribeLocalEvent<PhysicsUpdateAfterSolveEvent>(OnPhysicsAfterSolve);
        SubscribeLocalEvent<MedievalDashComponent, ComponentShutdown>(OnDashShutdown);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        CommandBinds.Unregister<MedievalDashSystem>();
    }

    private void OnDashShutdown(EntityUid uid, MedievalDashComponent component, ComponentShutdown args)
    {
        if (!component.IsDashing)
            return;

        component.IsDashing = false;
        component.StoppedByObstacle = false;
        RemComp<PhaseSpaceShadowComponent>(uid);
    }

    private void OnPhysicsBeforeSolve(ref PhysicsUpdateBeforeSolveEvent ev)
    {
        if (ev.DeltaTime <= 0f)
            return;

        var query = EntityQueryEnumerator<MedievalDashComponent, PhysicsComponent, FixturesComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var dash, out var physics, out var fixtures, out var xform))
        {
            if (!dash.IsDashing || (ev.Prediction && !physics.Predict))
                continue;

            dash.StoppedByObstacle = false;

            if (!physics.CanCollide || xform.MapID == MapId.Nullspace)
                continue;

            var stepDelta = physics.LinearVelocity * ev.DeltaTime;
            var stepDistance = stepDelta.Length();
            if (stepDistance <= 1e-4f)
                continue;

            var stepDir = stepDelta / stepDistance;
            if (!TryGetMaxDashDistance(uid, physics, fixtures, xform, stepDir, stepDistance, out var allowedDistance))
                continue;

            var clampedVel = allowedDistance > 0.001f
                ? stepDir * (allowedDistance / ev.DeltaTime)
                : Vector2.Zero;

            _physicsSystem.SetLinearVelocity(uid, clampedVel, body: physics);
            dash.StoppedByObstacle = true;
        }
    }

    private void OnPhysicsAfterSolve(ref PhysicsUpdateAfterSolveEvent ev)
    {
        var curTime = _physicsSystem.EffectiveCurTime ?? _timing.CurTime;
        var query = EntityQueryEnumerator<MedievalDashComponent, PhysicsComponent>();

        while (query.MoveNext(out var uid, out var dash, out var physics))
        {
            if (!dash.IsDashing || (ev.Prediction && !physics.Predict))
                continue;

            if (dash.StoppedByObstacle)
            {
                _physicsSystem.SetLinearVelocity(uid, Vector2.Zero, body: physics);
                EndDash(uid, dash);
                continue;
            }

            if (curTime >= dash.DashEndTime || physics.LinearVelocity.LengthSquared() < StopSpeedSquared)
                EndDash(uid, dash);
        }
    }

    private void EndDash(EntityUid uid, MedievalDashComponent dash)
    {
        dash.IsDashing = false;
        dash.StoppedByObstacle = false;
        Dirty(uid, dash);

        var ev = new DashEndedEvent();
        RaiseLocalEvent(uid, ref ev);

        RemComp<PhaseSpaceShadowComponent>(uid);
    }

    private bool DashButtonPressed(ICommonSession? playerSession, EntityCoordinates coordinates, EntityUid entity)
    {
        TryDash(playerSession);
        return false;
    }

    public bool CanDash(EntityUid uid, [NotNullWhen(true)] out MedievalDashComponent? component)
    {
        if (!TryComp(uid, out component) || component.Force <= 0f)
            return false;

        var isSimulationTick = _timing.CurTick == component.DashButtonPressedTick;
        if ((component.IsDashing || _timing.CurTime < component.NextDash) && !isSimulationTick)
            return false;

        if (!_actionBlockerSystem.CanMove(uid))
            return false;

        foreach (var entity in _lookup.GetEntitiesInRange(Transform(uid).Coordinates, 0.35f))
        {
            if (_notAllowDashQuery.HasComp(entity))
                return false;
        }

        if (_standingQuery.TryComp(uid, out var standing) &&
            !standing.Standing &&
            _handsSystem.GetEmptyHandCount(uid) == 0)
        {
            return false;
        }

        var ev = new CanDashEvent();
        RaiseLocalEvent(uid, ref ev);
        return !ev.Cancelled;
    }

    public bool TryDash(ICommonSession? playerSession, Vector2? targetPos = null)
    {
        if (playerSession?.AttachedEntity is not { Valid: true } player || !Exists(player))
            return false;

        return TryDash(player, targetPos);
    }

    public bool TryDash(EntityUid uid, Vector2? targetPos = null)
    {
        if (!CanDash(uid, out var component))
            return false;

        if (!_physicsQuery.TryComp(uid, out var physics) || physics.Mass <= 0f)
            return false;

        if (!component.RequiredBodyStatus.Contains(physics.BodyStatus))
            return false;

        var rawDirection = targetPos == null
            ? physics.LinearVelocity
            : targetPos.Value - _transformSystem.GetWorldPosition(uid);

        if (rawDirection.LengthSquared() <= 1e-6f)
            return false;

        var distEv = new CheckDashDistanceModifiersEvent(1f);
        RaiseLocalEvent(uid, ref distEv);
        var distanceModifier = MathF.Max(0f, distEv.Modifier);
        if (distanceModifier <= 0f)
            return false;

        var staminaEv = new CheckDashStaminaCostModifiersEvent(1f);
        RaiseLocalEvent(uid, ref staminaEv);
        var staminaCost = MathF.Max(0f, component.StaminaDamage * staminaEv.Modifier);
        if (!_staminaSystem.TryTakeStamina(uid, staminaCost, ignoreResist: true))
            return false;

        var direction = Vector2.Normalize(rawDirection);
        var impulse = direction * (component.Force * 2f * MathF.Sqrt(2f) * distanceModifier);
        var dashTime = TimeSpan.FromSeconds(component.Force / 990f / physics.Mass);

        _physicsSystem.ApplyLinearImpulse(uid, impulse, null, physics);

        var shadow = EnsureComp<PhaseSpaceShadowComponent>(uid);
        shadow.ShadowUpdateRate = TimeSpan.Zero;
        shadow.PositionUpdateRate = TimeSpan.Zero;

        var cooldownEv = new CheckDashCooldownModifiersEvent(1f);
        RaiseLocalEvent(uid, ref cooldownEv, true);

        var curTime = _timing.CurTime;
        component.DashEndTime = curTime + dashTime;
        var dashCooldown = MathF.Max(0.5f, component.DashReloadTime + cooldownEv.Modifier);
        component.NextDash = curTime + TimeSpan.FromSeconds(dashCooldown);
        component.DashButtonPressedTick = _timing.CurTick;
        component.IsDashing = true;
        component.StoppedByObstacle = false;
        Dirty(uid, component);

        _alerts.ShowAlert(uid, component.DashAlert, cooldown: (curTime, component.NextDash), autoRemove: true);

        var startEv = new DashStartedEvent();
        RaiseLocalEvent(uid, ref startEv);
        return true;
    }

    private bool TryGetMaxDashDistance(
        EntityUid uid,
        PhysicsComponent body,
        FixturesComponent fixtures,
        TransformComponent xform,
        Vector2 direction,
        float desiredDistance,
        out float allowedDistance)
    {
        allowedDistance = desiredDistance;
        if (xform.MapID == MapId.Nullspace || fixtures.FixtureCount == 0)
            return false;

        var originTransform = _physicsSystem.GetPhysicsTransform(uid, xform);
        if (IsTouchingObstacleAhead(uid, body, fixtures, xform, originTransform, direction))
        {
            allowedDistance = 0f;
            return true;
        }

        var sweepDistance = desiredDistance + SkinWidth;
        var translation = direction * sweepDistance;
        var ignored = (EntityUid other) => ShouldIgnoreObstacle(uid, body, other);
        var blocked = false;

        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (!fixture.Hard || fixture.CollisionMask == 0)
                continue;

            var castShape = GetCastableShape(fixture.Shape);
            if (castShape == null)
                continue;

            var filter = new QueryFilter
            {
                MaskBits = fixture.CollisionMask,
                Flags = QueryFlags.Dynamic | QueryFlags.Static,
                IsIgnored = ignored
            };

            var result = _rayCast.CastShape(
                xform.MapID,
                castShape,
                originTransform,
                translation,
                filter,
                RayCastSystem.RayCastClosestCallback);

            if (!result.Hit)
                continue;

            foreach (var hit in result.Results)
            {
                var dist = MathF.Max(0f, hit.Fraction * sweepDistance - SkinWidth);
                if (dist < allowedDistance)
                {
                    allowedDistance = dist;
                    blocked = true;
                }
            }
        }

        return blocked;
    }

    private bool IsTouchingObstacleAhead(
        EntityUid uid,
        PhysicsComponent body,
        FixturesComponent fixtures,
        TransformComponent xform,
        Transform originTransform,
        Vector2 direction)
    {
        var combinedMask = 0;
        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (fixture.Hard)
                combinedMask |= fixture.CollisionMask;
        }

        if (combinedMask == 0)
            return false;

        var originCoords = new MapCoordinates(originTransform.Position, xform.MapID);

        foreach (var other in _physicsSystem.GetEntitiesIntersectingBody(uid, combinedMask, approximate: true, body, fixtures, xform))
        {
            if (ShouldIgnoreObstacle(uid, body, other) ||
                !_physicsQuery.TryComp(other, out var otherBody) ||
                !_fixturesQuery.TryComp(other, out var otherFixtures) ||
                !_xformQuery.TryComp(other, out var otherXform))
            {
                continue;
            }

            if (!_physicsSystem.TryGetNearest(
                    uid, other, out _, out _, out var dist,
                    originTransform, _physicsSystem.GetPhysicsTransform(other, otherXform),
                    fixtures, otherFixtures, body, otherBody) ||
                dist > SkinWidth)
            {
                continue;
            }

            if (!_physicsSystem.TryGetNearest(other, originCoords, out var wallPoint, out var centerDist, otherXform, otherFixtures, otherBody) ||
                centerDist <= 1e-4f ||
                Vector2.Dot((wallPoint - originTransform.Position) / centerDist, direction) > 0.02f)
            {
                return true;
            }
        }

        return false;
    }

    private bool ShouldIgnoreObstacle(EntityUid self, PhysicsComponent selfBody, EntityUid other)
    {
        if (other == self || !_physicsQuery.TryComp(other, out var otherBody) || !otherBody.CanCollide)
            return true;

        if ((selfBody.BodyType & (BodyType.Kinematic | BodyType.Static)) != 0 &&
            (otherBody.BodyType & (BodyType.Kinematic | BodyType.Static)) != 0)
            return true;

        if (selfBody.BodyType == BodyType.KinematicController &&
            otherBody.BodyType == BodyType.KinematicController)
            return true;

        if (_xformQuery.TryComp(self, out var selfXform) && other == selfXform.ParentUid && otherBody.BodyType == BodyType.Static)
            return true;

        return false;
    }

    private static IPhysShape? GetCastableShape(IPhysShape shape)
    {
        if (shape is PhysShapeCircle or PolygonShape)
            return shape;

        if (shape is PhysShapeAabb aabb)
        {
            var poly = new PolygonShape();
            poly.SetAsBox(aabb.LocalBounds);
            return poly;
        }

        return shape.ShapeType == ShapeType.Polygon ? shape : null;
    }
}
