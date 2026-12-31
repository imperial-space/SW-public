using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared.Imperial.Medieval.Ships.Hull;
using Content.Shared.Physics;
using Content.Shared.Projectiles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;

namespace Content.Server.Imperial.Medieval.Ships.Hull;

/// <summary>
/// Builds a projectile-only collision shell for every ship deck tile.
/// The shape follows the occupied tiles exactly, so projectiles can still miss the ship,
/// while projectiles fired from the ship itself ignore its own shell.
/// </summary>
public sealed class ShipHullProjectileColliderSystem : EntitySystem
{
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly FixtureSystem _fixtures = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedShipHullSystem _shipHull = default!;

    private readonly Dictionary<EntityUid, EntityUid> _colliders = new();
    private readonly List<string> _fixtureIds = new();
    private readonly HashSet<Vector2i> _remainingTiles = new();

    private const int HullLayer = (int) CollisionGroup.BulletImpassable;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ShipHullProjectileCollisionComponent, ComponentStartup>(OnHullStartup);
        SubscribeLocalEvent<ShipHullProjectileCollisionComponent, ComponentShutdown>(OnHullShutdown);
        SubscribeLocalEvent<ShipHullProjectileCollisionComponent, EntityTerminatingEvent>(OnHullTerminating);
        SubscribeLocalEvent<ShipHullProjectileCollisionComponent, TileChangedEvent>(OnGridTileChanged);
        SubscribeLocalEvent<ShipHullProjectileColliderComponent, ComponentShutdown>(OnColliderShutdown);
        SubscribeLocalEvent<ShipHullProjectileColliderComponent, PreventCollideEvent>(OnColliderPreventCollide);
    }

    public bool TryGetCollider(EntityUid gridUid, [NotNullWhen(true)] out EntityUid? collider)
    {
        if (_colliders.TryGetValue(gridUid, out var existing) && !TerminatingOrDeleted(existing))
        {
            collider = existing;
            return true;
        }

        collider = null;
        return false;
    }

    private void OnHullStartup(Entity<ShipHullProjectileCollisionComponent> entity, ref ComponentStartup args)
    {
        EnsureCollider(entity.Owner);
    }

    private void OnHullShutdown(Entity<ShipHullProjectileCollisionComponent> entity, ref ComponentShutdown args)
    {
        RemoveCollider(entity.Owner);
    }

    private void OnHullTerminating(Entity<ShipHullProjectileCollisionComponent> entity, ref EntityTerminatingEvent args)
    {
        RemoveCollider(entity.Owner);
    }

    private void OnColliderShutdown(Entity<ShipHullProjectileColliderComponent> entity, ref ComponentShutdown args)
    {
        if (_colliders.TryGetValue(entity.Comp.Grid, out var collider) && collider == entity.Owner)
            _colliders.Remove(entity.Comp.Grid);
    }

    private void OnGridTileChanged(Entity<ShipHullProjectileCollisionComponent> entity, ref TileChangedEvent args)
    {
        var rebuild = false;
        foreach (var change in args.Changes)
        {
            if (change.EmptyChanged ||
                IsFullyBrokenTile(change.OldTile) != IsFullyBrokenTile(change.NewTile))
            {
                rebuild = true;
                break;
            }
        }

        if (rebuild)
            RebuildCollider(entity.Owner);
    }

    private bool IsFullyBrokenTile(Tile tile)
    {
        if (tile.IsEmpty)
            return true;

        return _shipHull.TryGetDamageStage(tile.TypeId, out var stage) &&
               stage >= _shipHull.MaxDamageStage;
    }

    private void OnColliderPreventCollide(
        Entity<ShipHullProjectileColliderComponent> entity,
        ref PreventCollideEvent args)
    {
        if (args.Cancelled)
            return;

        if (!TryComp<ProjectileComponent>(args.OtherEntity, out var projectile))
        {
            args.Cancelled = true;
            return;
        }

        if (IsProjectileFromGrid(projectile, entity.Comp.Grid))
            args.Cancelled = true;
    }

    private void EnsureCollider(EntityUid gridUid)
    {
        if (TryComp<MapGridComponent>(gridUid, out var mapGrid) &&
            _colliders.TryGetValue(gridUid, out var existing) &&
            !TerminatingOrDeleted(existing))
        {
            RebuildCollider(gridUid, existing, mapGrid);
            return;
        }

        if (TerminatingOrDeleted(gridUid) || !TryComp<MapGridComponent>(gridUid, out mapGrid))
            return;

        RemoveCollider(gridUid);

        var collider = Spawn(null, new EntityCoordinates(gridUid, Vector2.Zero));
        EnsureComp<PhysicsComponent>(collider);
        EnsureComp<FixturesComponent>(collider);

        var colliderComp = EnsureComp<ShipHullProjectileColliderComponent>(collider);
        colliderComp.Grid = gridUid;

        _colliders[gridUid] = collider;
        RebuildCollider(gridUid, collider, mapGrid);
    }

    private void RemoveCollider(EntityUid gridUid)
    {
        if (!_colliders.Remove(gridUid, out var collider))
            return;

        if (!TerminatingOrDeleted(collider))
            QueueDel(collider);
    }

    private void RebuildCollider(EntityUid gridUid)
    {
        if (!TryComp<MapGridComponent>(gridUid, out var mapGrid))
            return;

        if (!_colliders.TryGetValue(gridUid, out var collider) || TerminatingOrDeleted(collider))
        {
            EnsureCollider(gridUid);
            return;
        }

        RebuildCollider(gridUid, collider, mapGrid);
    }

    private void RebuildCollider(EntityUid gridUid, EntityUid collider, MapGridComponent mapGrid)
    {
        if (!TryComp<PhysicsComponent>(collider, out var physics) ||
            !TryComp<FixturesComponent>(collider, out var fixtures))
        {
            return;
        }

        _fixtureIds.Clear();
        foreach (var fixtureId in fixtures.Fixtures.Keys)
            _fixtureIds.Add(fixtureId);

        foreach (var fixtureId in _fixtureIds)
            _fixtures.DestroyFixture(collider, fixtureId, updates: false, body: physics, manager: fixtures);

        _remainingTiles.Clear();
        foreach (var tile in _map.GetAllTiles(gridUid, mapGrid))
        {
            // Fully broken hull tiles are holes: projectiles fly through them and can hit deeper tiles.
            if (IsFullyBrokenTile(tile.Tile))
                continue;

            _remainingTiles.Add(tile.GridIndices);
        }

        var fixtureIndex = 0;
        while (_remainingTiles.Count > 0)
        {
            var start = FindLowestTile();

            var width = 1;
            while (_remainingTiles.Contains(new Vector2i(start.X + width, start.Y)))
                width++;

            var height = 1;
            while (HasFullRow(start.Y + height, start.X, width))
                height++;

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                    _remainingTiles.Remove(new Vector2i(start.X + x, start.Y + y));
            }

            var shape = new PolygonShape();
            shape.SetAsBox(
                width * 0.5f,
                height * 0.5f,
                new Vector2(start.X + width * 0.5f, start.Y + height * 0.5f),
                0f);

            _fixtures.TryCreateFixture(
                collider,
                shape,
                $"hull-{fixtureIndex++}",
                density: 0f,
                hard: true,
                collisionLayer: HullLayer,
                collisionMask: 0,
                friction: 0f,
                restitution: 0f,
                updates: false,
                manager: fixtures,
                body: physics);
        }

        _fixtures.FixtureUpdate(collider, dirty: false, resetMass: false, manager: fixtures, body: physics);

        if (!physics.CanCollide)
            _physics.SetCanCollide(collider, true, manager: fixtures, body: physics);
    }

    private Vector2i FindLowestTile()
    {
        var best = default(Vector2i);
        var hasBest = false;

        foreach (var tile in _remainingTiles)
        {
            if (hasBest && (tile.X > best.X || tile.X == best.X && tile.Y >= best.Y))
                continue;

            best = tile;
            hasBest = true;
        }

        return best;
    }

    private bool HasFullRow(int y, int startX, int width)
    {
        for (var x = 0; x < width; x++)
        {
            if (!_remainingTiles.Contains(new Vector2i(startX + x, y)))
                return false;
        }

        return true;
    }

    private bool IsProjectileFromGrid(ProjectileComponent projectile, EntityUid gridUid)
    {
        return IsEntityOnGrid(projectile.Shooter, gridUid) ||
               IsEntityOnGrid(projectile.Weapon, gridUid);
    }

    private bool IsEntityOnGrid(EntityUid? entity, EntityUid gridUid)
    {
        if (entity is not { } uid || TerminatingOrDeleted(uid))
            return false;

        return Transform(uid).GridUid == gridUid;
    }
}
