using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server.Body.Systems;
using Content.Server.Imperial.Medieval.Cannon;
using Content.Server.Imperial.Medieval.Ships;
using Content.Server.Imperial.Medieval.Ships.Hull;
using Content.Server.Imperial.Medieval.Ships.NpcShip;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared.Imperial.Medieval.NeedSleep;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.CartographerTable;
using Content.Shared.Imperial.Medieval.Ships.Anchor;
using Content.Shared.Imperial.Medieval.Ships.Flagpole;
using Content.Shared.Imperial.Medieval.Ships.Helm;
using Content.Shared.Imperial.Medieval.Ships.NpcShip;
using Content.Shared.Imperial.Medieval.Ships.Sail;
using Content.Shared.Imperial.Medieval.Ships.ShipDrowning;
using Content.Shared.Imperial.Medieval.Sleep;
using Content.Shared.Inventory;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.SSDIndicator;
using Content.Shared.Storage.Components;
using Content.Shared.Weapons.Ranged.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Spawners;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class NpcShipTest
{
    private static readonly ProtoId<DamageTypePrototype> BluntDamageType = "Blunt";

    [Test]
    public async Task PirateSteeringOarsAreIndestructible()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var testMap = await pair.CreateTestMap();
        var entMan = server.ResolveDependency<IEntityManager>();
        var npcShip = server.System<NpcShipSystem>();
        var damageable = server.System<DamageableSystem>();
        var prototypes = server.ResolveDependency<IPrototypeManager>();

        EntityUid ship = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(npcShip.TrySpawnNpcShip(
                testMap.MapId,
                new Vector2(50f, 50f),
                Angle.Zero,
                out ship), Is.True);
        });

        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            EntityUid oar = default;
            var query = entMan.EntityQueryEnumerator<SteeringOarComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var xform))
            {
                if (xform.GridUid != ship)
                    continue;

                oar = uid;
                break;
            }

            Assert.That(oar, Is.Not.EqualTo(EntityUid.Invalid), "the pirate ship should have a steering oar");
            Assert.That(entMan.HasComponent<GodmodeComponent>(oar), Is.True);

            var blunt = new DamageSpecifier(prototypes.Index(BluntDamageType), 500);
            damageable.TryChangeDamage(oar, blunt, true);
            Assert.That(entMan.EntityExists(oar), Is.True);
            Assert.That(entMan.GetComponent<DamageableComponent>(oar).TotalDamage, Is.EqualTo(FixedPoint2.Zero));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PirateTreasureChestsAppearOnTheChart()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var testMap = await pair.CreateTestMap();
        var entMan = server.ResolveDependency<IEntityManager>();
        var npcShip = server.System<NpcShipSystem>();

        EntityUid ship = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(npcShip.TrySpawnNpcShip(
                testMap.MapId,
                new Vector2(50f, 50f),
                Angle.Zero,
                out ship), Is.True);
        });

        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            var treasureChests = entMan.GetComponent<NpcShipComponent>(ship).TreasureChests;
            Assert.That(treasureChests, Has.Count.EqualTo(3));
            foreach (var chest in treasureChests)
            {
                var marker = entMan.GetComponent<CartographerRadarMarkerComponent>(chest);
                Assert.That(marker.State, Is.EqualTo("circle32x32"));
                Assert.That(marker.Size, Is.EqualTo(0.5f));
                Assert.That(marker.Color, Is.EqualTo(Color.FromHex("#F7C948")));
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task KilledCrewStaysDead()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var testMap = await pair.CreateTestMap();
        var entMan = server.ResolveDependency<IEntityManager>();
        var npcShip = server.System<NpcShipSystem>();
        var transformSystem = server.System<SharedTransformSystem>();
        var bodySystem = server.System<BodySystem>();

        EntityUid ship = default;
        var targetGrid = testMap.Grid.Owner;
        await server.WaitAssertion(() =>
        {
            entMan.EnsureComponent<ShipGridComponent>(targetGrid);
            var targetWheel = entMan.SpawnEntity("MedievalSteeringWheel", testMap.GridCoords);
            if (entMan.GetComponent<TransformComponent>(targetWheel).GridUid != targetGrid)
                transformSystem.SetParent(targetWheel, targetGrid);

            Assert.That(npcShip.TrySpawnNpcShip(
                testMap.MapId,
                new Vector2(50f, 0f),
                Angle.Zero,
                out ship), Is.True);
            var component = entMan.GetComponent<NpcShipComponent>(ship);
            component.AggroRange = 10000f;
            component.LeashRange = 10000f;
        });

        await pair.RunTicksSync(10);

        EntityUid victim = default;
        var victimIndex = -1;
        await server.WaitAssertion(() =>
        {
            var component = entMan.GetComponent<NpcShipComponent>(ship);
            victim = component.Crew.First(crew =>
                !entMan.GetComponent<NpcShipCrewComponent>(crew).Captain &&
                entMan.GetComponent<TransformComponent>(crew).GridUid == ship);
            victimIndex = component.Crew.IndexOf(victim);
            Assert.That(victimIndex, Is.GreaterThanOrEqualTo(0));

            bodySystem.GibBody(victim, body: entMan.GetComponent<BodyComponent>(victim));
        });

        await pair.RunTicksSync(60);

        await server.WaitAssertion(() =>
        {
            var component = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(component.Crew[victimIndex], Is.EqualTo(victim),
                "a killed skeleton should not be replaced");
            Assert.That(entMan.EntityExists(victim), Is.False);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SpawnedNpcShipInitializes()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var testMap = await pair.CreateTestMap();
        var entMan = server.ResolveDependency<IEntityManager>();
        var npcShip = server.System<NpcShipSystem>();

        EntityUid ship = default;
        var targetGrid = testMap.Grid.Owner;
        EntityUid targetWheel = default;
        var lookup = server.System<EntityLookupSystem>();
        var transformSystem = server.System<SharedTransformSystem>();
        await server.WaitAssertion(() =>
        {
            entMan.EnsureComponent<ShipGridComponent>(targetGrid);
            targetWheel = entMan.SpawnEntity("MedievalSteeringWheel", testMap.GridCoords);
            if (entMan.GetComponent<TransformComponent>(targetWheel).GridUid != targetGrid)
                transformSystem.SetParent(targetWheel, targetGrid);

            Assert.That(entMan.HasComponent<NpcShipTargetComponent>(targetWheel), Is.True);
            Assert.That(entMan.GetComponent<TransformComponent>(targetWheel).GridUid, Is.EqualTo(targetGrid));
            Assert.That(entMan.HasComponent<ShipGridComponent>(targetGrid), Is.True);

            Assert.That(npcShip.TrySpawnNpcShip(
                testMap.MapId,
                new Vector2(50f, 0f),
                Angle.Zero,
                out ship), Is.True);
            Assert.That(ship, Is.Not.EqualTo(EntityUid.Invalid));
            Assert.That(npcShip.TrySpawnNpcShip(testMap.MapId, new Vector2(-50f, -50f), Angle.Zero, out _), Is.False);

            var spawnComp = entMan.GetComponent<NpcShipComponent>(ship);
            spawnComp.AggroRange = 10000f;
            spawnComp.LeashRange = 10000f;
        });

        await pair.RunTicksSync(10);

        EntityUid leaver = default;
        EntityUid helmOperator = default;
        EntityUid[] shipFogVisuals = default!;
        EntityUid[] targetFogVisuals = default!;
        EntityUid cannonOperator = default;
        EntityUid helmEntity = default;
        EntityUid cannonEntity = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.GetComponent<NpcShipComponent>(ship).AiInitialized, Is.True);
            Assert.That(entMan.GetComponent<ShipGridComponent>(ship).Sails, Is.Not.Empty);

            var sails = entMan.GetComponent<ShipGridComponent>(ship).Sails;
            foreach (var sail in sails)
            {
                Assert.That(entMan.GetComponent<SailComponent>(sail).Folded, Is.False);
                Assert.That(PrototypeId(sail), Does.StartWith("MedievalNpcShipPirateSail"),
                    "NPC ship sails should use the pirate sail prototypes");
            }

            Assert.That(sails.All(sail => PrototypeId(sail).StartsWith("MedievalNpcShipPirateSail")), Is.True,
                "the original sails should be replaced with pirate ones");

            var found = lookup.GetEntitiesInRange<NpcShipTargetComponent>(
                new MapCoordinates(new Vector2(1f, 1f), testMap.MapId), 10000f);
            Assert.That(found, Is.Not.Empty, "lookup did not find the target marker");
            Assert.That(entMan.GetComponent<TransformComponent>(targetWheel).GridUid, Is.EqualTo(targetGrid));

            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(npc.Crew, Has.Count.EqualTo(11));
            Assert.That(npc.Cannons, Is.Not.Empty);
            Assert.That(npc.Target, Is.EqualTo(targetGrid));
            Assert.That(npc.TreasureChests, Has.Count.EqualTo(3));

            Assert.That(npc.FogVisuals, Has.Count.GreaterThanOrEqualTo(8),
                "NPC ship should be shrouded in fog");
            shipFogVisuals = npc.FogVisuals.ToArray();
            foreach (var fog in shipFogVisuals)
            {
                Assert.That(entMan.EntityExists(fog), Is.True);
                Assert.That(entMan.GetComponent<TransformComponent>(fog).GridUid, Is.EqualTo(ship),
                    "fog effect should be attached to the ship grid");
            }

            Assert.That(npc.TargetFogTarget, Is.EqualTo(targetGrid),
                "the targeted ship should receive a fog effect");
            Assert.That(npc.TargetFogVisuals, Is.Not.Empty,
                "the targeted ship should have fog visuals");
            targetFogVisuals = npc.TargetFogVisuals.ToArray();
            foreach (var fog in targetFogVisuals)
            {
                Assert.That(entMan.EntityExists(fog), Is.True);
                Assert.That(entMan.GetComponent<TransformComponent>(fog).GridUid, Is.EqualTo(targetGrid),
                    "target fog should be attached to the target ship grid");
            }
            foreach (var chest in npc.TreasureChests)
            {
                Assert.That(entMan.GetComponent<EntityStorageComponent>(chest).Contents.ContainedEntities, Is.Not.Empty);
            }

            Assert.That(entMan.GetComponent<ShipGridComponent>(ship).Helm, Is.Not.Null);
            Assert.That(entMan.HasComponent<CartographerRadarMarkerComponent>(ship), Is.False,
                "the ship grid itself should not carry a synthetic pirate map marker");

            EntityUid flagpoleEntity = default;
            var flagpoleQuery = entMan.EntityQueryEnumerator<MedievalShipFlagpoleComponent, TransformComponent>();
            while (flagpoleQuery.MoveNext(out var flagpoleUid, out _, out var flagpoleXform))
            {
                if (flagpoleXform.GridUid == ship)
                {
                    flagpoleEntity = flagpoleUid;
                    break;
                }
            }

            Assert.That(flagpoleEntity, Is.Not.EqualTo(EntityUid.Invalid),
                "the pirate ship should have a flagpole");
            var flagMarker = entMan.GetComponent<CartographerRadarMarkerComponent>(flagpoleEntity);
            Assert.That(flagMarker.State, Is.EqualTo("pirateflag"),
                "the pirate flag should be raised through the ship's flagpole");

            helmEntity = entMan.GetComponent<ShipGridComponent>(ship).Helm!.Value;
            Assert.That(npc.StationOperators.ContainsKey(helmEntity), Is.True);
            cannonEntity = npc.StationOperators.Keys.FirstOrDefault(station => entMan.HasComponent<CannonComponent>(station));
            Assert.That(cannonEntity, Is.Not.EqualTo(EntityUid.Invalid));
            Assert.That(entMan.HasComponent<CannonComponent>(cannonEntity), Is.True);

            helmOperator = npc.StationOperators[helmEntity];
            cannonOperator = npc.StationOperators[cannonEntity];

            Assert.That(npc.Captain, Is.Not.Null);
            var captain = npc.Captain!.Value;
            Assert.That(npc.Crew, Does.Contain(captain));
            Assert.That(helmOperator, Is.EqualTo(captain), "the captain should have priority at the helm");

            var mapGrid = entMan.GetComponent<MapGridComponent>(ship);
            var crewCenter = mapGrid.LocalAABB.Center;
            var inventory = server.System<InventorySystem>();
            var hands = server.System<SharedHandsSystem>();

            string PrototypeId(EntityUid uid)
            {
                return entMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID ?? string.Empty;
            }

            bool HasSaber(EntityUid member)
            {
                return hands.EnumerateHeld(member)
                    .Any(item => PrototypeId(item) == "MedievalSaberSteel");
            }

            var captainXform = entMan.GetComponent<TransformComponent>(captain);
            Assert.That(captainXform.GridUid, Is.EqualTo(ship));
            Assert.That(
                Vector2.Distance(captainXform.LocalPosition, npc.CaptainSpawnLocal),
                Is.LessThan(0.5f));

            Assert.That(inventory.TryGetSlotEntity(captain, "head", out var captainHead), Is.True);
            Assert.That(PrototypeId(captainHead!.Value), Is.EqualTo("ClothingHeadHatPirate"));
            Assert.That(inventory.TryGetSlotEntity(captain, "eyes", out var captainEyes), Is.True);
            Assert.That(PrototypeId(captainEyes!.Value), Is.EqualTo("ClothingEyesEyepatch"));
            Assert.That(inventory.TryGetSlotEntity(captain, "outerClothing", out var captainCoat), Is.True);
            Assert.That(PrototypeId(captainCoat!.Value), Is.EqualTo("ClothingOuterCoatPirate"));
            Assert.That(inventory.TryGetSlotEntity(captain, "shoes", out var captainShoes), Is.True);
            Assert.That(PrototypeId(captainShoes!.Value), Is.EqualTo("MedievalShoesSpeed"));
            Assert.That(inventory.TryGetSlotEntity(captain, "neck", out var captainNeck), Is.True);
            Assert.That(PrototypeId(captainNeck!.Value), Is.EqualTo("MedaljonDef"));
            Assert.That(inventory.TryGetSlotEntity(captain, "gloves", out var captainGloves), Is.True);
            Assert.That(PrototypeId(captainGloves!.Value), Is.EqualTo("MedievalForstoneGloves"));
            Assert.That(HasSaber(captain), Is.True);

            var armoredCrew = 0;
            foreach (var member in npc.Crew)
            {
                Assert.That(entMan.GetComponent<TransformComponent>(member).GridUid, Is.EqualTo(ship));
                Assert.That(entMan.GetComponent<SSDIndicatorComponent>(member).IsSSD, Is.False);
                Assert.That(entMan.HasComponent<NeedSleepComponent>(member), Is.False);
                Assert.That(entMan.HasComponent<SleepingComponent>(member), Is.False);
                Assert.That(entMan.HasComponent<ForcedSleepImmuneComponent>(member), Is.True);
                Assert.That(entMan.HasComponent<NpcShipCrewMarkerComponent>(member), Is.True);

                if (member == captain)
                    continue;

                var localPosition = entMan.GetComponent<TransformComponent>(member).LocalPosition;
                Assert.That(Vector2.Distance(localPosition, crewCenter), Is.LessThanOrEqualTo(1.5f));

                Assert.That(inventory.TryGetSlotEntity(member, "head", out var head), Is.True);
                Assert.That(PrototypeId(head!.Value), Is.EqualTo("ClothingHeadBandBlack"));
                Assert.That(HasSaber(member), Is.True);

                if (inventory.TryGetSlotEntity(member, "outerClothing", out var bodyArmor) &&
                    PrototypeId(bodyArmor!.Value) == "MedievalClothingOuterArmorIronCuirassLight")
                {
                    armoredCrew++;
                }
            }

            Assert.That(armoredCrew, Is.EqualTo(npc.CrewCount),
                "all pirate sailors should wear an iron cuirass");

            transformSystem.SetCoordinates(
                helmOperator,
                entMan.GetComponent<NpcShipCrewComponent>(helmOperator).StationStandCoordinates);
            transformSystem.SetCoordinates(
                cannonOperator,
                entMan.GetComponent<NpcShipCrewComponent>(cannonOperator).StationStandCoordinates);

            leaver = npc.Crew.First(member =>
                member != captain &&
                member != helmOperator &&
                member != cannonOperator);
            Assert.That(leaver, Is.Not.EqualTo(EntityUid.Invalid));
        });

        await pair.RunTicksSync(150);

        var mobState = server.System<MobStateSystem>();
        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.GetComponent<NpcShipCrewComponent>(helmOperator).StationReady, Is.True);
            Assert.That(entMan.GetComponent<NpcShipCrewComponent>(cannonOperator).StationReady, Is.True);
            Assert.That(entMan.EntityExists(leaver), Is.True);

            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            var chest = npc.TreasureChests[0];
            Assert.That(entMan.GetComponent<TimedDespawnComponent>(chest).Lifetime, Is.GreaterThan(595f));
            Assert.That(npc.Cannons.Count, Is.GreaterThanOrEqualTo(npc.Crew.Count - 1));
            Assert.That(npc.StationOperators.Count, Is.EqualTo(npc.Crew.Count));
            var shipForward = transformSystem.GetWorldRotation(ship).RotateVec(Vector2.UnitY);
            var bowCannons = npc.Cannons
                .Where(cannon =>
                {
                    if (!entMan.TryGetComponent<GunComponent>(cannon, out var gun))
                        return false;
                    var muzzle = transformSystem.GetWorldRotation(cannon).RotateVec(gun.DefaultDirection);
                    return muzzle.LengthSquared() > 0.0001f &&
                           MathF.Abs(Vector2.Dot(Vector2.Normalize(muzzle), Vector2.Normalize(shipForward))) >= 0.5f;
                })
                .ToList();
            Assert.That(bowCannons, Is.Not.Empty, "the ship should have bow cannons");
            Assert.That(bowCannons.All(cannon => npc.StationOperators.ContainsKey(cannon)), Is.True,
                "bow cannons should be manned too");
            Assert.That(npc.TurnGain, Is.EqualTo(2f));
            Assert.That(npc.TurnDamping, Is.EqualTo(0.5f));

            var speedInventory = server.System<InventorySystem>();
            foreach (var member in npc.Crew)
            {
                var movement = entMan.GetComponent<MovementSpeedModifierComponent>(member);
                Assert.That(movement.BaseWalkSpeed, Is.EqualTo(MovementSpeedModifierComponent.DefaultBaseWalkSpeed).Within(0.001f));
                Assert.That(movement.BaseSprintSpeed, Is.EqualTo(MovementSpeedModifierComponent.DefaultBaseSprintSpeed).Within(0.001f));

                var isCaptain = entMan.GetComponent<NpcShipCrewComponent>(member).Captain;
                var isArmored = speedInventory.TryGetSlotEntity(member, "outerClothing", out var armor) &&
                                entMan.GetComponent<MetaDataComponent>(armor!.Value).EntityPrototype?.ID ==
                                "MedievalClothingOuterArmorIronCuirassLight";
                var expectedWalk = isCaptain ? 1.65f : isArmored ? 1.455f : 1.5f;
                var expectedSprint = isCaptain ? 1.605f : isArmored ? 1.455f : 1.5f;
                Assert.That(movement.WalkSpeedModifier, Is.EqualTo(expectedWalk).Within(0.001f));
                Assert.That(movement.SprintSpeedModifier, Is.EqualTo(expectedSprint).Within(0.001f));
            }

            mobState.ChangeMobState(helmOperator, MobState.Dead);
        });

        await pair.RunTicksSync(20);

        EntityUid secondCannonEntity = default;
        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            var crewDebug = string.Join("; ", npc.Crew
                .Where(crew => entMan.EntityExists(crew))
                .Select(crew =>
                {
                    entMan.TryGetComponent<NpcShipCrewComponent>(crew, out var crewComp);
                    var stand = crewComp?.StationStandCoordinates ?? default;
                    var worldPos = transformSystem.GetWorldPosition(crew);
                    var localPos = worldPos - transformSystem.GetWorldPosition(ship);
                    return $"{crew}:alive={mobState.IsAlive(crew)},st={crewComp?.Station},ready={crewComp?.StationReady}," +
                           $"cd={crewComp?.StationCooldownUntil},stand=({stand.Position.X:F2},{stand.Position.Y:F2})," +
                           $"pos=({localPos.X:F2},{localPos.Y:F2})";
                }));
            Assert.That(npc.StationOperators.Count, Is.EqualTo(npc.Crew.Count - 1),
                $"all remaining crew should still be assigned to a station. crew=[{crewDebug}]");
            var speedInventory = server.System<InventorySystem>();
            foreach (var member in npc.Crew)
            {
                if (!mobState.IsAlive(member))
                    continue;

                var isArmored = speedInventory.TryGetSlotEntity(member, "outerClothing", out var armor) &&
                                entMan.GetComponent<MetaDataComponent>(armor!.Value).EntityPrototype?.ID ==
                                "MedievalClothingOuterArmorIronCuirassLight";
                var expected = isArmored ? 0.97f : 1f;
                var movement = entMan.GetComponent<MovementSpeedModifierComponent>(member);
                Assert.That(movement.WalkSpeedModifier, Is.EqualTo(expected).Within(0.001f),
                    "crew speed buff should end when the captain dies");
                Assert.That(movement.SprintSpeedModifier, Is.EqualTo(expected).Within(0.001f),
                    "crew speed buff should end when the captain dies");
            }

            Assert.That(npc.StationOperators.TryGetValue(helmEntity, out var newHelmOperator), Is.True,
                "another crew member should take the helm after the helmsman dies");
            Assert.That(newHelmOperator, Is.Not.EqualTo(helmOperator));
            Assert.That(mobState.IsAlive(newHelmOperator), Is.True);
            helmOperator = newHelmOperator;

            // Pick a cannon operated by a different crew member so killing it does not kill the new helmsman.
            secondCannonEntity = npc.StationOperators
                .Where(entry => entMan.HasComponent<CannonComponent>(entry.Key) && entry.Value != helmOperator)
                .Select(entry => entry.Key)
                .First();
            cannonOperator = npc.StationOperators[secondCannonEntity];
            mobState.ChangeMobState(cannonOperator, MobState.Dead);
        });

        await pair.RunTicksSync(20);

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(npc.StationOperators.TryGetValue(secondCannonEntity, out var newCannonOperator), Is.True);
            Assert.That(newCannonOperator, Is.Not.EqualTo(cannonOperator));
            Assert.That(mobState.IsAlive(newCannonOperator), Is.True);
            Assert.That(npc.StationOperators.TryGetValue(helmEntity, out var helmOperatorNow), Is.True);
            Assert.That(helmOperatorNow, Is.EqualTo(helmOperator),
                "the replacement helmsman should stay assigned to the helm");
        });

        var helmReached = false;
        for (var step = 0; step < 30; step++)
        {
            await pair.RunTicksSync(100);
            await server.WaitAssertion(() =>
            {
                var npc = entMan.GetComponent<NpcShipComponent>(ship);
                if (npc.StationOperators.TryGetValue(helmEntity, out var currentHelmOperator) &&
                    mobState.IsAlive(currentHelmOperator))
                {
                    helmOperator = currentHelmOperator;
                }

                entMan.TryGetComponent<NpcShipCrewComponent>(helmOperator, out var replacedComp);
                helmReached = replacedComp?.StationReady == true;
            });

            if (helmReached)
                break;
        }

        EntityUid enemy = default;
        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            entMan.TryGetComponent<NpcShipCrewComponent>(helmOperator, out var replacedComp);
            entMan.TryGetComponent<NPCSteeringComponent>(helmOperator, out var replacedSteering);
            var hasHelmOp = npc.StationOperators.TryGetValue(helmEntity, out var helmReplacement);
            var helmXform = entMan.GetComponent<TransformComponent>(helmEntity);
            var replacementXform = entMan.GetComponent<TransformComponent>(helmOperator);
            var replacementPos = transformSystem.GetWorldPosition(replacementXform);
            var helmPos = transformSystem.GetWorldPosition(helmXform);
            var retry = npc.StationRetryAfter.TryGetValue(helmEntity, out var retryUntil)
                ? retryUntil.TotalSeconds
                : 0;
            var replacementLocal = Angle.FromDegrees(-transformSystem.GetWorldRotation(ship).Degrees)
                .RotateVec(replacementPos - transformSystem.GetWorldPosition(ship));
            var standWorld = replacedComp != null
                ? transformSystem.ToMapCoordinates(replacedComp.StationStandCoordinates).Position
                : Vector2.Zero;
            var standLocal = Angle.FromDegrees(-transformSystem.GetWorldRotation(ship).Degrees)
                .RotateVec(standWorld - transformSystem.GetWorldPosition(ship));
            Assert.That(replacedComp?.StationReady, Is.True,
                $"the replacement helmsman should actually reach the helm. " +
                $"currentOp={helmReplacement} expected={helmOperator} station={replacedComp?.Station} " +
                $"ready={replacedComp?.StationReady} doAfter={replacedComp?.StationDoAfter} steering={replacedSteering?.Status} " +
                $"pathCount={replacedSteering?.CurrentPath.Count} pathfinding={replacedSteering?.Pathfind} " +
                $"blocked={replacedSteering?.BlockedNodes.Count} obstacleFails={replacedSteering?.ObstacleFailCount} " +
                $"crewLocal={replacementLocal:F2} standLocal={standLocal:F2} " +
                $"distance={Vector2.Distance(replacementPos, helmPos):F2} retry={retry} " +
                $"operators={npc.StationOperators.Count}");
            Assert.That(hasHelmOp, Is.True);
            Assert.That(helmReplacement, Is.EqualTo(helmOperator));

            var mapGrid = entMan.GetComponent<MapGridComponent>(ship);
            enemy = entMan.SpawnEntity("MobHuman", new EntityCoordinates(ship, mapGrid.LocalAABB.Center));
        });

        await pair.RunTicksSync(20);

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(npc.Intruder, Is.EqualTo(enemy));
            entMan.QueueDeleteEntity(enemy);
        });

        await pair.RunTicksSync(20);

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(npc.Intruder, Is.Null);
            var helmEntity = entMan.GetComponent<ShipGridComponent>(ship).Helm!.Value;
            Assert.That(npc.StationOperators.ContainsKey(helmEntity), Is.True);
            transformSystem.SetCoordinates(leaver, new EntityCoordinates(targetGrid, Vector2.Zero));
        });

        await pair.RunTicksSync(20);

        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.EntityExists(leaver), Is.False, "crew member leaving the ship should crumble and be removed");
            Assert.That(entMan.HasComponent<NpcShipComponent>(ship), Is.True);
        });

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            npc.BreakdownIntervalSeconds = 0.25f;
            npc.BreakdownTilesPerTick = 4;
            foreach (var crew in npc.Crew)
            {
                if (entMan.EntityExists(crew))
                    mobState.ChangeMobState(crew, MobState.Dead);
            }
        });

        await pair.RunTicksSync(20);

        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.HasComponent<NpcShipComponent>(ship), Is.False);
            Assert.That(entMan.HasComponent<NpcShipBreakdownComponent>(ship), Is.True);
            Assert.That(entMan.GetComponent<ShipGridComponent>(ship).Helm, Is.Null);
            Assert.That(entMan.GetComponent<ShipGridComponent>(ship).FloodContribution, Is.GreaterThan(0));
            Assert.That(shipFogVisuals.All(fog => !entMan.EntityExists(fog)), Is.True,
                "ship fog should be removed when the NPC ship shuts down");
            Assert.That(targetFogVisuals.All(fog => !entMan.EntityExists(fog)), Is.True,
                "target fog should be removed when the NPC ship shuts down");
        });

        EntityUid secondShip = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(npcShip.TrySpawnNpcShip(
                testMap.MapId,
                new Vector2(-50f, -50f),
                Angle.Zero,
                out secondShip), Is.True);
        });

        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(secondShip);
            Assert.That(npc.AiInitialized, Is.True);
            Assert.That(npc.FogVisuals, Is.Not.Empty,
                "a newly spawned NPC ship should also receive its fog effect");
            foreach (var fog in npc.FogVisuals)
            {
                Assert.That(entMan.GetComponent<TransformComponent>(fog).GridUid, Is.EqualTo(secondShip));
            }
            var grid = entMan.GetComponent<ShipGridComponent>(secondShip);
            Assert.That(grid.Helm, Is.Not.Null);
            entMan.QueueDeleteEntity(grid.Helm!.Value);
        });

        await pair.RunTicksSync(20);

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(secondShip);
            Assert.That(npc.Disabled, Is.True);
            Assert.That(entMan.HasComponent<NpcShipBreakdownComponent>(secondShip), Is.True);

            var grid = entMan.GetComponent<ShipGridComponent>(secondShip);
            Assert.That(grid.Helm, Is.Null);
            Assert.That(grid.HasLoweredAnchor, Is.True);
            Assert.That(grid.Anchors, Is.Not.Empty);
            foreach (var anchor in grid.Anchors)
            {
                Assert.That(entMan.GetComponent<MedievalAnchorComponent>(anchor).Lowered, Is.True);
            }

            Assert.That(npc.Crew.Any(crew => entMan.EntityExists(crew)), Is.True);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CaptainReturnsToHelmAfterIntruder()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var testMap = await pair.CreateTestMap();
        var entMan = server.ResolveDependency<IEntityManager>();
        var npcShip = server.System<NpcShipSystem>();
        var transformSystem = server.System<SharedTransformSystem>();
        var mobState = server.System<MobStateSystem>();

        EntityUid ship = default;
        var targetGrid = testMap.Grid.Owner;
        await server.WaitAssertion(() =>
        {
            entMan.EnsureComponent<ShipGridComponent>(targetGrid);
            var targetWheel = entMan.SpawnEntity("MedievalSteeringWheel", testMap.GridCoords);
            if (entMan.GetComponent<TransformComponent>(targetWheel).GridUid != targetGrid)
                transformSystem.SetParent(targetWheel, targetGrid);

            Assert.That(npcShip.TrySpawnNpcShip(
                testMap.MapId,
                new Vector2(50f, 0f),
                Angle.Zero,
                out ship), Is.True);
            var spawnComp = entMan.GetComponent<NpcShipComponent>(ship);
            spawnComp.AggroRange = 10000f;
            spawnComp.LeashRange = 10000f;
        });

        await pair.RunTicksSync(10);

        EntityUid captain = default;
        EntityUid helm = default;
        EntityUid enemy = default;
        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(npc.Captain, Is.Not.Null);
            captain = npc.Captain!.Value;
            helm = entMan.GetComponent<ShipGridComponent>(ship).Helm!.Value;
            Assert.That(npc.StationOperators.TryGetValue(helm, out var helmOperator), Is.True);
            Assert.That(helmOperator, Is.EqualTo(captain), "the captain should start at the helm");

            var captainXform = entMan.GetComponent<TransformComponent>(captain);
            enemy = entMan.SpawnEntity("MobHuman", captainXform.Coordinates);
            entMan.EnsureComponent<GodmodeComponent>(enemy);
        });

        await pair.RunTicksSync(20);

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(npc.Intruder, Is.EqualTo(enemy));
            var captainCrew = entMan.GetComponent<NpcShipCrewComponent>(captain);
            Assert.That(captainCrew.IntruderAlertUntil, Is.GreaterThan(TimeSpan.Zero));
            Assert.That(captainCrew.Station, Is.Null);
            Assert.That(entMan.GetComponent<HTNComponent>(captain).Enabled, Is.True,
                "the captain should leave the helm to fight the intruder it can see");
            mobState.ChangeMobState(enemy, MobState.Dead);
        });

        var captainAtHelm = false;
        var captainTookCannon = false;
        for (var step = 0; step < 30; step++)
        {
            await pair.RunTicksSync(50);
            await server.WaitAssertion(() =>
            {
                var npc = entMan.GetComponent<NpcShipComponent>(ship);
                if (npc.StationOperators.Any(entry =>
                        entMan.HasComponent<CannonComponent>(entry.Key) && entry.Value == captain))
                {
                    captainTookCannon = true;
                }

                if (npc.StationOperators.TryGetValue(helm, out var helmOperator) &&
                    helmOperator == captain &&
                    entMan.GetComponent<NpcShipCrewComponent>(captain).StationReady)
                {
                    captainAtHelm = true;
                }
            });

            if (captainAtHelm)
                break;
        }

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(npc.Intruder, Is.Null);
            Assert.That(captainAtHelm, Is.True,
                "the captain should return to the helm and actually man it after the intruder is dealt with");
            Assert.That(captainTookCannon, Is.False,
                "the captain should not be assigned to a cannon after fighting an intruder");
            Assert.That(npc.StationOperators.TryGetValue(helm, out var helmOperator), Is.True,
                "the helm should be manned again after the intruder is dealt with");
            Assert.That(helmOperator, Is.EqualTo(captain),
                "the captain should return to the helm instead of taking a cannon");
            var captainCrew = entMan.GetComponent<NpcShipCrewComponent>(captain);
            Assert.That(captainCrew.Station, Is.EqualTo(helm));
            Assert.That(
                npc.StationOperators.Any(entry =>
                    entMan.HasComponent<CannonComponent>(entry.Key) && entry.Value == captain),
                Is.False,
                "the captain should not be assigned to a cannon");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TargetFogTransfersWhenTargetChanges()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var testMap = await pair.CreateTestMap();
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapManager = server.ResolveDependency<IMapManager>();
        var mapSystem = server.System<SharedMapSystem>();
        var transformSystem = server.System<SharedTransformSystem>();
        var npcShip = server.System<NpcShipSystem>();

        EntityUid ship = default;
        var firstTarget = testMap.Grid.Owner;
        EntityUid secondTarget = default;
        EntityUid[] firstFog = default!;
        var tile = new Tile(testMap.Tile.Tile.TypeId);

        await server.WaitAssertion(() =>
        {
            entMan.EnsureComponent<ShipGridComponent>(firstTarget);
            var firstWheel = entMan.SpawnEntity("MedievalSteeringWheel", testMap.GridCoords);
            if (entMan.GetComponent<TransformComponent>(firstWheel).GridUid != firstTarget)
                transformSystem.SetParent(firstWheel, firstTarget);

            Assert.That(npcShip.TrySpawnNpcShip(
                testMap.MapId,
                new Vector2(50f, 0f),
                Angle.Zero,
                out ship), Is.True);
            var spawnComp = entMan.GetComponent<NpcShipComponent>(ship);
            spawnComp.AggroRange = 10000f;
            spawnComp.LeashRange = 10000f;
        });

        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(npc.Target, Is.EqualTo(firstTarget));
            Assert.That(npc.TargetFogTarget, Is.EqualTo(firstTarget));
            Assert.That(npc.TargetFogVisuals, Is.Not.Empty);
            firstFog = npc.TargetFogVisuals.ToArray();

            // Create a second, closer target ship on the same map.
            var secondGrid = mapManager.CreateGridEntity(testMap.MapId);
            secondTarget = secondGrid.Owner;
            transformSystem.SetCoordinates(
                secondTarget,
                new EntityCoordinates(testMap.MapUid, new Vector2(62f, 0f)));
            mapSystem.SetTile(secondTarget, secondGrid.Comp, new Vector2i(0, 0), tile);
            entMan.EnsureComponent<ShipGridComponent>(secondTarget);
            var wheel = entMan.SpawnEntity(
                "MedievalSteeringWheel",
                mapSystem.GridTileToLocal(secondTarget, secondGrid.Comp, new Vector2i(0, 0)));
            if (entMan.GetComponent<TransformComponent>(wheel).GridUid != secondTarget)
                transformSystem.SetParent(wheel, secondTarget);
        });

        await pair.RunTicksSync(90);

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(npc.Target, Is.EqualTo(secondTarget),
                "the closer ship should become the new target");
            Assert.That(npc.TargetFogTarget, Is.EqualTo(secondTarget));
            Assert.That(firstFog.All(fog => !entMan.EntityExists(fog)), Is.True,
                "fog should be removed from the previous target");
            Assert.That(npc.TargetFogVisuals, Is.Not.Empty,
                "fog should appear on the new target ship");
            foreach (var fog in npc.TargetFogVisuals)
            {
                Assert.That(entMan.GetComponent<TransformComponent>(fog).GridUid, Is.EqualTo(secondTarget));
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PiratesKeepWorkingAndOnlyAttackVisibleIntruder()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var testMap = await pair.CreateTestMap();
        var entMan = server.ResolveDependency<IEntityManager>();
        var npcShip = server.System<NpcShipSystem>();
        var transformSystem = server.System<SharedTransformSystem>();
        var mapSystem = server.System<SharedMapSystem>();
        var lookup = server.System<EntityLookupSystem>();

        EntityUid ship = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(npcShip.TrySpawnNpcShip(
                testMap.MapId,
                new Vector2(50f, 0f),
                Angle.Zero,
                out ship), Is.True);
            var spawnComp = entMan.GetComponent<NpcShipComponent>(ship);
            spawnComp.CrewCount = 1;
            spawnComp.ArmoredCrewCount = 0;
        });

        var stationsReady = false;
        for (var step = 0; step < 30; step++)
        {
            await pair.RunTicksSync(50);
            await server.WaitAssertion(() =>
            {
                var npc = entMan.GetComponent<NpcShipComponent>(ship);
                stationsReady = npc.StationOperators.Count >= 2 &&
                                npc.StationOperators.Values.All(operatorUid =>
                                    entMan.TryGetComponent<NpcShipCrewComponent>(operatorUid, out var crewComp) &&
                                    crewComp.StationReady);
            });

            if (stationsReady)
                break;
        }

        var mapGrid = entMan.GetComponent<MapGridComponent>(ship);
        EntityUid helm = default;
        EntityUid helmOperator = default;
        var initialOperators = new Dictionary<EntityUid, EntityUid>();
        EntityUid intruder = default;
        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(stationsReady, Is.True, "the crew should take their stations before the intruder appears");
            helm = entMan.GetComponent<ShipGridComponent>(ship).Helm!.Value;
            Assert.That(npc.StationOperators.TryGetValue(helm, out helmOperator), Is.True);
            initialOperators = new Dictionary<EntityUid, EntityUid>(npc.StationOperators);

            var crew = AliveCrew(entMan, npc);
            var position = FindFarthestDeckPoint(
                entMan, ship, mapGrid, mapSystem, transformSystem, lookup, crew, out var distance);
            Assert.That(distance, Is.GreaterThan(11f),
                "the hidden intruder should start outside the crew's vision radius");

            intruder = entMan.SpawnEntity("MobHuman", new EntityCoordinates(ship, position));
            entMan.EnsureComponent<GodmodeComponent>(intruder);
        });

        await pair.RunTicksSync(120);

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(npc.Intruder, Is.EqualTo(intruder));
            foreach (var member in AliveCrew(entMan, npc))
            {
                Assert.That(entMan.GetComponent<NpcShipCrewComponent>(member).IntruderAlertUntil,
                    Is.EqualTo(TimeSpan.Zero),
                    "crew that cannot see the hiding intruder should not be alerted");
            }

            Assert.That(npc.StationOperators.Count, Is.EqualTo(initialOperators.Count),
                "the crew should keep operating the ship while the intruder is hidden");
            foreach (var (station, operatorUid) in initialOperators)
            {
                Assert.That(npc.StationOperators.TryGetValue(station, out var current), Is.True);
                Assert.That(current, Is.EqualTo(operatorUid));
                Assert.That(entMan.GetComponent<NpcShipCrewComponent>(current).StationReady, Is.True);
            }

            // Put the intruder in plain sight next to the helmsman.
            transformSystem.SetCoordinates(intruder, entMan.GetComponent<TransformComponent>(helmOperator).Coordinates);
        });

        await pair.RunTicksSync(20);

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            var helmCrew = entMan.GetComponent<NpcShipCrewComponent>(helmOperator);
            Assert.That(helmCrew.IntruderAlertUntil, Is.GreaterThan(TimeSpan.Zero),
                "a crew member that sees the intruder should engage it");
            Assert.That(helmCrew.Station, Is.Null,
                "a crew member fighting a visible intruder should leave the station");
            Assert.That(entMan.GetComponent<HTNComponent>(helmOperator).Enabled, Is.True);
            Assert.That(npc.StationOperators.Values, Does.Not.Contain(helmOperator));

            var intruderPos = transformSystem.GetWorldPosition(intruder);
            foreach (var member in AliveCrew(entMan, npc))
            {
                if (Vector2.Distance(transformSystem.GetWorldPosition(member), intruderPos) <= 11f)
                    continue;

                Assert.That(entMan.GetComponent<NpcShipCrewComponent>(member).IntruderAlertUntil,
                    Is.EqualTo(TimeSpan.Zero),
                    "crew that cannot see the intruder should keep their normal duties");
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HelmOperatorReturnsAfterIntruderLeavesShip()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var testMap = await pair.CreateTestMap();
        var entMan = server.ResolveDependency<IEntityManager>();
        var npcShip = server.System<NpcShipSystem>();
        var transformSystem = server.System<SharedTransformSystem>();
        var mobState = server.System<MobStateSystem>();

        EntityUid ship = default;
        var targetGrid = testMap.Grid.Owner;
        await server.WaitAssertion(() =>
        {
            entMan.EnsureComponent<ShipGridComponent>(targetGrid);
            var targetWheel = entMan.SpawnEntity("MedievalSteeringWheel", testMap.GridCoords);
            if (entMan.GetComponent<TransformComponent>(targetWheel).GridUid != targetGrid)
                transformSystem.SetParent(targetWheel, targetGrid);

            Assert.That(npcShip.TrySpawnNpcShip(
                testMap.MapId,
                new Vector2(50f, 0f),
                Angle.Zero,
                out ship), Is.True);
            var spawnComp = entMan.GetComponent<NpcShipComponent>(ship);
            spawnComp.AggroRange = 10000f;
            spawnComp.LeashRange = 10000f;
        });

        await pair.RunTicksSync(10);

        EntityUid intruder = default;
        EntityUid helm = default;
        EntityUid helmOperator = default;
        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            helm = entMan.GetComponent<ShipGridComponent>(ship).Helm!.Value;
            Assert.That(npc.StationOperators.TryGetValue(helm, out helmOperator), Is.True);

            // Put the intruder right next to the helmsman so they can actually see it.
            var helmOperatorXform = entMan.GetComponent<TransformComponent>(helmOperator);
            intruder = entMan.SpawnEntity("MobHuman", helmOperatorXform.Coordinates);
            entMan.EnsureComponent<GodmodeComponent>(intruder);
        });

        await pair.RunTicksSync(20);

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(npc.Intruder, Is.EqualTo(intruder));
            var helmCrew = entMan.GetComponent<NpcShipCrewComponent>(helmOperator);
            Assert.That(helmCrew.IntruderAlertUntil, Is.GreaterThan(TimeSpan.Zero));
            Assert.That(helmCrew.Station, Is.Null);
            Assert.That(entMan.GetComponent<HTNComponent>(helmOperator).Enabled, Is.True);
            Assert.That(npc.StationOperators.Values, Does.Not.Contain(helmOperator));

            // The intruder leaves the ship without dying: the crew must stand down and man the helm again.
            transformSystem.SetCoordinates(intruder, new EntityCoordinates(targetGrid, Vector2.Zero));
        });

        await pair.RunTicksSync(20);

        await server.WaitAssertion(() =>
        {
            var npc = entMan.GetComponent<NpcShipComponent>(ship);
            Assert.That(npc.Intruder, Is.Null);
            Assert.That(npc.StationOperators.TryGetValue(helm, out var helmOperator), Is.True,
                "another crew member should return to the helm after the intruder leaves");
            Assert.That(mobState.IsAlive(helmOperator), Is.True);
        });

        var helmReady = false;
        for (var step = 0; step < 30; step++)
        {
            await pair.RunTicksSync(50);
            await server.WaitAssertion(() =>
            {
                var npc = entMan.GetComponent<NpcShipComponent>(ship);
                helmReady = npc.StationOperators.TryGetValue(helm, out var helmOperator) &&
                            mobState.IsAlive(helmOperator) &&
                            entMan.TryGetComponent<NpcShipCrewComponent>(helmOperator, out var crewComp) &&
                            crewComp.StationReady;
            });

            if (helmReady)
                break;
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(helmReady, Is.True,
                "the helmsman should return to the helm and start operating it after the intruder leaves");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SunkShipTakesStairsAndSteeringOarsWithIt()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var testMap = await pair.CreateTestMap();
        var entMan = server.ResolveDependency<IEntityManager>();
        var npcShip = server.System<NpcShipSystem>();

        EntityUid ship = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(npcShip.TrySpawnNpcShip(
                testMap.MapId,
                new Vector2(50f, 0f),
                Angle.Zero,
                out ship), Is.True);
        });

        await pair.RunTicksSync(10);

        EntityUid stair = default;
        EntityUid oar = default;
        EntityUid survivor = default;
        await server.WaitAssertion(() =>
        {
            var query = entMan.EntityQueryEnumerator<TransformComponent>();
            while (query.MoveNext(out var uid, out var xform))
            {
                if (xform.ParentUid != ship)
                    continue;

                var prototypeId = entMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID;
                if (prototypeId is "StairWood" or "StairStageWood")
                    stair = uid;
                else if (entMan.HasComponent<SteeringOarComponent>(uid))
                    oar = uid;
            }

            Assert.That(stair, Is.Not.EqualTo(EntityUid.Invalid), "the pirate ship should have wooden stairs");
            Assert.That(oar, Is.Not.EqualTo(EntityUid.Invalid), "the pirate ship should have a steering oar");

            survivor = entMan.SpawnEntity("Crowbar", new EntityCoordinates(ship, Vector2.Zero));
            Assert.That(entMan.GetComponent<TransformComponent>(survivor).ParentUid, Is.EqualTo(ship));

            var shipGrid = entMan.GetComponent<ShipGridComponent>(ship);
            var drowning = entMan.GetComponent<ShipDrowningComponent>(ship);
            drowning.DrownLevel = shipGrid.TileCount * drowning.MaxFloodPerTile + 1f;
        });

        await pair.RunTicksSync(120);

        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.EntityExists(ship), Is.False, "the drowned ship should be removed");
            Assert.That(entMan.EntityExists(stair), Is.False,
                "wooden stairs should sink together with the ship");
            Assert.That(entMan.EntityExists(oar), Is.False,
                "the steering oar should sink together with the ship");
            Assert.That(entMan.EntityExists(survivor), Is.True,
                "other ship children should still be moved onto the map when the ship sinks");
        });

        await pair.CleanReturnAsync();
    }

    private static List<EntityUid> AliveCrew(IEntityManager entMan, NpcShipComponent ship)
    {
        var crew = new List<EntityUid>();
        var mobState = entMan.System<MobStateSystem>();
        foreach (var member in ship.Crew)
        {
            if (entMan.EntityExists(member) && mobState.IsAlive(member))
                crew.Add(member);
        }

        return crew;
    }

    private static Vector2 FindFarthestDeckPoint(
        IEntityManager entMan,
        EntityUid ship,
        MapGridComponent mapGrid,
        SharedMapSystem mapSystem,
        SharedTransformSystem transformSystem,
        EntityLookupSystem lookup,
        List<EntityUid> avoid,
        out float maxMinDistance)
    {
        var best = mapGrid.LocalAABB.Center;
        maxMinDistance = -1f;
        var tileContents = new HashSet<EntityUid>();

        foreach (var tileRef in mapSystem.GetAllTiles(ship, mapGrid))
        {
            if (tileRef.Tile.IsEmpty)
                continue;

            tileContents.Clear();
            lookup.GetEntitiesInTile(tileRef, tileContents, LookupFlags.Uncontained);
            var blocked = false;
            foreach (var ent in tileContents)
            {
                if (ent == ship || entMan.HasComponent<ShipHullProjectileColliderComponent>(ent))
                    continue;

                if (entMan.TryGetComponent<PhysicsComponent>(ent, out var body) &&
                    (body.BodyType == BodyType.Static || body.BodyType == BodyType.Kinematic))
                {
                    blocked = true;
                    break;
                }
            }

            if (blocked)
                continue;

            var local = mapSystem.GridTileToLocal(ship, mapGrid, tileRef.GridIndices).Position;
            var world = transformSystem.ToMapCoordinates(new EntityCoordinates(ship, local)).Position;
            var minDistance = float.MaxValue;
            foreach (var member in avoid)
            {
                if (!entMan.EntityExists(member))
                    continue;

                minDistance = MathF.Min(
                    minDistance,
                    Vector2.Distance(world, transformSystem.GetWorldPosition(member)));
            }

            if (minDistance > maxMinDistance)
            {
                maxMinDistance = minDistance;
                best = local;
            }
        }

        return best;
    }
}
