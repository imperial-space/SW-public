using System.Numerics;
using Content.Server.Gravity;
using Content.Server.Imperial.Medieval.NPCCombat;
using Content.Server.NPC.Components;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class SkeletonArcherTacticsTest : RobustIntegrationTest
{
    [Test]
    public async Task AttackPriorityAndRetreatDriveArcherCombat()
    {
        var options = new ServerIntegrationOptions
        {
            Pool = false,
            ContentStart = true,
            LoadTestAssembly = false,
            ContentAssemblies = [typeof(Content.Server.Entry.EntryPoint).Assembly, typeof(Content.Shared.Entry.EntryPoint).Assembly],
            Options = new() { LoadConfigAndUserData = false },
        };
        foreach (var (cvar, value) in PoolManager.TestCvars)
            options.CVarOverrides[cvar] = value;

        using var server = StartServer(options);
        await server.WaitIdleAsync();

        var entities = server.EntMan;
        var transforms = server.System<SharedTransformSystem>();
        var attacks = server.System<AdvancedAttackSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        EntityUid archer = default;
        EntityUid target = default;
        var ticksBeforeStrike = 0;
        var ticksUntilRanged = 0;
        var startRetreatDistance = 0f;

        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            maps.CreateMap(out var mapId);
            var floor = server.MapMan.CreateGridEntity(mapId);
            var plating = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x < 22; x++)
            {
                for (var y = 0; y < 3; y++)
                    maps.SetTile(floor.Owner, floor.Comp, new Vector2i(x, y), plating);
            }
            server.System<GravitySystem>().EnableGravity(floor.Owner);

            archer = entities.SpawnEntity("MedievalMobSkeletArcher", new EntityCoordinates(floor.Owner, 8.5f, 1.5f));
            target = entities.SpawnEntity("MobHuman", new EntityCoordinates(floor.Owner, 15.5f, 1.5f));
            Assert.That(entities.GetComponent<NpcRangedAttackComponent>(archer).Ai.Priority, Is.EqualTo(NpcAttackPriority.Ranged));
        });

        await server.WaitRunTicks(32);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<NPCRangedCombatComponent>(archer).Target, Is.EqualTo(target));
            Assert.That(attacks.IsRangedWindingUp(archer), Is.True);
            Assert.That(entities.HasComponent<NPCMeleeCombatComponent>(archer), Is.False);

            attacks.CancelRangedWindup(archer);
            var defaultPriority = new NpcRangedAiSettings().Priority;
            Assert.That(defaultPriority, Is.EqualTo(NpcAttackPriority.Melee));
            entities.GetComponent<NpcRangedAttackComponent>(archer).Ai.Priority = defaultPriority;
        });

        await server.WaitRunTicks(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<NPCMeleeCombatComponent>(archer).Target, Is.EqualTo(target));
            Assert.That(attacks.IsRangedWindingUp(archer), Is.False);
            entities.GetComponent<NpcRangedAttackComponent>(archer).Ai.Priority = NpcAttackPriority.Ranged;
        });

        await server.WaitRunTicks(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.HasComponent<NPCMeleeCombatComponent>(archer), Is.False);
            Assert.That(attacks.IsRangedWindingUp(archer), Is.True);
            MoveTarget(1f);
        });

        await server.WaitRunTicks(2);
        await server.WaitAssertion(() =>
        {
            var melee = entities.GetComponent<AdvancedLightAttackComponent>(archer);
            Assert.That(AdvancedAttackSystem.IsPending(melee), Is.True);
            ticksBeforeStrike = (int) ((melee.Strikes - timing.CurTime).Ticks / timing.TickPeriod.Ticks) - 1;
        });

        await server.WaitRunTicks(ticksBeforeStrike);
        await server.WaitAssertion(() => MoveTarget(1.9f));

        await server.WaitRunTicks(4);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<AdvancedLightAttackComponent>(archer).Phase, Is.EqualTo(AdvancedLightAttackPhase.Recovery));
            startRetreatDistance = DistanceToTarget();
            Assert.That(startRetreatDistance, Is.GreaterThan(entities.GetComponent<MeleeWeaponComponent>(archer).Range));
            Assert.That(entities.GetComponent<NpcTacticsComponent>(archer).RetreatStart, Is.Not.Null);
        });

        await server.WaitRunTicks(14);
        await server.WaitAssertion(() =>
        {
            Assert.That(DistanceToTarget(), Is.GreaterThan(startRetreatDistance + 0.5f));
            var weapon = entities.GetComponent<MeleeWeaponComponent>(archer);
            ticksUntilRanged = (int) ((weapon.NextAttack - timing.CurTime).Ticks / timing.TickPeriod.Ticks) + 8;
        });

        await server.WaitRunTicks(ticksUntilRanged);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.HasComponent<NPCMeleeCombatComponent>(archer), Is.False);
            Assert.That(attacks.IsRangedWindingUp(archer), Is.True);
        });

        void MoveTarget(float distance)
        {
            var origin = entities.GetComponent<TransformComponent>(archer).Coordinates;
            transforms.SetCoordinates(target, origin.Offset(new Vector2(distance, 0)));
        }

        float DistanceToTarget()
            => Vector2.Distance(transforms.GetWorldPosition(archer), transforms.GetWorldPosition(target));
    }
}
