using System.Linq;
using System.Numerics;
using Content.Server.Imperial.Medieval.Ships;
using Content.Server.Imperial.Medieval.Ships.Hull;
using Content.Shared.Physics;
using Content.Shared.Projectiles;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class ShipHullProjectileColliderTest
{
    [Test]
    public async Task ProjectilesCollideWithHullSilhouetteOnly()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var testMap = await pair.CreateTestMap();

        var entMan = server.ResolveDependency<IEntityManager>();
        var mapManager = server.ResolveDependency<IMapManager>();
        var mapSystem = server.System<SharedMapSystem>();
        var transformSystem = server.System<SharedTransformSystem>();
        var physicsSystem = server.System<SharedPhysicsSystem>();
        var colliderSystem = server.System<ShipHullProjectileColliderSystem>();

        EntityUid gridUid = default;
        EntityUid hitProjectile = default;
        EntityUid missAboveProjectile = default;
        EntityUid missAlcoveProjectile = default;
        EntityUid ownProjectile = default;
        Vector2 gridWorldPosition = default;

        await server.WaitAssertion(() =>
        {
            var gridEntity = mapManager.CreateGridEntity(testMap.MapId);
            gridUid = gridEntity.Owner;
            gridWorldPosition = new Vector2(100f, 100f);
            transformSystem.SetCoordinates(gridUid, new EntityCoordinates(testMap.MapUid, gridWorldPosition));

            var tileTypeId = testMap.Tile.Tile.TypeId;
            var tile = new Tile(tileTypeId);

            // Connected L-shaped hull with an alcove in its top-left corner. The alcove is inside the grid's
            // bounding box but outside the occupied tiles, so shots through it must miss.
            foreach (var indices in new[]
                     {
                         new Vector2i(0, 0),
                         new Vector2i(1, 0),
                         new Vector2i(2, 0),
                         new Vector2i(0, 1),
                         new Vector2i(1, 1),
                         new Vector2i(2, 1),
                         new Vector2i(2, 2),
                     })
            {
                mapSystem.SetTile(gridUid, gridEntity.Comp, indices, tile);
            }

            entMan.EnsureComponent<ShipGridComponent>(gridUid);

            Assert.That(colliderSystem.TryGetCollider(gridUid, out var collider), Is.True);
            Assert.That(entMan.GetComponent<FixturesComponent>(collider!.Value).FixtureCount, Is.EqualTo(2));

            var colliderPhysics = entMan.GetComponent<PhysicsComponent>(collider.Value);
            Assert.That(colliderPhysics.CanCollide, Is.True);
            foreach (var fixture in entMan.GetComponent<FixturesComponent>(collider.Value).Fixtures.Values)
            {
                Assert.That(fixture.Hard, Is.True);
                Assert.That(fixture.CollisionLayer, Is.EqualTo((int) CollisionGroup.BulletImpassable));
                Assert.That(fixture.CollisionMask, Is.Zero);
            }

            EntityUid SpawnProjectile(Vector2 localStart, Vector2 velocity, EntityUid? shooter = null)
            {
                var start = transformSystem.ToMapCoordinates(new EntityCoordinates(gridUid, localStart)).Position;
                var projectile = entMan.SpawnEntity("BulletCap", new MapCoordinates(start, testMap.MapId));
                var projectileComp = entMan.GetComponent<ProjectileComponent>(projectile);
                projectileComp.Shooter = shooter;

                var projectilePhysics = entMan.GetComponent<PhysicsComponent>(projectile);
                physicsSystem.SetBodyStatus(projectile, projectilePhysics, BodyStatus.InAir);
                physicsSystem.SetLinearVelocity(projectile, velocity, body: projectilePhysics);
                return projectile;
            }

            hitProjectile = SpawnProjectile(new Vector2(-2f, 0.5f), new Vector2(15f, 0f));
            missAboveProjectile = SpawnProjectile(new Vector2(-2f, 4.5f), new Vector2(15f, 0f));
            missAlcoveProjectile = SpawnProjectile(new Vector2(-2f, 2.5f), new Vector2(10f, 2f));

            var shooter = entMan.SpawnEntity(null, new EntityCoordinates(gridUid, new Vector2(0.5f, 0.5f)));
            Assert.That(entMan.GetComponent<TransformComponent>(shooter).GridUid, Is.EqualTo(gridUid));
            ownProjectile = SpawnProjectile(new Vector2(0.5f, 0.5f), new Vector2(15f, 0f), shooter);
        });

        await pair.RunTicksSync(20);

        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.EntityExists(hitProjectile), Is.False,
                "A projectile fired at the hull should be stopped and removed");
            Assert.That(entMan.EntityExists(missAboveProjectile), Is.True,
                "A projectile flying above the hull should miss it");

            var missAbovePosition = transformSystem.GetWorldPosition(
                entMan.GetComponent<TransformComponent>(missAboveProjectile));
            Assert.That(missAbovePosition.X, Is.GreaterThan(gridWorldPosition.X + 5f),
                "The missed projectile should fly past the ship");

            Assert.That(entMan.EntityExists(missAlcoveProjectile), Is.True,
                "A projectile flying through the empty alcove should miss the hull silhouette");

            var missAlcovePosition = transformSystem.GetWorldPosition(
                entMan.GetComponent<TransformComponent>(missAlcoveProjectile));
            Assert.That(missAlcovePosition.Y, Is.GreaterThan(gridWorldPosition.Y + 3.5f),
                "The alcove projectile should leave the bounding box without hitting the hull");

            Assert.That(entMan.EntityExists(ownProjectile), Is.True,
                "A projectile fired from the ship itself should ignore its own hull collider");
            var ownPosition = transformSystem.GetWorldPosition(entMan.GetComponent<TransformComponent>(ownProjectile));
            Assert.That(ownPosition.X, Is.GreaterThan(gridWorldPosition.X + 5f),
                "The ship's own projectile should keep flying after leaving its hull");
        });

        EntityUid cannonball = default;
        await server.WaitAssertion(() =>
        {
            var start = transformSystem.ToMapCoordinates(new EntityCoordinates(gridUid, new Vector2(-2f, 0.5f))).Position;
            cannonball = entMan.SpawnEntity("BulletCannonBall", new MapCoordinates(start, testMap.MapId));
            var physics = entMan.GetComponent<PhysicsComponent>(cannonball);
            physicsSystem.SetBodyStatus(cannonball, physics, BodyStatus.InAir);
            physicsSystem.SetLinearVelocity(cannonball, new Vector2(15f, 0f), body: physics);
        });

        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.EntityExists(cannonball), Is.False,
                "A cannonball fired at the hull should hit the hull collider");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FullyBrokenHullTilesDoNotBlockProjectiles()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var testMap = await pair.CreateTestMap();

        var entMan = server.ResolveDependency<IEntityManager>();
        var mapManager = server.ResolveDependency<IMapManager>();
        var tileDefs = server.ResolveDependency<ITileDefinitionManager>();
        var mapSystem = server.System<SharedMapSystem>();
        var transformSystem = server.System<SharedTransformSystem>();
        var physicsSystem = server.System<SharedPhysicsSystem>();

        await server.WaitAssertion(() =>
        {
            var gridEntity = mapManager.CreateGridEntity(testMap.MapId);
            var gridUid = gridEntity.Owner;
            var gridWorldPosition = new Vector2(100f, 100f);
            transformSystem.SetCoordinates(gridUid, new EntityCoordinates(testMap.MapUid, gridWorldPosition));

            var intactTile = new Tile(tileDefs["woodenfloor"].TileId);
            var brokenTile = new Tile(tileDefs["woodbroken3"].TileId);

            for (var x = 0; x < 3; x++)
                mapSystem.SetTile(gridUid, gridEntity.Comp, new Vector2i(x, 0), intactTile);

            entMan.EnsureComponent<ShipGridComponent>(gridUid);

            var origin = transformSystem.ToMapCoordinates(
                new EntityCoordinates(gridUid, new Vector2(-0.5f, 0.5f))).Position;
            var mask = (int) CollisionGroup.BulletImpassable;

            float CastDistance()
            {
                var hits = physicsSystem.IntersectRay(
                    testMap.MapId,
                    new CollisionRay(origin, Vector2.UnitX, mask),
                    10f).ToList();
                Assert.That(hits, Is.Not.Empty, "ray should hit the intact hull");
                return hits[0].Distance;
            }

            var intactDistance = CastDistance();

            // The outer tile is fully broken: the ray must pass through it and hit the next tile deeper.
            mapSystem.SetTile(gridUid, gridEntity.Comp, new Vector2i(0, 0), brokenTile);
            var brokenDistance = CastDistance();
            Assert.That(brokenDistance, Is.GreaterThan(intactDistance + 0.8f),
                "a fully broken hull tile should not block projectiles");

            // Repairing the tile should make it block projectiles again.
            mapSystem.SetTile(gridUid, gridEntity.Comp, new Vector2i(0, 0), intactTile);
            var repairedDistance = CastDistance();
            Assert.That(repairedDistance, Is.LessThan(intactDistance + 0.2f),
                "a repaired hull tile should block projectiles again");
        });

        await pair.CleanReturnAsync();
    }
}
