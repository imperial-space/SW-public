using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server.Imperial.Medieval.Ships;
using Content.Server.Imperial.Medieval.Ships.NpcShip;
using Content.Shared.Imperial.Medieval.Administration.Ships;
using Content.Shared.Imperial.Medieval.Ships.Sail;
using Content.Shared.Mobs.Components;
using Content.Shared.Weapons.Ranged.Components;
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
public sealed class NpcShipCombatTest
{
    [Test]
    public async Task FiresWhenCloseAndBroadside()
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

        await server.WaitAssertion(() =>
        {
            cfg.SetCVar(ShipsCCVars.WindEnabled, false);
            Assert.That(mapLoader.TryLoadMap(
                new ResPath("/Maps/Imperial/Medieval/medieval_sea_test.yml"),
                out var map,
                out _,
                new DeserializationOptions { InitializeMaps = true }), Is.True);

            Assert.That(npcShip.TrySpawnDuelShips(
                map!.Value.Comp.MapId,
                new Vector2(60f, 60f),
                100f,
                out first,
                out second), Is.True);
        });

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
            var firstComp = entMan.GetComponent<NpcShipComponent>(first);
            var secondComp = entMan.GetComponent<NpcShipComponent>(second);
            var firstGrid = entMan.GetComponent<MapGridComponent>(first);
            var secondGrid = entMan.GetComponent<MapGridComponent>(second);

            secondComp.Disabled = true;
            secondComp.Target = null;
            var secondSails = entMan.GetComponent<ShipGridComponent>(second).Sails;
            foreach (var sail in secondSails)
            {
                if (entMan.TryGetComponent<SailComponent>(sail, out var sailComp))
                    sailComp.Folded = true;
            }

            if (entMan.TryGetComponent<PhysicsComponent>(second, out var secondBody))
            {
                physics.SetLinearVelocity(second, Vector2.Zero, body: secondBody);
                physics.SetAngularVelocity(second, 0f, body: secondBody);
                physics.SetBodyType(second, BodyType.Static, body: secondBody);
            }

            var clearance = 2f;
            var distance = firstGrid.LocalAABB.Width * 0.5f +
                           secondGrid.LocalAABB.Width * 0.5f +
                           clearance;
            transform.SetWorldRotation(first, Angle.Zero);
            transform.SetWorldRotation(second, Angle.Zero);
            var center = new Vector2(60f, 60f);
            var lengthOffset = firstGrid.LocalAABB.Height * 0.3f;
            transform.SetWorldPosition(first, center - new Vector2(distance * 0.5f, 0f) - firstGrid.LocalAABB.Center);
            transform.SetWorldPosition(second, center + new Vector2(distance * 0.5f, lengthOffset) - secondGrid.LocalAABB.Center);

            firstComp.Target = second;
            firstComp.AggroRange = 10000f;
            firstComp.LeashRange = 10000f;
            firstComp.TargetNpcShips = true;

            foreach (var (_, crew) in firstComp.StationOperators)
            {
                if (!entMan.TryGetComponent<NpcShipCrewComponent>(crew, out var crewComp) ||
                    crewComp.StationStandCoordinates.EntityId == EntityUid.Invalid)
                {
                    continue;
                }

                transform.SetCoordinates(crew, crewComp.StationStandCoordinates);
            }

