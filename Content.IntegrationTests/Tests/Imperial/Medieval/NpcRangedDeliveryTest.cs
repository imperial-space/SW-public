using System.Linq;
using Content.Server.Gravity;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class NpcRangedDeliveryTest : RobustIntegrationTest
{
    private const string TestPrototypes = """
        - type: npcRangedTimingPreset
          id: TestNpcRangedDeliveryTiming
          fireDelay: 0.1
          releaseCueTime: 0.05
          recovery: 4

        - type: entity
          id: TestNpcRangedDamageTarget
          components:
          - type: Damageable
            damageContainer: Biological
          - type: Physics
            bodyType: Static
          - type: Fixtures
            fixtures:
              target:
                shape: !type:PhysShapeCircle
                  radius: 0.35
                mask:
                - MobMask
                layer:
                - MobLayer

        - type: entity
          id: TestNpcRangedProtectedTarget
          parent: TestNpcRangedDamageTarget
          components:
          - type: RequireProjectileTarget

        - type: entity
          id: TestNpcNovaCaster
          parent: MobHuman
          components:
          - type: NpcRangedAttack
            projectileBehavior: SpawnedExplosion
            projectilePreset: Nova
            timingPreset: TestNpcRangedDeliveryTiming
            damageBudgetOverride: 48
            ammoCapacity: 3
            rechargeCooldown: 30
            explosion:
              type: Default
              radius: Small
              budgetShare: 1
              chain:
                pattern: Bidirectional
                steps: 1
                spacing: 5
                stepInterval: 0.3

        - type: hitscan
          id: TestNpcRangedDeliveryHitscan
          reflective: None
          collisionMask: 64
          damage:
            types:
              Piercing: 100

        - type: npcProjectilePreset
          id: TestNpcRangedDeliveryBeam
          hitscan: TestNpcRangedDeliveryHitscan

        - type: npcProjectilePreset
          id: TestNpcRangedDeliverySpawnedBeam
          hitscan: TestNpcRangedDeliveryHitscan
          hitscanAnimation:
            type: Lightning
          spawnedHitscan:
            spawnedEntity: MedievalNpcNovaEffect
            minSpawnRadius: 1.5
            maxSpawnRadius: 1.5
            spawnCount: 2
            spawnLifetime: 1.001
            trackTarget: false

        - type: entity
          id: TestNpcHitscanCaster
          parent: MobHuman
          components:
          - type: NpcRangedAttack
            projectileBehavior: Hitscan
            projectilePreset: TestNpcRangedDeliveryBeam
            timingPreset: TestNpcRangedDeliveryTiming
            damageBudgetOverride: 10
            damageProfile: Arrow
            ammoCapacity: 3
            rechargeCooldown: 30

        - type: entity
          id: TestNpcSpawnedHitscanCaster
          parent: TestNpcHitscanCaster
          components:
          - type: NpcRangedAttack
            projectileBehavior: SpawnedHitscan
            projectilePreset: TestNpcRangedDeliverySpawnedBeam

        - type: entity
          id: TestNpcCrossbowReloadCaster
          parent: TestNpcHitscanCaster
          components:
          - type: NpcRangedAttack
            windupAnimation: Crossbow
            ammoCapacity: 1
            rechargeCooldown: 1.2

        - type: entity
          id: TestNpcBiologicalReloadCaster
          parent: TestNpcCrossbowReloadCaster
          components:
          - type: NpcRangedAttack
            windupAnimation: Biological

        - type: entity
          id: TestNpcExplosiveHitscanCaster
          parent: TestNpcHitscanCaster
          components:
          - type: NpcRangedAttack
            damageBudgetOverride: 48
            explosion:
              type: Default
              radius: Small
              budgetShare: 1
        """;

    public enum DeliveryCase
    {
        Direct,
        ProtectedTarget,
        TargetAreaBlast,
        Delayed,
        NovaChain,
    }

    [TestCase("TestNpcNovaCaster", DeliveryCase.NovaChain)]
    [TestCase("TestNpcHitscanCaster", DeliveryCase.Direct)]
    [TestCase("TestNpcHitscanCaster", DeliveryCase.ProtectedTarget)]
    [TestCase("TestNpcSpawnedHitscanCaster", DeliveryCase.Delayed)]
    [TestCase("TestNpcExplosiveHitscanCaster", DeliveryCase.TargetAreaBlast)]
    public async Task ReleaseUsesTheNpcBudgetAndConsumesOneShot(string casterPrototype, DeliveryCase delivery)
    {
        var chain = delivery == DeliveryCase.NovaChain;
        var delayed = delivery is DeliveryCase.Delayed or DeliveryCase.NovaChain;
        var targetAreaBlast = delivery == DeliveryCase.TargetAreaBlast;
        var protectedTarget = delivery == DeliveryCase.ProtectedTarget;
        var explicitlyTargeted = delivery == DeliveryCase.Delayed;
        using var server = StartDeliveryServer();
        await server.WaitIdleAsync();
        await server.WaitRunTicks(1);

        var entities = server.EntMan;
        var timing = server.ResolveDependency<IGameTiming>();
        EntityUid caster = default;
        EntityUid near = default;
        EntityUid center = default;
        EntityUid far = default;
        MapId mapId = default;
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            maps.CreateMap(out mapId);
            var grid = server.MapMan.CreateGridEntity(mapId);
            var plating = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x < 18; x++)
            {
                for (var y = 0; y < 9; y++)
                    maps.SetTile(grid.Owner, grid.Comp, new Vector2i(x, y), plating);
            }

            server.System<GravitySystem>().EnableGravity(grid.Owner);
            caster = entities.SpawnEntity(casterPrototype, new EntityCoordinates(grid.Owner, 2.5f, 4.5f));
            var nearPrototype = protectedTarget || explicitlyTargeted ? "TestNpcRangedProtectedTarget" : "TestNpcRangedDamageTarget";
            near = entities.SpawnEntity(nearPrototype, new EntityCoordinates(grid.Owner, chain ? 5.5f : 6.5f, 4.5f));
            center = entities.SpawnEntity("TestNpcRangedDamageTarget", new EntityCoordinates(grid.Owner, 10.5f,
                targetAreaBlast || protectedTarget ? 5.5f : 4.5f));
            far = entities.SpawnEntity("TestNpcRangedDamageTarget", new EntityCoordinates(grid.Owner, 15.5f, protectedTarget ? 5.5f : 4.5f));
            var combat = server.System<SharedCombatModeSystem>();
            combat.SetInCombatMode(caster, true);
            var target = new EntityCoordinates(grid.Owner, chain || targetAreaBlast ? 10.5f : 6.5f, 4.5f);
            var attacks = server.System<AdvancedAttackSystem>();
            Assert.That(attacks.TryStartNpcRangedShot(caster, target, timing.CurTick, explicitlyTargeted ? near : null), Is.True);
        });

        await server.WaitRunTicks((int)Math.Ceiling(0.8 / timing.TickPeriod.TotalSeconds));
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<BasicEntityAmmoProviderComponent>(caster).Count, Is.EqualTo(2));
            if (delayed)
            {
                Assert.That(entities.EntityQuery<MetaDataComponent>().Count(meta => meta.EntityPrototype?.ID == "MedievalNpcNovaEffect"), Is.EqualTo(2));
                Assert.That(entities.GetComponent<DamageableComponent>(near).TotalDamage.Float(), Is.Zero);
            }
            else if (targetAreaBlast)
            {
                Assert.That(entities.GetComponent<DamageableComponent>(near).TotalDamage.Float(), Is.Zero);
                Assert.That(entities.GetComponent<DamageableComponent>(center).TotalDamage.Float(), Is.GreaterThan(0f));
            }
            else
            {
                var expectedDamage = protectedTarget ? 0f : 6f;
                Assert.That(entities.GetComponent<DamageableComponent>(near).TotalDamage.Float(), Is.EqualTo(expectedDamage));
            }
        });

        if (chain)
        {
            var maps = server.System<SharedMapSystem>();
            await server.WaitPost(() => maps.SetPaused(mapId, true));
            await server.WaitRunTicks((int)Math.Ceiling(1.5 / timing.TickPeriod.TotalSeconds));
            await server.WaitAssertion(() =>
            {
                Assert.That(entities.GetComponent<DamageableComponent>(near).TotalDamage.Float(), Is.Zero);
                Assert.That(entities.EntityQuery<MetaDataComponent>(includePaused: true)
                    .Count(meta => meta.EntityPrototype?.ID == "MedievalNpcNovaEffect"), Is.EqualTo(2));
                maps.SetPaused(mapId, false);
            });
            await server.WaitRunTicks((int)Math.Ceiling(0.3 / timing.TickPeriod.TotalSeconds));
            await server.WaitAssertion(() =>
                Assert.That(entities.GetComponent<DamageableComponent>(near).TotalDamage.Float(), Is.Zero));
        }

        if (delayed)
        {
            await server.WaitRunTicks((int)Math.Ceiling(2.0 / timing.TickPeriod.TotalSeconds));
            await server.WaitAssertion(() =>
            {
                var damage = entities.GetComponent<DamageableComponent>(near).TotalDamage.Float();
                if (chain)
                {
                    Assert.That(damage, Is.GreaterThan(0f));
                    Assert.That(entities.GetComponent<DamageableComponent>(far).TotalDamage.Float(), Is.GreaterThan(0f));
                }
                else
                {
                    Assert.That(damage, Is.EqualTo(6f));
                    Assert.That(entities.GetComponent<DamageableComponent>(far).TotalDamage.Float(), Is.Zero);
                }

                Assert.That(entities.GetComponent<DamageableComponent>(center).TotalDamage.Float(), Is.Zero);
                Assert.That(entities.GetComponent<BasicEntityAmmoProviderComponent>(caster).Count, Is.EqualTo(2));
                Assert.That(entities.EntityQuery<MetaDataComponent>().Any(meta => meta.EntityPrototype?.ID == "MedievalNpcNovaEffect"), Is.False);
            });
        }
    }

    [TestCase("TestNpcCrossbowReloadCaster", true)]
    [TestCase("TestNpcBiologicalReloadCaster", false)]
    public async Task ReloadUsesDoAfterOnlyForCrossbows(string casterPrototype, bool showsReload)
    {
        using var server = StartDeliveryServer();
        await server.WaitIdleAsync();
        await server.WaitRunTicks(1);

        var entities = server.EntMan;
        var timing = server.ResolveDependency<IGameTiming>();
        EntityUid caster = default;
        await server.WaitAssertion(() =>
        {
            var map = server.System<SharedMapSystem>().CreateMap(out _);
            caster = entities.SpawnEntity(casterPrototype, new EntityCoordinates(map, 2.5f, 4.5f));
            server.System<SharedCombatModeSystem>().SetInCombatMode(caster, true);
            var target = new EntityCoordinates(map, 6.5f, 4.5f);
            Assert.That(server.System<AdvancedAttackSystem>().TryStartNpcRangedShot(caster, target, timing.CurTick), Is.True);
        });

        await server.WaitRunTicks((int)Math.Ceiling(0.5 / timing.TickPeriod.TotalSeconds));
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<BasicEntityAmmoProviderComponent>(caster).Count, Is.Zero);
            var reloading = entities.TryGetComponent<DoAfterComponent>(caster, out var doAfters) &&
                doAfters.DoAfters.Values.Any(action => action.Args.Event is NpcCrossbowReloadDoAfterEvent &&
                    !action.Cancelled && !action.Completed && !action.Args.Hidden);
            Assert.That(reloading, Is.EqualTo(showsReload));
        });

        await server.WaitRunTicks((int)Math.Ceiling(1.2 / timing.TickPeriod.TotalSeconds));
        await server.WaitAssertion(() =>
            Assert.That(entities.GetComponent<BasicEntityAmmoProviderComponent>(caster).Count, Is.EqualTo(1)));
    }

    private ServerIntegrationInstance StartDeliveryServer()
    {
        var options = new ServerIntegrationOptions
        {
            Pool = false,
            ContentStart = true,
            LoadTestAssembly = false,
            ExtraPrototypes = TestPrototypes,
            ContentAssemblies = [typeof(Content.Server.Entry.EntryPoint).Assembly, typeof(Content.Shared.Entry.EntryPoint).Assembly],
            Options = new() { LoadConfigAndUserData = false },
        };
        foreach (var (cvar, value) in PoolManager.TestCvars)
            options.CVarOverrides[cvar] = value;

        return StartServer(options);
    }
}
