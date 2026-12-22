using Content.Shared.CombatMode;
using Content.Shared.Imperial.Medieval.CombatSkills;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Content.Shared.Imperial.Medieval.Poise;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class ManaLifecycleIntegrationTest
{
    [TestCase(0)]
    [TestCase(5)]
    public async Task SkillPaymentsRespectReservationsAndCriticalMana(int poiseCost)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.ResolveDependency<IEntityManager>();
        var manaSystem = server.System<ManaSystem>();
        var skills = server.System<CombatSkillResourceSystem>();

        await server.WaitAssertion(() =>
        {
            var caster = entities.CreateEntityUninitialized(null, map.GridCoords);
            var mana = entities.AddComponent<ManaComponent>(caster);
            var poise = entities.AddComponent<PoiseComponent>(caster);
            entities.AddComponent<CombatModeComponent>(caster);
            entities.InitializeAndStartEntity(caster, map.MapId);
            server.System<SharedCombatModeSystem>().SetInCombatMode(caster, true);
            var spell = entities.SpawnEntity(null, map.GridCoords);
            var source = new ManaSource(spell, "bonus");
            Assert.That(manaSystem.SetEquipmentModifier(caster, source, 1f, 1.5f), Is.True);
            Assert.That(manaSystem.TryChargeMana(caster, 50f), Is.True);
            Assert.That(manaSystem.TryReserveMana(caster, spell, 25f), Is.True);

            Assert.That(skills.TryPay(caster, new(0f, poiseCost, 126f)), Is.False);
            Assert.That(mana.Mana, Is.EqualTo(150f));
            Assert.That(poise.PoiseDamage, Is.Zero);
            Assert.That(skills.TryPay(caster, new(0f, poiseCost, 125f)), Is.True);
            Assert.That(mana.Mana, Is.EqualTo(25f));
            Assert.That(manaSystem.ReleaseReservedMana(caster, spell), Is.True);
            Assert.That(skills.TryPay(caster, new(0f, poiseCost, 25f)), Is.True);
            Assert.That(mana.IsManaCritical, Is.True);
            Assert.That(manaSystem.TryChargeMana(caster, 29f), Is.True);
            Assert.That(skills.TryPay(caster, new(0f, poiseCost, 1f)), Is.False);
            Assert.That(poise.PoiseDamage, Is.EqualTo(2 * poiseCost));
            Assert.That(manaSystem.TryChargeMana(caster, 1f), Is.True);
            Assert.That(skills.TryPay(caster, new(0f, poiseCost, 1f)), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ModifiersAreReversibleAndCapacityDoesNotGrantFreeMana()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.ResolveDependency<IEntityManager>();
        var manaSystem = server.System<ManaSystem>();

        await server.WaitAssertion(() =>
        {
            var caster = entities.CreateEntityUninitialized(null, map.GridCoords);
            entities.AddComponent<ManaComponent>(caster);
            entities.InitializeAndStartEntity(caster, map.MapId);

            var mana = entities.GetComponent<ManaComponent>(caster);
            var stats = entities.GetComponent<ManaStatsComponent>(caster);
            var item = entities.SpawnEntity(null, map.GridCoords);
            var source = new ManaSource(item, "test-equipment");

            Assert.That(mana.Mana, Is.EqualTo(100f));
            Assert.That(stats.MaxMana, Is.EqualTo(100f));
            Assert.That(stats.EffectiveRegen, Is.EqualTo(2.5f));

            Assert.That(manaSystem.SetEquipmentModifier(caster, source, 0.7f, 0.7f), Is.True);
            Assert.That(stats.MaxMana, Is.EqualTo(70f).Within(0.001f));
            Assert.That(mana.Mana, Is.EqualTo(70f).Within(0.001f));
            Assert.That(stats.EffectiveRegen, Is.EqualTo(1.75f).Within(0.001f));

            // A repeated registration replaces the same source, not a new modifier.
            Assert.That(manaSystem.SetEquipmentModifier(caster, source, 0.7f, 0.7f), Is.True);
            Assert.That(stats.MaxMana, Is.EqualTo(70f).Within(0.001f));

            entities.DeleteEntity(item);
            Assert.That(stats.MaxMana, Is.EqualTo(100f));
            Assert.That(stats.EffectiveRegen, Is.EqualTo(2.5f));
            Assert.That(mana.Mana, Is.EqualTo(70f).Within(0.001f));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ReservationsAreProtectedAndCriticalRequiresTwentyPercentRecovery()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.ResolveDependency<IEntityManager>();
        var manaSystem = server.System<ManaSystem>();

        await server.WaitAssertion(() =>
        {
            var caster = entities.CreateEntityUninitialized(null, map.GridCoords);
            entities.AddComponent<ManaComponent>(caster);
            entities.InitializeAndStartEntity(caster, map.MapId);
            var spell = entities.SpawnEntity(null, map.GridCoords);
            var mana = entities.GetComponent<ManaComponent>(caster);
            var reservations = entities.GetComponent<ManaReservationComponent>(caster);

            Assert.That(manaSystem.TryReserveMana(caster, spell, 25f), Is.True);
            Assert.That(ManaSystem.Reserved(reservations), Is.EqualTo(25f));
            Assert.That(manaSystem.TryChargeMana(caster, -100f), Is.True);
            Assert.That(mana.Mana, Is.EqualTo(25f));
            Assert.That(mana.IsManaCritical, Is.False);

            Assert.That(manaSystem.CommitReservedMana(caster, spell, out var cost), Is.True);
            Assert.That(cost, Is.EqualTo(25f));
            Assert.That(mana.Mana, Is.Zero);
            Assert.That(mana.IsManaCritical, Is.True);
            Assert.That(manaSystem.TryReserveMana(caster, spell, 0f), Is.False);

            Assert.That(manaSystem.TryChargeMana(caster, 19f), Is.True);
            Assert.That(mana.IsManaCritical, Is.True);
            Assert.That(manaSystem.TryChargeMana(caster, 1f), Is.True);
            Assert.That(mana.IsManaCritical, Is.False);

            Assert.That(manaSystem.TryReserveMana(caster, spell, 10f), Is.True);
            Assert.That(manaSystem.ReleaseReservedMana(caster, spell), Is.True);
            Assert.That(ManaSystem.Reserved(reservations), Is.Zero);
            Assert.That(mana.Mana, Is.EqualTo(20f));

            // A deleted spell must not leave an unspendable reservation behind.
            Assert.That(manaSystem.TryReserveMana(caster, spell, 5f), Is.True);
            entities.DeleteEntity(spell);
            Assert.That(ManaSystem.Reserved(reservations), Is.Zero);
            Assert.That(manaSystem.TrySpendMana(caster, 21f), Is.False);
            Assert.That(mana.Mana, Is.EqualTo(20f));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CriticalRemovesOnlySelfMaintainedSources()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.ResolveDependency<IEntityManager>();
        var manaSystem = server.System<ManaSystem>();

        await server.WaitAssertion(() =>
        {
            var caster = entities.CreateEntityUninitialized(null, map.GridCoords);
            entities.AddComponent<ManaComponent>(caster);
            entities.InitializeAndStartEntity(caster, map.MapId);
            var maintained = entities.SpawnEntity(null, map.GridCoords);
            var hostile = entities.SpawnEntity(null, map.GridCoords);
            var stats = entities.GetComponent<ManaStatsComponent>(caster);
            var mana = entities.GetComponent<ManaComponent>(caster);

            Assert.That(manaSystem.SetManaConsumption(caster, new ManaSource(maintained, "shield"), 3f, true), Is.True);
            Assert.That(manaSystem.SetManaConsumption(caster, new ManaSource(hostile, "curse"), 5f, false), Is.True);
            Assert.That(stats.SelfManaConsumption, Is.EqualTo(3f));
            Assert.That(stats.ExternalManaConsumption, Is.EqualTo(5f));

            Assert.That(manaSystem.TryChargeMana(caster, -100f), Is.True);
            Assert.That(mana.IsManaCritical, Is.True);
            Assert.That(stats.SelfManaConsumption, Is.Zero);
            Assert.That(stats.ExternalManaConsumption, Is.EqualTo(5f));

            entities.DeleteEntity(hostile);
            Assert.That(stats.ExternalManaConsumption, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task UnaffordableCombinedUpkeepStopsAllMaintainedEffects()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.ResolveDependency<IEntityManager>();
        var timing = server.ResolveDependency<IGameTiming>();
        var manaSystem = server.System<ManaSystem>();
        EntityUid caster = default;
        var ticks = 0;

        await server.WaitAssertion(() =>
        {
            caster = entities.CreateEntityUninitialized(null, map.GridCoords);
            entities.AddComponent<ManaComponent>(caster);
            entities.InitializeAndStartEntity(caster, map.MapId);
            var spell = entities.SpawnEntity(null, map.GridCoords);
            var first = entities.SpawnEntity(null, map.GridCoords);
            var second = entities.SpawnEntity(null, map.GridCoords);
            var hostile = entities.SpawnEntity(null, map.GridCoords);

            Assert.That(manaSystem.TryChangeMana(caster, 25f), Is.True);
            Assert.That(manaSystem.TryReserveMana(caster, spell, 20f), Is.True);
            Assert.That(manaSystem.SetManaConsumption(caster, new ManaSource(first, "shield"), 3f, true), Is.True);
            Assert.That(manaSystem.SetManaConsumption(caster, new ManaSource(second, "summon"), 3f, true), Is.True);
            Assert.That(manaSystem.SetManaConsumption(caster, new ManaSource(hostile, "curse"), 3f, false), Is.True);

            var mana = entities.GetComponent<ManaComponent>(caster);
            ticks = (int) Math.Ceiling((mana.EndTime - timing.CurTime).TotalSeconds / timing.TickPeriod.TotalSeconds) + 2;
        });

        await pair.RunTicksSync(ticks);

        await server.WaitAssertion(() =>
        {
            var mana = entities.GetComponent<ManaComponent>(caster);
            var stats = entities.GetComponent<ManaStatsComponent>(caster);
            var reservations = entities.GetComponent<ManaReservationComponent>(caster);
            Assert.That(stats.SelfManaConsumption, Is.Zero);
            Assert.That(stats.ExternalManaConsumption, Is.EqualTo(3f));
            Assert.That(ManaSystem.Reserved(reservations), Is.EqualTo(20f));
            Assert.That(mana.Mana, Is.EqualTo(24.5f).Within(0.001f));
            Assert.That(mana.IsManaCritical, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ManaSuppressionPreservesSourcesAndRestartsSchedule()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.ResolveDependency<IEntityManager>();
        var timing = server.ResolveDependency<IGameTiming>();
        var manaSystem = server.System<ManaSystem>();
        EntityUid caster = default;

        await server.WaitAssertion(() =>
        {
            caster = entities.CreateEntityUninitialized(null, map.GridCoords);
            entities.AddComponent<ManaComponent>(caster);
            entities.InitializeAndStartEntity(caster, map.MapId);
            Assert.That(manaSystem.SetRaceManaModifiers(caster, 1.2f, 1.3f), Is.True);
            Assert.That(manaSystem.SetManaSuppressed(caster, true), Is.True);
            Assert.That(entities.GetComponent<ManaStatsComponent>(caster).MaxMana, Is.Zero);
            Assert.That(entities.GetComponent<ManaComponent>(caster).EndTime, Is.EqualTo(TimeSpan.Zero));
        });

        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(manaSystem.SetManaSuppressed(caster, false), Is.True);
            var mana = entities.GetComponent<ManaComponent>(caster);
            var stats = entities.GetComponent<ManaStatsComponent>(caster);
            Assert.That(stats.MaxMana, Is.EqualTo(130f).Within(0.001f));
            Assert.That(stats.EffectiveRegen, Is.EqualTo(3f).Within(0.001f));
            Assert.That(mana.Mana, Is.Zero);
            Assert.That(mana.EndTime, Is.EqualTo(timing.CurTime + TimeSpan.FromSeconds(1)));
        });
        await pair.CleanReturnAsync();
    }

}
