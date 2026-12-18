using System.Linq;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Gravity;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Fluids.Components;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Projectiles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class CrabProjectileTest : RobustIntegrationTest
{
    private const string TargetPrototype = """
        - type: entity
          id: CrabProjectileTestTarget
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
                layer:
                - MobLayer
        """;

    [TestCase("MedievalMobCrabAqua", false)]
    [TestCase("MedievalMobCrabAqua", true)]
    [TestCase("MedievalMobCrabDevil", false)]
    [TestCase("MedievalMobCrabDevilRanged", true)]
    public async Task ShotSpillsOnlyOnImpact(string crabPrototype, bool hitWall)
    {
        var devilCrab = crabPrototype != "MedievalMobCrabAqua";
        var projectilePrototype = devilCrab ? "MedievalDevilCrabProjectile" : "MedievalAquaCrabProjectile";
        var reagent = devilCrab ? "Blood" : "Water";
        var volume = devilCrab ? 10f : 30f;
        var options = new ServerIntegrationOptions
        {
            Pool = false,
            ContentStart = true,
            LoadTestAssembly = false,
            ExtraPrototypes = TargetPrototype,
            ContentAssemblies = [typeof(Content.Server.Entry.EntryPoint).Assembly, typeof(Content.Shared.Entry.EntryPoint).Assembly],
            Options = new() { LoadConfigAndUserData = false },
        };
        foreach (var (cvar, value) in PoolManager.TestCvars)
            options.CVarOverrides[cvar] = value;

        using var server = StartServer(options);
        await server.WaitIdleAsync();

        var entities = server.EntMan;
        var timing = server.ResolveDependency<IGameTiming>();
        EntityUid target = default;
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            maps.CreateMap(out var map);
            var grid = server.MapMan.CreateGridEntity(map);
            var plating = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x < 12; x++)
            {
                for (var y = 0; y < 3; y++)
                    maps.SetTile(grid, new Vector2i(x, y), plating);
            }

            server.System<GravitySystem>().EnableGravity(grid.Owner);
            var crab = entities.SpawnEntity(crabPrototype, new EntityCoordinates(grid.Owner, 2.5f, 1.5f));
            var impact = new EntityCoordinates(grid.Owner, 8.5f, 1.5f);
            target = entities.SpawnEntity(hitWall ? "WallReinforced" : "CrabProjectileTestTarget", impact);

            var attack = entities.GetComponent<NpcRangedAttackComponent>(crab);
            var thresholds = server.System<MobThresholdSystem>();
            Assert.That(thresholds.GetThresholdForState(crab, MobState.Dead).Float(), Is.EqualTo(devilCrab ? 42 : 50));
            Assert.That(entities.GetComponent<PoiseComponent>(crab).PoiseThreshold, Is.EqualTo(devilCrab ? 50 : 20));
            Assert.That(entities.GetComponent<PoiseDamageComponent>(crab).RangedPoiseDamage, Is.EqualTo(devilCrab ? 0 : 5));
            Assert.That(attack.PlayerShotStaminaCost, Is.EqualTo(9));
            Assert.That(attack.Ai.Priority, Is.EqualTo(crabPrototype == "MedievalMobCrabDevil" ? NpcAttackPriority.Melee : NpcAttackPriority.Ranged));
            Assert.That(attack.Ai.MaintainDistance, Is.EqualTo(10));
            Assert.That(attack.Ai.MinimumShootDistance, Is.EqualTo(5));

            server.System<SharedCombatModeSystem>().SetInCombatMode(crab, true);
            Assert.That(server.System<AdvancedAttackSystem>().TryStartNpcRangedShot(crab, impact, timing.CurTick), Is.True);
        });

        await server.WaitRunTicks((int)Math.Ceiling(1.65 / timing.TickPeriod.TotalSeconds));
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.EntityQuery<PuddleComponent>(), Is.Empty);
            var query = entities.EntityQueryEnumerator<ProjectileComponent, MetaDataComponent>();
            Assert.That(query.MoveNext(out var projectile, out _, out var metadata), Is.True);
            Assert.That(metadata!.EntityPrototype?.ID, Is.EqualTo(projectilePrototype));
            var solutions = server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(projectile, "payload", out _, out var payload), Is.True);
            Assert.That(payload!.Volume.Float(), Is.EqualTo(volume));
            Assert.That(payload.Contents.Single().Reagent.Prototype, Is.EqualTo(reagent));
        });

        await server.WaitRunTicks((int)Math.Ceiling(0.7 / timing.TickPeriod.TotalSeconds));
        await server.WaitAssertion(() =>
        {
            var puddles = server.System<PuddleSystem>();
            var query = entities.EntityQueryEnumerator<PuddleComponent>();
            var spilled = 0f;
            while (query.MoveNext(out var uid, out var puddle))
                spilled += puddles.CurrentVolume(uid, puddle).Float();
            Assert.That(spilled, Is.EqualTo(volume).Within(0.5));
            Assert.That(entities.EntityQuery<ProjectileComponent, MetaDataComponent>()
                .Any(entity => entity.Item2.EntityPrototype?.ID == projectilePrototype), Is.False);

            if (hitWall)
                return;

            var damage = entities.GetComponent<DamageableComponent>(target).Damage.DamageDict;
            if (devilCrab)
            {
                Assert.That(damage["Bloodloss"].Float(), Is.EqualTo(5f));
                Assert.That(damage["Asphyxiation"].Float(), Is.EqualTo(5f));
            }
            else
            {
                Assert.That(damage["Blunt"].Float(), Is.EqualTo(3.83f));
                Assert.That(damage["Cold"].Float(), Is.EqualTo(8.92f));
            }
        });
    }
}
