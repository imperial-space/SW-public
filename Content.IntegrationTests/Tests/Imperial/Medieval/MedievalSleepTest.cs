using Content.IntegrationTests.Fixtures;
using Content.Shared.Bed.Components;
using Content.Shared.Bed.Sleep;
using Content.Shared.Buckle;
using Content.Shared.Imperial.Medieval;
using Content.Shared.Imperial.Medieval.NeedSleep;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class MedievalSleepTest : GameTest
{
    [Test]
    public async Task ArmorBlocksSleepUntilExhaustionButDoesNotBlockTheBed()
    {
        var server = Pair.Server;
        var map = await Pair.CreateTestMap();
        var entities = server.EntMan;
        EntityUid human = default;
        EntityUid helmet = default;
        EntityUid bed = default;
        await server.WaitPost(() =>
        {
            human = entities.SpawnEntity("MobHuman", map.GridCoords);
            helmet = entities.SpawnEntity("ClothingHeadHelmetEVA", map.GridCoords);
            bed = entities.SpawnEntity("MedievalBedT2", map.GridCoords);
        });
        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var need = entities.GetComponent<NeedSleepComponent>(human);
            var sleeping = server.System<SleepingSystem>();
            Assert.That(server.System<InventorySystem>().TryEquip(human, helmet, "head"), Is.True);
            Assert.That(server.System<SharedBuckleSystem>().TryBuckle(human, human, bed), Is.True);
            Assert.That(entities.HasComponent<HealOnBuckleHealingComponent>(bed), Is.True);
            Assert.That(entities.GetComponent<HealOnBuckleComponent>(bed).SleepAction, Is.Not.Null);

            need.SleepLevel = need.MaxSleepLevel * 0.85f;
            Assert.That(sleeping.TrySleeping(human), Is.False);
            need.SleepLevel = need.MaxSleepLevel;
            Assert.That(sleeping.TrySleeping(human), Is.True);

            sleeping.TryWaking(human);
            need.SleepLevel = 0;
            entities.EnsureComponent<AllowArmorSleepComponent>(helmet);
            Assert.That(sleeping.TrySleeping(human), Is.True);
        });
    }
}