            if (entMan.TryGetComponent<PhysicsComponent>(first, out var firstBody))
            {
                physics.SetLinearVelocity(first, Vector2.Zero, body: firstBody);
                physics.SetAngularVelocity(first, 0f, body: firstBody);
            }
        });

        await pair.RunTicksSync(240);

        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<NpcShipComponent>(first);
            var crewInfo = string.Join("; ", comp.Crew.Select(crew =>
            {
                entMan.TryGetComponent<NpcShipCrewComponent>(crew, out var crewComp);
                return $"{crew}:state={entMan.GetComponent<MobStateComponent>(crew).CurrentState}," +
                       $"station={crewComp?.Station},ready={crewComp?.StationReady},fire={crewComp?.FireDoAfter}";
            }));
            Assert.That(comp.CannonNextShot.Count, Is.GreaterThan(0),
                $"NPC ship should start firing at close broadside. " +
                $"operators={comp.StationOperators.Count}, cannons={comp.Cannons.Count}, crew=[{crewInfo}]");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EngagesSmallPlayerShipWithoutRamming()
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
        EntityUid target = default;

        await server.WaitAssertion(() =>
        {
            cfg.SetCVar(ShipsCCVars.WindEnabled, true);
            cfg.SetCVar(ShipsCCVars.WindRotation, 0f);
            cfg.SetCVar(ShipsCCVars.WindPower, 1f);
            cfg.SetCVar(ShipsCCVars.StormLevel, 1f);
            cfg.SetCVar(ShipsCCVars.WindChangeTime, 99999f);
            cfg.SetCVar(ShipsCCVars.StormChangeTime, 99999f);
            cfg.SetCVar(ShipsCCVars.WaveSpawnRange, 0.1f);
            cfg.SetCVar(ShipsCCVars.WaveMinSpawnDistance, 1000f);

            Assert.That(mapLoader.TryLoadMap(
                new ResPath("/Maps/Imperial/Medieval/medieval_sea_test.yml"),
                out var map,
                out _,
                new DeserializationOptions { InitializeMaps = true }), Is.True);
            var mapId = map!.Value.Comp.MapId;

            var targetPos = new Vector2(40f, 40f);
            var bossPos = new Vector2(110f, 110f);
            var options = DeserializationOptions.Default with { InitializeMaps = true };
            Assert.That(mapLoader.TryLoadGrid(
                mapId,
                new ResPath("/Maps/Imperial/Medieval/Ships/SmallShip0GRID.yml"),
                out var targetGrid,
                options,
                targetPos,
                Angle.Zero), Is.True);
            target = targetGrid!.Value.Owner;

            if (entMan.TryGetComponent<ShipGridComponent>(target, out var targetGridComp))
            {
                foreach (var sail in targetGridComp.Sails)
                {
                    if (entMan.TryGetComponent<SailComponent>(sail, out var sailComp))
                        sailComp.Folded = true;
                }
            }

            if (entMan.TryGetComponent<PhysicsComponent>(target, out var targetBody))
            {
                physics.SetLinearVelocity(target, Vector2.Zero, body: targetBody);
                physics.SetAngularVelocity(target, 0f, body: targetBody);
                physics.SetBodyType(target, BodyType.Static, body: targetBody);
            }

            Assert.That(npcShip.TrySpawnNpcShip(
                mapId,
                bossPos,
                NpcShipSystem.GetRotationToward(bossPos, targetPos),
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

        var bowCannons = new HashSet<EntityUid>();
        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<NpcShipComponent>(ship);
            var shipForward = transform.GetWorldRotation(ship).RotateVec(Vector2.UnitY);
            foreach (var cannon in comp.Cannons)
            {
                if (!entMan.TryGetComponent<GunComponent>(cannon, out var gun))
                    continue;

                var muzzle = transform.GetWorldRotation(cannon).RotateVec(gun.DefaultDirection);
                if (muzzle.LengthSquared() > 0.0001f &&
                    Vector2.Dot(Vector2.Normalize(muzzle), Vector2.Normalize(shipForward)) >= 0.5f)
                {
                    bowCannons.Add(cannon);
                }
            }

            Assert.That(bowCannons, Is.Not.Empty, "the pirate ship should have bow cannons");
        });

        var fired = new HashSet<EntityUid>();
        var firedBow = new HashSet<EntityUid>();
        var sawRecovery = false;
        var sawOrbit = false;
        var targetLost = false;
        var firstBowShotSecond = -1;
        var minDistance = float.MaxValue;

        for (var sec = 0; sec <= 35; sec++)
        {
            if (sec > 0)
                await pair.RunTicksSync(30);

            await server.WaitAssertion(() =>
            {
                var comp = entMan.GetComponent<NpcShipComponent>(ship);
                var bossGrid = entMan.GetComponent<MapGridComponent>(ship);
                var targetGrid = entMan.GetComponent<MapGridComponent>(target);
                var bossCenter = transform.ToMapCoordinates(new EntityCoordinates(ship, bossGrid.LocalAABB.Center)).Position;
                var targetCenter = transform.ToMapCoordinates(new EntityCoordinates(target, targetGrid.LocalAABB.Center)).Position;
                minDistance = MathF.Min(minDistance, Vector2.Distance(bossCenter, targetCenter));

                sawRecovery |= comp.Recovering;
                sawOrbit |= comp.Orbiting;
                targetLost |= comp.Target != target;

                foreach (var cannon in comp.CannonNextShot.Keys)
                {
                    if (!fired.Add(cannon))
                        continue;

                    if (!bowCannons.Contains(cannon))
                        continue;

                    firedBow.Add(cannon);
                    if (firstBowShotSecond < 0)
                        firstBowShotSecond = sec;
                }
            });
        }

        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(sawRecovery, Is.False,
                "the pirate should not ram the smaller player-style ship or enter recovery against a stationary target");
            Assert.That(sawOrbit, Is.True, "the pirate should settle into an orbit around the player-style ship");
            Assert.That(targetLost, Is.False, "the pirate should not lose a nearby target");
            Assert.That(minDistance, Is.GreaterThan(15f),
                "the pirate should keep hull clearance instead of driving into the player-style ship");
            Assert.That(firedBow, Is.Not.Empty,
                $"the bow cannons should open fire during the approach. shots=[{string.Join(",", fired)}]");
            Assert.That(firstBowShotSecond, Is.GreaterThanOrEqualTo(0).And.LessThanOrEqualTo(12),
                $"bow cannons should fire promptly once the crew reaches them, first shot at {firstBowShotSecond}s");
            Assert.That(fired.Count, Is.GreaterThanOrEqualTo(4),
                $"broadside cannons should join in during the engagement. shots=[{string.Join(",", fired)}]");
            Assert.That(comp.Orbiting, Is.True);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CrewTakesStationsAndFiresWithoutTeleport()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapLoader = server.System<MapLoaderSystem>();
        var npcShip = server.System<NpcShipSystem>();
        var cfg = server.ResolveDependency<IConfigurationManager>();

        EntityUid ship = default;
        EntityUid targetGrid = default;
        await server.WaitAssertion(() =>
        {
            cfg.SetCVar(ShipsCCVars.WindEnabled, false);
            Assert.That(mapLoader.TryLoadMap(
                new ResPath("/Maps/Imperial/Medieval/medieval_sea_test.yml"),
                out var map,
                out _,
                new DeserializationOptions { InitializeMaps = true }), Is.True);

            var mapSystem = server.System<SharedMapSystem>();
            var mapManager = server.ResolveDependency<IMapManager>();
            var transform = server.System<SharedTransformSystem>();
            targetGrid = mapManager.CreateGridEntity(map!.Value.Comp.MapId).Owner;
            var targetGridComp = entMan.GetComponent<MapGridComponent>(targetGrid);
            mapSystem.SetTile(targetGrid, targetGridComp, new Vector2i(0, 0), new Tile(1));
            transform.SetWorldPosition(targetGrid, new Vector2(20f, 60f));
            entMan.EnsureComponent<ShipGridComponent>(targetGrid);
            var wheel = entMan.SpawnEntity("MedievalSteeringWheel", new EntityCoordinates(targetGrid, new Vector2(0.5f, 0.5f)));
            if (entMan.GetComponent<TransformComponent>(wheel).GridUid != targetGrid)
                transform.SetParent(wheel, targetGrid);

            Assert.That(npcShip.TrySpawnNpcShip(
                map!.Value.Comp.MapId,
                new Vector2(60f, 60f),
                Angle.Zero,
                out ship), Is.True);

            var comp = entMan.GetComponent<NpcShipComponent>(ship);
            comp.Target = targetGrid;
            comp.AggroRange = 10000f;
            comp.LeashRange = 10000f;
        });

        await pair.RunTicksSync(600);

        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<NpcShipComponent>(ship);
            var ready = comp.StationOperators.Values.Count(crew =>
                entMan.TryGetComponent<NpcShipCrewComponent>(crew, out var crewComp) &&
                crewComp.StationReady);
            var crewInfo = string.Join("; ", comp.Crew.Select(crew =>
            {
                entMan.TryGetComponent<NpcShipCrewComponent>(crew, out var crewComp);
                var xform = entMan.GetComponent<TransformComponent>(crew);
                return $"{crew}:station={crewComp?.Station},ready={crewComp?.StationReady}," +
                       $"doAfter={crewComp?.StationDoAfter},grid={xform.GridUid},pos={xform.LocalPosition}";
            }));
            Assert.That(comp.CannonNextShot.Count, Is.GreaterThan(0),
                $"crew should take stations and fire without teleport. operators={comp.StationOperators.Count}, " +
                $"ready={ready}, cannons={comp.Cannons.Count}, crew=[{crewInfo}]");
        });

        await pair.CleanReturnAsync();
    }
}
