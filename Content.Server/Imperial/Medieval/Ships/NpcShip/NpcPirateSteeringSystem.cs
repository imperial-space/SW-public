using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Server.NPC.Events;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Doors.Components;
using Content.Shared.Interaction;
using Content.Shared.NPC;
using Content.Shared.Physics;
using Content.Shared.Prying.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Ships.NpcShip;

/// <summary>
/// Extra steering recovery and door handling for the crews of NPC ships.
/// Keeps the global NPC steering systems untouched; these tweaks only run for
/// entities with <see cref="NpcShipCrewComponent"/>.
/// </summary>
public sealed class NpcPirateSteeringSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly PryingSystem _prying = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;

    private readonly HashSet<EntityUid> _doorCandidates = new();

    public override void Initialize()
    {
        base.Initialize();

        UpdatesAfter.Add(typeof(NPCSteeringSystem));
        SubscribeLocalEvent<NpcShipCrewComponent, NPCSteeringEvent>(OnCrewSteering);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Recover a pirate crew member that was stopped by an invalid path node on the previous tick.
        // The global steering system returns before raising NPCSteeringEvent once status is NoPath,
        // so this needs to run outside of that event as well.
        var query = EntityQueryEnumerator<NpcShipCrewComponent, NPCSteeringComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var steering, out var xform))
        {
            if (steering.Status != SteeringStatus.NoPath ||
                steering.CurrentPath.Count == 0 ||
                steering.CurrentPath.TryPeek(out var node) && node.IsValid())
            {
                continue;
            }

            ResumeAfterInvalidPath(steering, xform);
        }
    }

    private void OnCrewSteering(
        EntityUid uid,
        NpcShipCrewComponent component,
        ref NPCSteeringEvent args)
    {
        var steering = args.Steering;

        if (steering.CurrentPath.Count > 0 &&
            steering.CurrentPath.TryPeek(out var node) &&
            !node.IsValid())
        {
            ResumeAfterInvalidPath(steering, args.Transform);
        }

        if (steering.CanSeek)
            HandleDoorNode(uid, steering, args.Transform);
    }

    private void ResumeAfterInvalidPath(NPCSteeringComponent steering, TransformComponent xform)
    {
        while (steering.CurrentPath.Count > 0 &&
               steering.CurrentPath.TryPeek(out var node) &&
               !node.IsValid())
        {
            steering.CurrentPath.Dequeue();
        }

        // We cannot call the private path-request method from here, so clear the remaining stale
        // route and let the normal steering tick request a fresh path.
        steering.CurrentPath.Clear();
        steering.PathfindToken?.Cancel();
        steering.PathfindToken = null;
        steering.Status = SteeringStatus.Moving;
        steering.LastStuckCoordinates = xform.Coordinates;
        steering.LastStuckTime = _timing.CurTime;
        steering.LastProgressCoordinates = xform.Coordinates;
        steering.LastProgressTime = _timing.CurTime;
    }

    private void HandleDoorNode(EntityUid uid, NPCSteeringComponent steering, TransformComponent xform)
    {
        if (!steering.CurrentPath.TryPeek(out var poly) ||
            (poly.Data.Flags & PathfindingBreadcrumbFlag.Door) == 0x0)
        {
            return;
        }

        if (steering.DoAfterId is { } activeId)
        {
            var activeStatus = _doAfter.GetStatus(activeId);
            if (activeStatus is DoAfterStatus.Running or DoAfterStatus.Cancelled)
                return;
        }

        if (!xform.Coordinates.TryDistance(EntityManager, poly.Coordinates, out var distance))
            return;

        var arrivalRange = poly.Coordinates.Equals(steering.Coordinates)
            ? steering.Range
            : SharedInteractionSystem.InteractionRange - 0.05f;
        if (distance > arrivalRange)
            return;

        _doorCandidates.Clear();
        _lookup.GetLocalEntitiesIntersecting(
            poly.GraphUid,
            poly.Box,
            _doorCandidates,
            LookupFlags.Static | LookupFlags.Dynamic);

        var hasInteractableDoor = false;
        foreach (var ent in _doorCandidates)
        {
            if (!TryComp<DoorComponent>(ent, out var door))
                continue;

            if (door.State == DoorState.Open)
            {
                CompleteDoorNode(steering);
                return;
            }

            if (door.State == DoorState.Opening)
            {
                steering.LastObstacleProgress = _timing.CurTime;
                HoldStill(steering);
                return;
            }

            if (!door.BumpOpen)
                hasInteractableDoor = true;
        }

        if (!hasInteractableDoor)
            return;

        var isAccessRequired = (poly.Data.Flags & PathfindingBreadcrumbFlag.Access) != 0x0;

        if (!isAccessRequired && (steering.Flags & PathFlags.Interact) != 0x0)
        {
            foreach (var ent in _doorCandidates)
            {
                if (!TryComp<DoorComponent>(ent, out var door) || door.BumpOpen)
                    continue;

                if (!_interaction.InteractionActivate(uid, ent))
                    continue;

                steering.LastObstacleProgress = _timing.CurTime;
                HoldStill(steering);
                return;
            }
        }

        if ((steering.Flags & PathFlags.Prying) != 0x0)
        {
            if (TryComp<PhysicsComponent>(uid, out var body) &&
                body.LinearVelocity.LengthSquared() > 0.01f)
            {
                HoldStill(steering);
                return;
            }

            foreach (var ent in _doorCandidates)
            {
                if (!TryComp<DoorComponent>(ent, out var door))
                    continue;

                if (door.State == DoorState.Open)
                    continue;

                if (door.State == DoorState.Opening)
                {
                    steering.DoAfterId = null;
                    steering.LastObstacleProgress = _timing.CurTime;
                    HoldStill(steering);
                    return;
                }

                _prying.TryPry(ent, uid, out var id, uid);
                if (id == null)
                    continue;

                steering.DoAfterId = id;
                steering.LastObstacleProgress = _timing.CurTime;
                HoldStill(steering);
                return;
            }
        }

        // The door could not be opened or pried. Match the normal obstacle failure path so the
        // crew member gives up on this node and requests a different route instead of pushing on.
        steering.ObstacleFailCount++;
        if (steering.ObstacleFailCount >= NPCSteeringComponent.ObstacleFailLimit)
        {
            steering.BlockedNodes.Clear();
            steering.Status = SteeringStatus.NoPath;
            HoldStill(steering);
            return;
        }

        steering.BlockedNodes.Add(PathNodeRef.From(poly));
        steering.CurrentPath.Clear();
        steering.DoAfterId = null;
    }

    private void CompleteDoorNode(NPCSteeringComponent steering)
    {
        steering.CurrentPath.Dequeue();
        steering.ObstacleFailCount = 0;
        steering.BlockedNodes.Clear();
        steering.DoAfterId = null;
        steering.LastObstacleProgress = _timing.CurTime;
    }

    private static void HoldStill(NPCSteeringComponent steering)
    {
        steering.CanSeek = false;
        steering.LastSteerDirection = Vector2.Zero;
        Array.Clear(steering.Interest);
        Array.Clear(steering.Danger);
    }
}
