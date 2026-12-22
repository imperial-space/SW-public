using Content.Shared.CombatMode;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.CombatSkills;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class CombatSkillManaEffectTest
{
    [Test]
    public async Task DaggerEffectsFollowProviderSequenceAndTimer()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.ResolveDependency<IEntityManager>();
        var skills = server.System<CombatSkillSequenceSystem>();
        var mana = server.System<ManaSystem>();
        EntityUid user = default;
        EntityUid dagger = default;
        var ticks = 0;
        var baseline = 0f;

        await server.WaitAssertion(() =>
        {
            ticks = (int) Math.Ceiling(1 / server.ResolveDependency<IGameTiming>().TickPeriod.TotalSeconds);
            user = entities.SpawnEntity("MobHuman", map.GridCoords);
            dagger = entities.SpawnEntity("MedievalCombatSkillTestDagger", map.GridCoords);
            server.System<SharedCombatModeSystem>().SetInCombatMode(user, true);
            baseline = entities.GetComponent<ManaStatsComponent>(user).EffectiveRegen;
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, dagger, animate: false), Is.True);
        });

        await pair.RunTicksSync(ticks + 4);
        await server.WaitAssertion(() =>
        {
            var action = entities.GetComponent<CombatSkillUserComponent>(user).SecondaryAction!.Value;
            var stats = entities.GetComponent<ManaStatsComponent>(user);
            Assert.That(stats.EffectiveRegen, Is.EqualTo(baseline * 1.2f).Within(0.001f));

            bool Activate()
            {
                var use = new CombatSkillUseEvent(user, action, "ActionCombatSkillTest2", 2, null);
                return skills.TryPrepare(use, out var activation) && skills.TryActivate(activation, use);
            }

            var balance = entities.GetComponent<ManaComponent>(user);
            var config = entities.GetComponent<CombatSkillSequenceComponent>(action);
            config.ManaCosts = [balance.Mana];
            Assert.That(Activate(), Is.False);
            Assert.That(balance.IsManaCritical, Is.False);
            config.ManaCosts = [];
            Assert.That(Activate(), Is.True);
            Assert.That(stats.SelfManaConsumption, Is.EqualTo(4f));
            Assert.That(stats.EffectiveRegen, Is.EqualTo(baseline * 0.6f).Within(0.001f));
            Assert.That(Activate(), Is.True);
            Assert.That(stats.SelfManaConsumption, Is.Zero);
            Assert.That(stats.EffectiveRegen, Is.EqualTo(baseline * 0.6f).Within(0.001f));
        });

        await pair.RunTicksSync(ticks * 3 + 3);
        await server.WaitAssertion(() =>
        {
            var action = entities.GetComponent<CombatSkillUserComponent>(user).SecondaryAction!.Value;
            var stats = entities.GetComponent<ManaStatsComponent>(user);
            Assert.That(stats.EffectiveRegen, Is.EqualTo(baseline * 1.2f).Within(0.001f));
            var use = new CombatSkillUseEvent(user, action, "ActionCombatSkillTest2", 2, null);
            Assert.That(skills.TryPrepare(use, out var activation), Is.True);
            Assert.That(skills.TryActivate(activation, use), Is.True);
            Assert.That(mana.TryChangeMana(user, 0f), Is.True);
            Assert.That(entities.GetComponent<CombatSkillSequenceStateComponent>(action).Active, Is.False);
            entities.DeleteEntity(dagger);
        });
        await pair.RunTicksSync(3);
        await server.WaitAssertion(() =>
        {
            var stats = entities.GetComponent<ManaStatsComponent>(user);
            Assert.That(stats.SelfManaConsumption, Is.Zero);
            Assert.That(stats.EffectiveRegen, Is.EqualTo(baseline).Within(0.001f));
        });
        await pair.CleanReturnAsync();
    }
}
