using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.Additions;
using Content.Shared.Imperial.Medieval.Magic;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class MedievalManaTest
{
    [Test]
    public async Task CastingWithoutManaRequiresOptInAndAppliesBurnOnce()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var caster = entities.SpawnEntity("MobHuman", map.GridCoords);
            var spell = entities.SpawnEntity("MedievalActionTentaclesBeginner", map.GridCoords);
            var mana = entities.GetComponent<ManaComponent>(caster);
            entities.GetComponent<ShieldOnStartupComponent>(caster).Spawned -= TimeSpan.FromSeconds(46);
            var damage = entities.GetComponent<DamageableComponent>(caster);
            server.System<ManaSystem>().TryChangeMana(caster, 0, mana);
            var initial = damage.TotalDamage;

            var blocked = new MedievalBeforeCastSpellEvent(caster, map.GridCoords);
            entities.EventBus.RaiseLocalEvent(spell, ref blocked);
            Assert.That(blocked.Cancelled, Is.True);
            Assert.That(blocked.HasResourceReservation, Is.False);
            Assert.That(mana.CastedSpells.ContainsKey(spell), Is.False);
            Assert.That(damage.TotalDamage, Is.EqualTo(initial));

            // Exercise the burn path separately for spells that explicitly allow casting without mana.
            entities.GetComponent<ManaDrainSpellComponent>(spell).CanUseWithoutMana = true;
            var before = new MedievalBeforeCastSpellEvent(caster, map.GridCoords);
            entities.EventBus.RaiseLocalEvent(spell, ref before);
            Assert.That(before.Cancelled, Is.False);
            Assert.That(before.HasResourceReservation, Is.True);

            var after = new MedievalAfterCastSpellEvent { Performer = caster, Action = spell, ShowManaPopup = false };
            entities.EventBus.RaiseLocalEvent(spell, after);
            Assert.That(damage.TotalDamage - initial, Is.EqualTo(FixedPoint2.New(18)));
            Assert.That(mana.Mana, Is.Zero);

            entities.EventBus.RaiseLocalEvent(spell, after);
            Assert.That(damage.TotalDamage - initial, Is.EqualTo(FixedPoint2.New(18)));
        });

        await pair.CleanReturnAsync();
    }
}
