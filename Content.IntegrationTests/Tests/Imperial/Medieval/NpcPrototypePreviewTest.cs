using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class NpcPrototypePreviewTest
{
    [Test]
    public async Task LegionSkeletonPreviewCopiesDamageShares()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var entities = client.EntMan;
            var first = entities.SpawnEntity("MedievalMobSkeletLegionBase", MapCoordinates.Nullspace);
            var second = entities.SpawnEntity("MedievalMobSkeletLegionBase", MapCoordinates.Nullspace);

            var firstAttack = entities.GetComponent<NpcMeleeAttackComponent>(first);
            var secondAttack = entities.GetComponent<NpcMeleeAttackComponent>(second);
            Assert.That(firstAttack.SpecialDamageShares["Radiation"], Is.EqualTo(0.1f));
            Assert.That(secondAttack.SpecialDamageShares["Radiation"], Is.EqualTo(0.1f));
            Assert.That(firstAttack.SpecialDamageShares, Is.Not.SameAs(secondAttack.SpecialDamageShares));

            entities.DeleteEntity(first);
            entities.DeleteEntity(second);
        });
        await pair.Server.WaitAssertion(() =>
        {
            var server = pair.Server;
            var maps = server.System<SharedMapSystem>();
            var map = maps.CreateMap(out var mapId);
            var skeleton = server.EntMan.SpawnEntity("MedievalMobSkeletLegionBase", new EntityCoordinates(map, 0, 0));
            var damage = server.EntMan.GetComponent<MeleeWeaponComponent>(skeleton).Damage;
            Assert.That(damage.GetTotal().Float(), Is.EqualTo(33.6f));
            Assert.That(damage.DamageDict["Radiation"].Float(), Is.EqualTo(3.36f));
            Assert.That(server.EntMan.GetComponent<PoiseDamageComponent>(skeleton).PoiseDamage, Is.EqualTo(17));
            maps.DeleteMap(mapId);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public void FloatSharesKeepMidpointDamageAndPoiseRounding()
    {
        var profile = new NpcDamageProfilePrototype { Blunt = 1f, PoiseShare = 0.35f };
        var attack = new NpcMeleeAttackComponent
        {
            SpecialDamageShares = { ["Radiation"] = 0.2f },
            ArmorPiercingDamageShares = { ["Piercing"] = 0.8f },
        };

        Assert.That(NpcMeleeBudget.TryCalculate(5d, profile, attack, out var result), Is.True);
        Assert.That(result.PoiseDamage, Is.EqualTo(4));
        Assert.That(result.Damage.DamageDict["Radiation"].Float(), Is.EqualTo(0.65f));
        Assert.That(result.ArmorPiercingDamage!.DamageDict["Piercing"].Float(), Is.EqualTo(2.6f));

        profile.PoiseShare = 0.15f;
        Assert.That(NpcMeleeBudget.TryCalculate(7.5d, profile, new NpcMeleeAttackComponent(), out var heavy), Is.True);
        Assert.That(heavy.Damage.GetTotal().Float(), Is.EqualTo(6.38f));
    }
}
