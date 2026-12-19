using System.Numerics;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.CCVar;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Additions;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests.Imperial.Medieval.Weapons.Ranged;

[TestFixture]
public sealed class HitscanGunTest : RobustIntegrationTest
{
    private const string Prototypes = """
        - type: entity
          id: TestMedievalHitscanGun
          components:
          - type: Gun
            minAngle: 0
            maxAngle: 0
            soundGunshot: null

        - type: entity
          id: TestMedievalHitscanReflector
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
          - type: Reflect
            reflectProb: 1
            spread: 0
            soundOnReflect: null

        - type: hitscan
          id: TestMedievalUnreflectableHitscan
          reflective: None
          damage:
            types:
              Piercing: 10

        - type: hitscan
          id: TestMedievalReflectableHitscan
          reflective: Energy
          staminaDamage: 10
          damage:
            types:
              Piercing: 10
        """;

    [TestCase("TestMedievalUnreflectableHitscan", 10f)]
    [TestCase("TestMedievalReflectableHitscan", 0f)]
    public async Task GunDamagesOnlyTheTerminalHit(string hitscanId, float expectedDamage)
    {
        using var server = StartHitscanServer();
        await server.WaitIdleAsync();
        var entities = server.EntMan;

        await server.WaitAssertion(() =>
        {
            var (origin, targetPoint) = CreateShotLine(server);
            var gun = entities.SpawnEntity("TestMedievalHitscanGun", origin);
            var target = entities.SpawnEntity("TestMedievalHitscanReflector", targetPoint);
            var hitscan = server.ProtoMan.Index(new ProtoId<HitscanPrototype>(hitscanId));

            server.System<GunSystem>().Shoot(gun, entities.GetComponent<GunComponent>(gun), [(null, hitscan)],
                origin, targetPoint, out _);

            Assert.That(entities.GetComponent<DamageableComponent>(target).TotalDamage.Float(), Is.EqualTo(expectedDamage));
        });
    }

    [Test]
    public async Task ReflectedShotUsesTheShootersShieldForAllDamage()
    {
        using var server = StartHitscanServer();
        await server.WaitIdleAsync();
        var entities = server.EntMan;

        await server.WaitAssertion(() =>
        {
            server.ResolveDependency<IConfigurationManager>().SetCVar(CCVars.GuardPowerEnabled, true);
            var now = server.ResolveDependency<IGameTiming>().CurTime;
            var (origin, targetPoint) = CreateShotLine(server);
            var shooter = entities.SpawnEntity("MobHuman", origin);
            entities.RemoveComponent<ShieldOnStartupComponent>(shooter);
            var shield = entities.SpawnEntity("MedievalBucklerIron", origin);
            var gun = entities.SpawnEntity("TestMedievalHitscanGun", origin);
            entities.SpawnEntity("TestMedievalHitscanReflector", targetPoint);
            entities.EnsureComponent<PoiseDamageComponent>(gun).RangedPoiseDamage = 20;
            var poise = entities.EnsureComponent<PoiseComponent>(shooter);
            var health = entities.GetComponent<DamageableComponent>(shooter);
            var shieldHealth = entities.GetComponent<DamageableComponent>(shield);

            server.System<SharedTransformSystem>().SetLocalRotation(shooter, Vector2.UnitX.ToWorldAngle());
            server.System<SharedCombatModeSystem>().SetInCombatMode(shooter, true);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(shooter, shield, animate: false), Is.True);
            var blocking = server.System<MedievalBlockingSystem>();
            Assert.That(blocking.TryStartPlayerBlock(shooter, shield, now, out _), Is.True);
            Assert.That(blocking.TryGetGuardPower(shooter, out var initialGuard, out _), Is.True);
            var staminaCoefficient = blocking.GetGuard(shooter, now)!.Value.PoiseAndStaminaCoefficient;

            var stamina = server.System<SharedStaminaSystem>();
            var initialHealthDamage = health.TotalDamage;
            var initialShieldDamage = shieldHealth.TotalDamage;
            var initialStaminaDamage = stamina.GetStaminaDamage(shooter);
            var initialPoiseDamage = poise.PoiseDamage;
            var hitscan = server.ProtoMan.Index(new ProtoId<HitscanPrototype>("TestMedievalReflectableHitscan"));

            server.System<GunSystem>().Shoot(gun, entities.GetComponent<GunComponent>(gun), [(null, hitscan)],
                origin, targetPoint, out _, user: shooter);

            Assert.Multiple(() =>
            {
                Assert.That(health.TotalDamage, Is.EqualTo(initialHealthDamage));
                Assert.That(shieldHealth.TotalDamage, Is.GreaterThan(initialShieldDamage));
                Assert.That(stamina.GetStaminaDamage(shooter) - initialStaminaDamage,
                    Is.EqualTo(hitscan.StaminaDamage * staminaCoefficient).Within(0.001f));
                Assert.That(poise.PoiseDamage, Is.EqualTo(initialPoiseDamage));
                Assert.That(blocking.TryGetGuardPower(shooter, out var guardAfter, out _), Is.True);
                Assert.That(guardAfter, Is.EqualTo(initialGuard - 10f));
                Assert.That(blocking.GetBlockAgainst(shooter, shooter), Is.Null, "A later self-origin effect must not inherit the reflected shot's guard.");
            });
        });
    }

    private ServerIntegrationInstance StartHitscanServer()
    {
        var options = new ServerIntegrationOptions
        {
            Pool = false,
            ContentStart = true,
            LoadTestAssembly = false,
            ExtraPrototypes = Prototypes,
            ContentAssemblies = [typeof(Content.Server.Entry.EntryPoint).Assembly, typeof(Content.Shared.Entry.EntryPoint).Assembly],
            Options = new() { LoadConfigAndUserData = false },
        };
        foreach (var (cvar, value) in PoolManager.TestCvars)
            options.CVarOverrides[cvar] = value;

        return StartServer(options);
    }

    private static (EntityCoordinates Origin, EntityCoordinates Target) CreateShotLine(ServerIntegrationInstance server)
    {
        var maps = server.System<SharedMapSystem>();
        maps.CreateMap(out var mapId);
        var grid = server.MapMan.CreateGridEntity(mapId);
        var plating = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
        for (var x = 0; x < 5; x++)
            maps.SetTile(grid.Owner, grid.Comp, new Vector2i(x, 0), plating);

        var origin = new EntityCoordinates(grid.Owner, 0.5f, 0.5f);
        return (origin, origin.Offset(new Vector2(4f, 0f)));
    }
}
