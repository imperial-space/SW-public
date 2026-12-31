using Content.IntegrationTests.Fixtures;
using Content.Shared.Damage.Systems;
using Content.Shared.Imperial.Medieval.Magic;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class MedievalManaTest : GameTest
{
    [Test]
    public async Task CastingWithoutManaRequiresOptIn()
    {
        var server = Pair.Server;
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var caster = entities.SpawnEntity("MobHuman", map.GridCoords);
            var spell = entities.SpawnEntity("MedievalActionTentaclesBeginner", map.GridCoords);
            var mana = entities.GetComponent<ManaComponent>(caster);
            var damage = server.System<DamageableSystem>();
            server.System<ManaSystem>().TryChangeMana(caster, 0, mana);
            var initial = damage.GetTotalDamage(caster);

            var blocked = new MedievalBeforeCastSpellEvent(caster, map.GridCoords);
            entities.EventBus.RaiseLocalEvent(spell, ref blocked);
            Assert.That(blocked.Cancelled, Is.True);
            Assert.That(blocked.HasResourceReservation, Is.False);
            Assert.That(mana.CastedSpells.ContainsKey(spell), Is.False);
            Assert.That(damage.GetTotalDamage(caster), Is.EqualTo(initial));
        });
    }
}
