using Content.Shared.Actions.Components;
using Content.Shared.Imperial.Medieval.Magic;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class SpellPaymentTest
{
    [Test]
    public async Task DelayedFireballConsumesReservedMana()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.ResolveDependency<IEntityManager>();
        EntityUid user = default, action = default;
        var ticks = 0;
        await server.WaitAssertion(() =>
        {
            user = entities.SpawnEntity("MobHuman", map.GridCoords);
            action = entities.SpawnEntity("MedievalActionFireballBeginner", map.GridCoords);
            var cast = (MedievalProjectileSpellEvent) entities.GetComponent<WorldTargetActionComponent>(action).Event!;
            cast.Performer = user;
            cast.Action = (action, entities.GetComponent<ActionComponent>(action));
            cast.Target = map.GridCoords.Offset(new System.Numerics.Vector2(5, 0));
            entities.EventBus.RaiseLocalEvent(action, cast, broadcast: true);
            Assert.That(cast.Handled, Is.True);
            Assert.That(entities.GetComponent<ManaReservationComponent>(user).CastedSpells.ContainsKey(action), Is.True);
            ticks = (int) Math.Ceiling(2.5 / server.ResolveDependency<IGameTiming>().TickPeriod.TotalSeconds) + 3;
        });
        await pair.RunTicksSync(ticks);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<ManaReservationComponent>(user).CastedSpells, Is.Empty);
            Assert.That(entities.GetComponent<ManaComponent>(user).Mana, Is.LessThan(40f));
        });
        await pair.CleanReturnAsync();
    }
}
