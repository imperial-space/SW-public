using System;
using System.Linq;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Pair;
using Content.Server.Imperial.Medieval.Ships;
using Content.Server.Imperial.Medieval.Ships.NpcShip;
using Content.Shared.Imperial.Medieval.Administration.Ships;
using Content.Shared.Imperial.Medieval.Ships.Helm;
using Content.Shared.Imperial.Medieval.Ships.Sail;
using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class NpcShipMovementTest
{
    [Test]
    public async Task ChasesAndOrbitsWithoutSailingBackwards()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapLoader = server.System<MapLoaderSystem>();
        var npcShip = server.System<NpcShipSystem>();
        var transform = server.System<SharedTransformSystem>();
        var physics = server.System<SharedPhysicsSystem>();
        var cfg = server.ResolveDependency<IConfigurationManager>();

        EntityUid first = default;
        EntityUid second = default;
        var mapId = MapId.Nullspace;

        await server.WaitAssertion(() =>
        {
            ConfigureSeaTest(cfg);

            Assert.That(mapLoader.TryLoadMap(
                new ResPath("/Maps/Imperial/Medieval/medieval_sea_test.yml"),
                out var map,
                out _,
                new DeserializationOptions { InitializeMaps = true }), Is.True);
            mapId = map!.Value.Comp.MapId;

            // Keep both ships in open water away from the map's starting platform.
            Assert.That(npcShip.TrySpawnDuelShips(mapId, new Vector2(60f, 60f), 100f, out first, out second), Is.True);
            entMan.GetComponent<NpcShipComponent>(first).Target = second;
        });

        await PrepareStationaryTarget(pair, first, second);
        await FaceTarget(server, first, second, physics, transform);

        var log = new StringBuilder();
        var targetGrid = entMan.GetComponent<MapGridComponent>(second);
        var shipAabb = entMan.GetComponent<MapGridComponent>(first).LocalAABB;
        var targetRadius = targetGrid.LocalAABB.Size.Length() * 0.5f;
        var shipHalfWidth = shipAabb.Width * 0.5f;
        var shipHalfLength = shipAabb.Height * 0.5f;
        var firstComp = entMan.GetComponent<NpcShipComponent>(first);
        var orbitRadius = MathF.Max(
            MathF.Max(firstComp.PreferredDistance, MathF.Max(
                targetRadius + shipHalfWidth + firstComp.OrbitClearance,
                shipHalfLength * 1.4f)),
            1f);

        var sawRecovery = false;
        var sawBackward = false;
        var sawShot = false;
        var maxSpeed = 0f;
        for (var step = 0; step < 45; step++)
        {
            await pair.RunTicksSync(30);
            await server.WaitAssertion(() =>
            {
                var targetComp = entMan.GetComponent<NpcShipComponent>(first);
                var shipPos = transform.GetWorldPosition(first);
                var targetPos = transform.GetWorldPosition(second);
                var forward = transform.GetWorldRotation(first).RotateVec(Vector2.UnitY);
                var velocity = physics.GetMapLinearVelocity(first);
                var forwardSpeed = Vector2.Dot(velocity, forward);
                maxSpeed = MathF.Max(maxSpeed, velocity.Length());
                sawRecovery |= targetComp.Recovering;
                sawBackward |= forwardSpeed < -0.5f;
                sawShot |= targetComp.CannonNextShot.Count > 0;
                log.AppendLine(
                    $"step={step} dist={Vector2.Distance(shipPos, targetPos):F2} fwdSpeed={forwardSpeed:F2} " +
                    $"rot={transform.GetWorldRotation(first).Degrees:F1} orb={targetComp.Orbiting} rec={targetComp.Recovering} " +
                    $"rev={targetComp.RecoveryReverse} stuck={targetComp.StuckAttempts} pos={shipPos}");
            });
        }

        await server.WaitAssertion(() =>
        {
            var targetComp = entMan.GetComponent<NpcShipComponent>(first);
            var shipGrid = entMan.GetComponent<MapGridComponent>(first);
            var shipCenter = transform.ToMapCoordinates(new EntityCoordinates(first, shipGrid.LocalAABB.Center)).Position;
            var targetCenter = transform.ToMapCoordinates(new EntityCoordinates(second, targetGrid.LocalAABB.Center)).Position;
            var distance = Vector2.Distance(shipCenter, targetCenter);
            var combatSpeedLimit = cfg.GetCVar(ShipsCCVars.ShipsMaxSpeed) * targetComp.CombatSpeedFactor;
            var trace = log.ToString();
            Assert.That(sawRecovery, Is.False,
                $"ship should not need recovery (and reverse away) while chasing a target in open water.\n{trace}");
            Assert.That(sawBackward, Is.False,
                $"ship should not sail backwards while chasing.\n{trace}");
            Assert.That(sawShot, Is.True,
                $"ship should open fire while chasing and orbiting the target.\n{trace}");
            Assert.That(maxSpeed, Is.LessThanOrEqualTo(combatSpeedLimit + 4f),
                $"ship should stay near the combat cruise speed instead of accelerating out of control " +
                $"(max {maxSpeed:F2}, limit {combatSpeedLimit:F2}).\n{trace}");
            Assert.That(targetComp.Orbiting, Is.True,
                $"ship should settle into an orbit around the target.\n{trace}");
            Assert.That(distance, Is.LessThan(orbitRadius * 1.5f),
                $"ship should close in on the target to its orbit radius.\n{trace}");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SteersAroundObstacleWithoutReversingAway()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapLoader = server.System<MapLoaderSystem>();
        var npcShip = server.System<NpcShipSystem>();
        var transform = server.System<SharedTransformSystem>();
        var physics = server.System<SharedPhysicsSystem>();
        var cfg = server.ResolveDependency<IConfigurationManager>();

        EntityUid first = default;
        EntityUid second = default;
        var mapId = MapId.Nullspace;

        await server.WaitAssertion(() =>
        {
            ConfigureSeaTest(cfg);

            Assert.That(mapLoader.TryLoadMap(
                new ResPath("/Maps/Imperial/Medieval/medieval_sea_test.yml"),
                out var map,
                out _,
                new DeserializationOptions { InitializeMaps = true }), Is.True);
            mapId = map!.Value.Comp.MapId;

            // The map's starting platform lies between the two ships.
            Assert.That(npcShip.TrySpawnDuelShips(mapId, Vector2.Zero, 100f, out first, out second), Is.True);
            entMan.GetComponent<NpcShipComponent>(first).Target = second;
        });

        await PrepareStationaryTarget(pair, first, second);
        await FaceTarget(server, first, second, physics, transform);

        var initialRotation = 0f;
        var initialPosition = Vector2.Zero;
        await server.WaitAssertion(() =>
        {
            initialRotation = (float) transform.GetWorldRotation(first).Degrees;
            initialPosition = transform.GetWorldPosition(first);
        });

        var log = new StringBuilder();
        var sawRecovery = false;
        var sawBackward = false;
        for (var step = 0; step < 20; step++)
        {
            await pair.RunTicksSync(30);
            await server.WaitAssertion(() =>
            {
                var targetComp = entMan.GetComponent<NpcShipComponent>(first);
                var forward = transform.GetWorldRotation(first).RotateVec(Vector2.UnitY);
                var velocity = physics.GetMapLinearVelocity(first);
                var forwardSpeed = Vector2.Dot(velocity, forward);
                sawRecovery |= targetComp.Recovering;
                sawBackward |= forwardSpeed < -0.5f;
                log.AppendLine(
                    $"step={step} pos={transform.GetWorldPosition(first)} rot={transform.GetWorldRotation(first).Degrees:F1} " +
                    $"fwdSpeed={forwardSpeed:F2} orb={targetComp.Orbiting} rec={targetComp.Recovering} " +
                    $"rev={targetComp.RecoveryReverse} stuck={targetComp.StuckAttempts}");
            });
        }

        await server.WaitAssertion(() =>
        {
            var finalRotation = (float) transform.GetWorldRotation(first).Degrees;
            var finalPosition = transform.GetWorldPosition(first);
            var moved = Vector2.Distance(initialPosition, finalPosition);
            var turned = MathF.Abs((float) Angle.ShortestDistance(
                Angle.FromDegrees(initialRotation),
                Angle.FromDegrees(finalRotation)).Degrees);
            var trace = log.ToString();
            Assert.That(sawRecovery, Is.False,
                $"ship should steer around an obstacle instead of entering recovery and backing away.\n{trace}");
            Assert.That(sawBackward, Is.False,
                $"ship should not sail backwards away from the target when an obstacle is in the way.\n{trace}");
            Assert.That(moved > 3f || turned > 3f,
                $"ship should keep making progress while avoiding the obstacle.\n{trace}");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RecoversFromIslandByBackingAwayAndTurning()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapLoader = server.System<MapLoaderSystem>();
        var npcShip = server.System<NpcShipSystem>();
        var transform = server.System<SharedTransformSystem>();
        var physics = server.System<SharedPhysicsSystem>();
        var cfg = server.ResolveDependency<IConfigurationManager>();

        EntityUid ship = default;
        var mapId = MapId.Nullspace;

        await server.WaitAssertion(() =>
        {
            ConfigureSeaTest(cfg);

            Assert.That(mapLoader.TryLoadMap(
                new ResPath("/Maps/Imperial/Medieval/medieval_sea_test.yml"),
                out var map,
                out _,
                new DeserializationOptions { InitializeMaps = true }), Is.True);
            mapId = map!.Value.Comp.MapId;

            // Place the bow right against the starting platform, facing it.
            Assert.That(npcShip.TrySpawnNpcShip(
                mapId,
                new Vector2(-35f, -0.5f),
                Angle.FromDegrees(-90f),
                out ship), Is.True);
        });

        for (var i = 0; i < 60; i++)
        {
            var initialized = false;
            await server.WaitAssertion(() =>
            {
                initialized = entMan.GetComponent<NpcShipComponent>(ship).AiInitialized;
            });
            if (initialized)
                break;
            await pair.RunTicksSync(1);
        }

        await server.WaitAssertion(() =>
        {
            var firstComp = entMan.GetComponent<NpcShipComponent>(ship);
            foreach (var (_, crew) in firstComp.StationOperators)
            {
                if (!entMan.TryGetComponent<NpcShipCrewComponent>(crew, out var crewComp) ||
                    crewComp.StationStandCoordinates.EntityId == EntityUid.Invalid)
                {
                    continue;
                }

                transform.SetCoordinates(crew, crewComp.StationStandCoordinates);
            }
        });

        var initialRotation = 0f;
        await server.WaitAssertion(() =>
        {
            initialRotation = (float) transform.GetWorldRotation(ship).Degrees;
        });

        var sawRecovery = false;
        var sawReverseSails = false;
        var sawFullWheel = false;
        var sawBackward = false;
        var trace = new StringBuilder();
        for (var step = 0; step < 120; step++)
        {
            await pair.RunTicksSync(10);
            var done = false;
            await server.WaitAssertion(() =>
            {
                var comp = entMan.GetComponent<NpcShipComponent>(ship);
                var helmUid = entMan.GetComponent<ShipGridComponent>(ship).Helm!.Value;
                var helm = entMan.GetComponent<HelmComponent>(helmUid);
                var forward = transform.GetWorldRotation(ship).RotateVec(Vector2.UnitY);
                var forwardSpeed = Vector2.Dot(physics.GetMapLinearVelocity(ship), forward);
                var startPos = comp.RecoveryStartPosition;
                var currentPos = transform.GetWorldPosition(ship);
                var movedFromStart = Vector2.Distance(currentPos, startPos);

                if (comp.Recovering)
                {
                    sawRecovery = true;
                    sawBackward |= forwardSpeed < -0.5f;
                    sawFullWheel |= MathF.Abs(helm.HelmRotation) > 170f;

                    var shipGrid = entMan.GetComponent<ShipGridComponent>(ship);
                    foreach (var sailUid in shipGrid.Sails)
                    {
                        if (!entMan.TryGetComponent<SailComponent>(sailUid, out _))
                            continue;

                        var sailRot = transform.GetWorldRotation(sailUid).Degrees;
                        var diffToReverse = MathF.Abs((float) Angle.ShortestDistance(
                            Angle.FromDegrees(sailRot),
                            Angle.FromDegrees(180f)).Degrees);
                        sawReverseSails |= diffToReverse < 30f;
                        break;
                    }
                }

                trace.AppendLine(
                    $"step={step} rec={comp.Recovering} rev={comp.RecoveryReverse} helm={helm.HelmRotation:F0} " +
                    $"rot={transform.GetWorldRotation(ship).Degrees:F1} fwdSpeed={forwardSpeed:F2} moved={movedFromStart:F2}");

                if (sawRecovery && !comp.Recovering && movedFromStart >= comp.RecoveryMinDistance * 0.9f)
                {
                    done = true;
                }
            });

            if (done)
                break;
        }

        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<NpcShipComponent>(ship);
            var currentPos = transform.GetWorldPosition(ship);
            var moved = Vector2.Distance(currentPos, comp.RecoveryStartPosition);
            var rotation = (float) transform.GetWorldRotation(ship).Degrees;
            var turned = MathF.Abs((float) Angle.ShortestDistance(
                Angle.FromDegrees(initialRotation),
                Angle.FromDegrees(rotation)).Degrees);

            Assert.That(sawRecovery, Is.True, $"ship should start recovery near the island.\n{trace}");
            Assert.That(sawReverseSails, Is.True, $"ship should back off with sails set against the wind.\n{trace}");
            Assert.That(sawBackward, Is.True, $"ship should actually move away from the island.\n{trace}");
            Assert.That(sawFullWheel, Is.True, $"ship should put the wheel fully over when turning away.\n{trace}");
            Assert.That(turned, Is.GreaterThan(1f), $"ship should turn while backing away.\n{trace}");
            Assert.That(moved, Is.GreaterThanOrEqualTo(comp.RecoveryMinDistance * 0.8f),
                $"ship should leave the island quickly instead of poking it repeatedly.\n{trace}");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PatrolsNearSpawnWithoutEnemies()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapLoader = server.System<MapLoaderSystem>();
        var npcShip = server.System<NpcShipSystem>();
        var transform = server.System<SharedTransformSystem>();
        var cfg = server.ResolveDependency<IConfigurationManager>();

        EntityUid ship = default;

        await server.WaitAssertion(() =>
        {
            ConfigureSeaTest(cfg);

            Assert.That(mapLoader.TryLoadMap(
                new ResPath("/Maps/Imperial/Medieval/medieval_sea_test.yml"),
                out var map,
                out _,
                new DeserializationOptions { InitializeMaps = true }), Is.True);
            var mapId = map!.Value.Comp.MapId;

            Assert.That(npcShip.TryFindOpenWater(
                mapId,
                Vector2.Zero,
                40f,
                100f,
                out var spawnPos,
                out var rotation,
                NpcShipSystem.BossShipClearance), Is.True);
            Assert.That(npcShip.TrySpawnNpcShip(mapId, spawnPos, rotation, out ship), Is.True);
        });

        for (var i = 0; i < 60; i++)
        {
            var initialized = false;
            await server.WaitAssertion(() =>
            {
                initialized = entMan.GetComponent<NpcShipComponent>(ship).AiInitialized;
            });
            if (initialized)
                break;
            await pair.RunTicksSync(1);
        }

        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(comp.AggroRange, Is.GreaterThanOrEqualTo(200f));
            foreach (var (_, crew) in comp.StationOperators)
            {
                if (!entMan.TryGetComponent<NpcShipCrewComponent>(crew, out var crewComp) ||
                    crewComp.StationStandCoordinates.EntityId == EntityUid.Invalid)
                {
                    continue;
                }

                transform.SetCoordinates(crew, crewComp.StationStandCoordinates);
            }
        });

        await pair.RunTicksSync(60);

        var maxDistance = 0f;
        var trace = new StringBuilder();
        for (var step = 0; step < 90; step++)
        {
            await pair.RunTicksSync(20);
            await server.WaitAssertion(() =>
            {
                var comp = entMan.GetComponent<NpcShipComponent>(ship);
                var pos = transform.GetWorldPosition(ship);
                var distance = Vector2.Distance(pos, comp.HomePosition);
                maxDistance = MathF.Max(maxDistance, distance);
                trace.AppendLine(
                    $"step={step} dist={distance:F1} returning={comp.PatrolReturning} " +
                    $"braking={comp.PatrolBraking} pos={pos}");
            });
        }

        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(comp.Target, Is.Null);
            Assert.That(maxDistance, Is.LessThanOrEqualTo(comp.PatrolRadius + 20f),
                $"ship should stay close to its spawn point while patrolling.\n{trace}");
            Assert.That(maxDistance, Is.GreaterThan(2f),
                $"ship should still move around while patrolling.\n{trace}");
        });

        await pair.CleanReturnAsync();
    }

    private static void ConfigureSeaTest(IConfigurationManager cfg)
    {
        cfg.SetCVar(ShipsCCVars.WindEnabled, true);
        cfg.SetCVar(ShipsCCVars.WindRotation, 0f);
        cfg.SetCVar(ShipsCCVars.WindPower, 1f);
        cfg.SetCVar(ShipsCCVars.StormLevel, 1f);
        cfg.SetCVar(ShipsCCVars.WindChangeTime, 99999f);
        cfg.SetCVar(ShipsCCVars.StormChangeTime, 99999f);
        cfg.SetCVar(ShipsCCVars.WaveSpawnRange, 0.1f);
        cfg.SetCVar(ShipsCCVars.WaveMinSpawnDistance, 1000f);
    }

    private static async Task PrepareStationaryTarget(TestPair pair, EntityUid first, EntityUid second)
    {
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var physics = server.System<SharedPhysicsSystem>();

        for (var i = 0; i < 60; i++)
        {
            var initialized = false;
            await server.WaitAssertion(() =>
            {
                initialized = entMan.GetComponent<NpcShipComponent>(first).AiInitialized &&
                              entMan.GetComponent<NpcShipComponent>(second).AiInitialized;
            });
            if (initialized)
                break;
            await pair.RunTicksSync(1);
        }

        await server.WaitAssertion(() =>
        {
            var transform = server.System<SharedTransformSystem>();
            if (entMan.TryGetComponent<NpcShipComponent>(first, out var firstComp))
            {
                // Movement tests focus on steering; skip the long walk from the lower cabin to the stations.
                foreach (var (_, crew) in firstComp.StationOperators)
                {
                    if (!entMan.TryGetComponent<NpcShipCrewComponent>(crew, out var crewComp))
                        continue;
                    if (crewComp.StationStandCoordinates.EntityId == EntityUid.Invalid)
                        continue;
                    transform.SetCoordinates(crew, crewComp.StationStandCoordinates);
                }
            }

            var secondComp = entMan.GetComponent<NpcShipComponent>(second);
            secondComp.Disabled = true;
            secondComp.Target = null;
            if (entMan.TryGetComponent<ShipGridComponent>(second, out var secondGrid))
            {
                foreach (var sailUid in secondGrid.Sails)
                {
                    if (entMan.TryGetComponent<SailComponent>(sailUid, out var sail))
                        sail.Folded = true;
                }
            }

            if (entMan.TryGetComponent<PhysicsComponent>(second, out var secondBody))
            {
                physics.SetLinearVelocity(second, Vector2.Zero, body: secondBody);
                physics.SetAngularVelocity(second, 0f, body: secondBody);
                physics.SetBodyType(second, BodyType.Static, body: secondBody);
            }
        });
    }

    private static async Task FaceTarget(
        Robust.UnitTesting.RobustIntegrationTest.ServerIntegrationInstance server,
        EntityUid first,
        EntityUid second,
        SharedPhysicsSystem physics,
        SharedTransformSystem transform)
    {
        var entMan = server.ResolveDependency<IEntityManager>();
        await server.WaitAssertion(() =>
        {
            var firstPos = transform.GetWorldPosition(first);
            var secondPos = transform.GetWorldPosition(second);
            transform.SetWorldRotation(first, NpcShipSystem.GetRotationToward(firstPos, secondPos));
            if (entMan.TryGetComponent<PhysicsComponent>(first, out var firstBody))
            {
                physics.SetLinearVelocity(first, Vector2.Zero, body: firstBody);
                physics.SetAngularVelocity(first, 0f, body: firstBody);
            }
        });
    }
}
