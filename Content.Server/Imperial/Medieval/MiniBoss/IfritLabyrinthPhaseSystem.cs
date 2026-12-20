using System.Numerics;
using Content.Shared.Damage;
using Content.Shared.Ghost;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Builds a random fire maze around the arena center for the ifrit labyrinth phase, spawns its hidden heart
/// and hostile fire sparks, and advances the encounter when the heart is broken.
/// Each non-lethal hit on the heart rebuilds the maze and moves the heart to a new location.
/// </summary>
public sealed class IfritLabyrinthPhaseSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    private readonly List<Vector2> _blockedPositions = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<IfritLabyrinthPhaseComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<IfritLabyrinthPhaseComponent, ComponentShutdown>(OnControllerShutdown);
        SubscribeLocalEvent<IfritLabyrinthPhaseComponent, EntityTerminatingEvent>(OnControllerTerminating);

        SubscribeLocalEvent<IfritLabyrinthHeartComponent, DamageChangedEvent>(OnHeartDamage);
        SubscribeLocalEvent<IfritLabyrinthHeartComponent, EntityTerminatingEvent>(OnHeartTerminating);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<IfritLabyrinthPhaseComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            if (component.Finished || component.Cleaned)
                continue;

            if (now < component.NextMinionSpawnTime)
                continue;

            component.NextMinionSpawnTime = now + TimeSpan.FromSeconds(MathF.Max(1f, component.MinionSpawnInterval));

            if (component.Heart is not { } heart || !Exists(heart) || Terminating(heart))
                continue;

            if (CountAliveMinions(component) >= Math.Max(0, component.MaxMinions))
                continue;

            SpawnMinion(component, heart);
        }
    }

    private void OnMapInit(Entity<IfritLabyrinthPhaseComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.Finished || ent.Comp.Cleaned)
            return;

        BuildMaze(ent.Owner, ent.Comp, out var center, out _, out _, out _, out _);
        var heartOffset = PickHeartOffset(ent.Comp, center, avoidCurrentCell: false);
        ent.Comp.HeartOffset = heartOffset;

        var heart = Spawn(ent.Comp.HeartPrototype, new MapCoordinates(center.Position + heartOffset, center.MapId));
        var heartComponent = EnsureComp<IfritLabyrinthHeartComponent>(heart);
        heartComponent.Controller = ent.Owner;
        ent.Comp.Heart = heart;

        var initialMinions = Math.Clamp(ent.Comp.InitialMinionCount, 0, Math.Max(0, ent.Comp.MaxMinions));
        for (var i = 0; i < initialMinions; i++)
            SpawnMinion(ent.Comp, heart);

        ent.Comp.NextMinionSpawnTime = _timing.CurTime +
                                       TimeSpan.FromSeconds(MathF.Max(1f, ent.Comp.MinionSpawnInterval));
    }

    private void BuildMaze(EntityUid controller, IfritLabyrinthPhaseComponent component,
        out MapCoordinates center, out int cells, out int cellSize, out float min, out float max)
    {
        center = _transform.GetMapCoordinates(controller);
        cells = Math.Clamp(component.MazeCells, 2, 8);
        cellSize = Math.Clamp(component.CellSize, 2, 6);
        min = -cells * cellSize * 0.5f;
        max = cells * cellSize * 0.5f;

        var wallEast = new bool[cells, cells];
        var wallNorth = new bool[cells, cells];

        for (var cx = 0; cx < cells - 1; cx++)
        {
            for (var cy = 0; cy < cells; cy++)
                wallEast[cx, cy] = true;
        }

        for (var cx = 0; cx < cells; cx++)
        {
            for (var cy = 0; cy < cells - 1; cy++)
                wallNorth[cx, cy] = true;
        }

        CarveMaze(cells, wallEast, wallNorth);

        CollectBlockedPositions(center, cells * cellSize * 0.5f + 2f);

        // Boundary lines are placed on world tile centers. With spacing 3, the corridor between
        // two parallel walls is two empty tiles wide.
        var wallPositions = new HashSet<Vector2>();

        // Internal vertical walls.
        for (var cx = 0; cx < cells - 1; cx++)
        {
            for (var cy = 0; cy < cells; cy++)
            {
                if (!wallEast[cx, cy])
                    continue;

                var x = min + (cx + 1) * cellSize;
                var yStart = min + cy * cellSize;
                for (var step = 0; step <= cellSize; step++)
                    TryAddWallPosition(wallPositions, center, component, new Vector2(x, yStart + step));
            }
        }

        // Internal horizontal walls.
        for (var cx = 0; cx < cells; cx++)
        {
            for (var cy = 0; cy < cells - 1; cy++)
            {
                if (!wallNorth[cx, cy])
                    continue;

                var y = min + (cy + 1) * cellSize;
                var xStart = min + cx * cellSize;
                for (var step = 0; step <= cellSize; step++)
                    TryAddWallPosition(wallPositions, center, component, new Vector2(xStart + step, y));
            }
        }

        // Outer perimeter with four two-tile-wide cardinal entrances.
        for (var i = 0; i < cells; i++)
        {
            var segmentStart = min + i * cellSize;
            for (var step = 0; step <= cellSize; step++)
            {
                var tangent = segmentStart + step;
                if (tangent >= 0f && tangent < 2f)
                    continue;

                TryAddWallPosition(wallPositions, center, component, new Vector2(min, tangent));
                TryAddWallPosition(wallPositions, center, component, new Vector2(max, tangent));
                TryAddWallPosition(wallPositions, center, component, new Vector2(tangent, min));
                TryAddWallPosition(wallPositions, center, component, new Vector2(tangent, max));
            }
        }

        foreach (var offset in wallPositions)
        {
            var coordinates = new MapCoordinates(center.Position + offset, center.MapId);
            var wall = Spawn(component.WallPrototype, coordinates);
            component.Walls.Add(wall);
        }
    }

    private Vector2 PickHeartOffset(IfritLabyrinthPhaseComponent component, MapCoordinates center, bool avoidCurrentCell)
    {
        var cells = Math.Clamp(component.MazeCells, 2, 8);
        var cellSize = Math.Clamp(component.CellSize, 2, 6);
        var min = -cells * cellSize * 0.5f;
        var clearanceSquared = component.WallClearanceRadius * component.WallClearanceRadius;
        var candidates = new List<Vector2>();
        var bestFallbackOffset = Vector2.Zero;
        var bestFallbackScore = -1f;

        for (var cx = 0; cx < cells; cx++)
        {
            for (var cy = 0; cy < cells; cy++)
            {
                var candidateOffset = new Vector2(
                    min + (cx + 0.5f) * cellSize,
                    min + (cy + 0.5f) * cellSize);

                if (avoidCurrentCell && (candidateOffset - component.HeartOffset).LengthSquared() < 0.25f)
                    continue;

                var candidateWorld = center.Position + candidateOffset;
                var nearestSquared = float.MaxValue;
                foreach (var blocked in _blockedPositions)
                {
                    var distanceSquared = (blocked - candidateWorld).LengthSquared();
                    if (distanceSquared < nearestSquared)
                        nearestSquared = distanceSquared;
                }

                if (nearestSquared > bestFallbackScore)
                {
                    bestFallbackScore = nearestSquared;
                    bestFallbackOffset = candidateOffset;
                }

                if (nearestSquared > clearanceSquared)
                    candidates.Add(candidateOffset);
            }
        }

        if (candidates.Count > 0)
            return candidates[_random.Next(candidates.Count)];

        return bestFallbackOffset;
    }

    private void CarveMaze(int cells, bool[,] wallEast, bool[,] wallNorth)
    {
        var visited = new bool[cells, cells];
        var stack = new Stack<Vector2i>();
        var startCell = new Vector2i(_random.Next(cells), _random.Next(cells));
        visited[startCell.X, startCell.Y] = true;
        stack.Push(startCell);

        var directions = new List<int>(4);

        while (stack.Count > 0)
        {
            var current = stack.Peek();
            directions.Clear();
            directions.Add(0);
            directions.Add(1);
            directions.Add(2);
            directions.Add(3);

            var moved = false;
            while (directions.Count > 0)
            {
                var pick = _random.Next(directions.Count);
                var direction = directions[pick];
                directions.RemoveAt(pick);

                var next = current;
                switch (direction)
                {
                    case 0:
                        next.X++;
                        break;
                    case 1:
                        next.X--;
                        break;
                    case 2:
                        next.Y++;
                        break;
                    default:
                        next.Y--;
                        break;
                }

                if (next.X < 0 || next.X >= cells || next.Y < 0 || next.Y >= cells || visited[next.X, next.Y])
                    continue;

                visited[next.X, next.Y] = true;
                switch (direction)
                {
                    case 0:
                        wallEast[current.X, current.Y] = false;
                        break;
                    case 1:
                        wallEast[next.X, next.Y] = false;
                        break;
                    case 2:
                        wallNorth[current.X, current.Y] = false;
                        break;
                    default:
                        wallNorth[next.X, next.Y] = false;
                        break;
                }

                stack.Push(next);
                moved = true;
                break;
            }

            if (!moved)
                stack.Pop();
        }
    }

    private void CollectBlockedPositions(MapCoordinates center, float radius)
    {
        _blockedPositions.Clear();
        var radiusSquared = radius * radius;
        var query = EntityQueryEnumerator<MobStateComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var mobState, out var xform))
        {
            if (xform.MapID != center.MapId)
                continue;

            if (!_mobState.IsAlive(uid, mobState) || HasComp<GhostComponent>(uid))
                continue;

            var position = _transform.GetWorldPosition(xform);
            if ((position - center.Position).LengthSquared() > radiusSquared)
                continue;

            _blockedPositions.Add(position);
        }
    }

    private void TryAddWallPosition(HashSet<Vector2> positions, MapCoordinates center,
        IfritLabyrinthPhaseComponent component, Vector2 offset)
    {
        if (offset.LengthSquared() < component.CenterClearRadius * component.CenterClearRadius)
            return;

        var worldPosition = center.Position + offset;
        var clearanceSquared = component.WallClearanceRadius * component.WallClearanceRadius;
        foreach (var blocked in _blockedPositions)
        {
            if ((blocked - worldPosition).LengthSquared() < clearanceSquared)
                return;
        }

        positions.Add(new Vector2(MathF.Round(offset.X, 2), MathF.Round(offset.Y, 2)));
    }

    private int CountAliveMinions(IfritLabyrinthPhaseComponent component)
    {
        for (var i = component.Minions.Count - 1; i >= 0; i--)
        {
            var minion = component.Minions[i];
            if (!Exists(minion) || Terminating(minion) || _mobState.IsDead(minion))
                component.Minions.RemoveAt(i);
        }

        return component.Minions.Count;
    }

    private void SpawnMinion(IfritLabyrinthPhaseComponent component, EntityUid heart)
    {
        if (!Exists(heart) || Terminating(heart))
            return;

        var heartCoordinates = _transform.GetMapCoordinates(heart);
        var angle = _random.NextFloat(MathF.PI * 2f);
        var radius = _random.NextFloat(0.7f, MathF.Max(0.7f, component.MinionSpawnRadius));
        var offset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
        var minion = Spawn(component.MinionPrototype,
            new MapCoordinates(heartCoordinates.Position + offset, heartCoordinates.MapId));
        component.Minions.Add(minion);
    }

    private void OnControllerShutdown(EntityUid uid, IfritLabyrinthPhaseComponent component, ComponentShutdown args)
    {
        Cleanup(uid, component);
    }

    private void OnControllerTerminating(EntityUid uid, IfritLabyrinthPhaseComponent component, ref EntityTerminatingEvent args)
    {
        Cleanup(uid, component);
    }

    private void Cleanup(EntityUid uid, IfritLabyrinthPhaseComponent component)
    {
        if (component.Cleaned)
            return;

        component.Cleaned = true;
        ClearWalls(component);
        ClearMinions(component);

        if (component.Heart is { } heart)
        {
            component.Heart = null;
            if (Exists(heart) && !Terminating(heart))
                QueueDel(heart);
        }
    }

    private void ClearWalls(IfritLabyrinthPhaseComponent component)
    {
        foreach (var wall in component.Walls)
        {
            if (Exists(wall) && !Terminating(wall))
                QueueDel(wall);
        }

        component.Walls.Clear();
    }

    private void ClearMinions(IfritLabyrinthPhaseComponent component)
    {
        foreach (var minion in component.Minions)
        {
            if (Exists(minion) && !Terminating(minion))
                QueueDel(minion);
        }

        component.Minions.Clear();
    }

    private void OnHeartDamage(Entity<IfritLabyrinthHeartComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased)
            return;

        if (args.Damageable.TotalDamage.Float() >= ent.Comp.DamageThreshold)
        {
            TryComplete(ent.Owner, ent.Comp);
            return;
        }

        RegenerateLabyrinth(ent.Owner, ent.Comp);
    }

    private void RegenerateLabyrinth(EntityUid heart, IfritLabyrinthHeartComponent heartComponent)
    {
        var controller = heartComponent.Controller;
        if (!Exists(controller) || Terminating(controller))
            return;

        if (!TryComp<IfritLabyrinthPhaseComponent>(controller, out var phase))
            return;

        if (phase.Finished || phase.Cleaned || phase.Heart != heart)
            return;

        var oldCoordinates = _transform.GetMapCoordinates(heart);
        ClearWalls(phase);
        BuildMaze(controller, phase, out var center, out _, out _, out _, out _);

        var newOffset = PickHeartOffset(phase, center, avoidCurrentCell: true);
        phase.HeartOffset = newOffset;

        var newCoordinates = new MapCoordinates(center.Position + newOffset, center.MapId);
        _transform.SetMapCoordinates(heart, newCoordinates);

        Spawn("AdminInstantEffectSmoke3", oldCoordinates);
        Spawn("AdminInstantEffectSmoke3", newCoordinates);
    }

    private void OnHeartTerminating(Entity<IfritLabyrinthHeartComponent> ent, ref EntityTerminatingEvent args)
    {
        TryComplete(ent.Owner, ent.Comp);
    }

    private void TryComplete(EntityUid heart, IfritLabyrinthHeartComponent heartComponent)
    {
        var controller = heartComponent.Controller;
        if (!Exists(controller) || Terminating(controller))
            return;

        if (!TryComp<IfritLabyrinthPhaseComponent>(controller, out var phase))
            return;

        if (phase.Finished || phase.Cleaned || phase.Heart != heart)
            return;

        phase.Finished = true;
        phase.Cleaned = true;

        var heartCoordinates = _transform.GetMapCoordinates(heart);
        phase.Heart = null;
        ClearWalls(phase);
        ClearMinions(phase);

        if (Exists(heart) && !Terminating(heart))
            QueueDel(heart);

        Spawn("AdminInstantEffectSmoke3", heartCoordinates);
        Spawn("IfritLabyrinthCollapseEffect", heartCoordinates);
        QueueDel(controller);
    }
}
