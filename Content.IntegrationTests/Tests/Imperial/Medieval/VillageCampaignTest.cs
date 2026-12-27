using System.Linq;
using Content.Server.Imperial.Medieval.Factions;
using Content.Server.Imperial.Medieval.Farmer;
using Content.Server.Imperial.Medieval.GameTicking.Rules;
using Content.Shared.CCVar;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class VillageCampaignTest : RobustIntegrationTest
{
    [Test]
    public async Task CampaignsHaveEightStagesAndTwoEncounters()
    {
        var server = StartVillageServer();
        await server.WaitAssertion(() =>
        {
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var rule = prototypes.Index<EntityPrototype>("MedievalFactionGoalsRule");
            Assert.That(rule.TryGetComponent<FactionGoalsRuleComponent>(out var goals, server.ResolveDependency<IComponentFactory>()), Is.True);
            Assert.That(goals!.LeaderChoiceFactions.Contains("Village"), Is.True);
            Assert.That(goals.Goals["Village"], Has.Count.EqualTo(5));

            foreach (var id in goals.Goals["Village"])
            {
                var pack = prototypes.Index(id);
                Assert.That(pack.Icon, Is.Not.Null);
                Assert.That(pack.Goals, Has.Count.EqualTo(8));
                Assert.That(pack.Goals.Distinct().Count(), Is.EqualTo(8));
                Assert.That(pack.Rewards.Count, Is.GreaterThanOrEqualTo(2));
                Assert.That(pack.Bonuses, Has.Count.EqualTo(3));

                var encounters = pack.Goals.Select(goal => prototypes.Index(goal).Completer)
                    .OfType<FactionFieldGoal>()
                    .Where(field => field.Task is FactionFieldTask.Hunt or FactionFieldTask.Defense)
                    .ToArray();
                Assert.That(encounters.Select(field => field.Task), Is.EqualTo(new[] { FactionFieldTask.Hunt, FactionFieldTask.Defense }));
                Assert.That(encounters.All(field => field.Faction == "Village" && field.Enemies.Count >= 2), Is.True);
            }
        });
    }

    [Test]
    public async Task HarvestAndGranaryOnlyCountEligibleContributions()
    {
        var server = StartVillageServer();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var map = server.System<SharedMapSystem>().CreateMap(out _);
            var position = new EntityCoordinates(map, 0, 0);
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var data = entities.EnsureComponent<FactionDataContainerComponent>(map);
            var villager = entities.SpawnEntity("MobHuman", position);
            entities.EnsureComponent<MedievalFactionMemberComponent>(villager).Faction = "Village";
            var outsider = entities.SpawnEntity("MobHuman", position);
            entities.EnsureComponent<MedievalFactionMemberComponent>(outsider).Faction = "Legion";
            var vegetable = entities.SpawnEntity("MedievalFoodBeet", position);

            var harvest = new FactionGoalData(prototypes.Index<FactionGoalPrototype>("VillageCampaignHarvestCrops"), entities)
            {
                Active = true,
            };
            var granary = new FactionGoalData(prototypes.Index<FactionGoalPrototype>("VillageCampaignFillGranary"), entities);
            data.Goals["Village"] = new() { harvest, granary };
            var picked = new UserAfterHarvestEvent(vegetable);
            entities.EventBus.RaiseLocalEvent(villager, ref picked);
            harvest.Completer.Activate(entities);

            entities.EventBus.RaiseLocalEvent(outsider, ref picked);
            Assert.That(harvest.Completer.GetCompletion(entities), Is.Zero);
            for (var i = 0; i < 8; i++)
                entities.EventBus.RaiseLocalEvent(villager, ref picked);
            Assert.That(harvest.Completed, Is.True);
            Assert.That(granary.Active, Is.True);

            var goal = (FactionFieldGoal) granary.Completer;
            var ledger = entities.SpawnEntity(goal.KitPrototype, position);
            entities.GetComponent<FactionFieldKitComponent>(ledger).Goal = goal;
            goal.Kit = ledger;

            bool Submit(EntityUid user, EntityUid item)
            {
                var interaction = new InteractUsingEvent(user, item, ledger, position);
                entities.EventBus.RaiseLocalEvent(ledger, interaction);
                return interaction.Handled;
            }

            var loaf = entities.SpawnEntity("MedievalFoodBreadRye", position);
            Assert.That(Submit(villager, vegetable), Is.False);
            Assert.That(Submit(outsider, loaf), Is.False);
            Assert.That(Submit(villager, loaf), Is.True);
            Assert.That(Submit(villager, loaf), Is.False);
            Assert.That(granary.Progress, Is.EqualTo(0.25f));

            for (var i = 0; i < 3; i++)
                Assert.That(Submit(villager, entities.SpawnEntity("MedievalFoodBreadTinLoaf", position)), Is.True);

            Assert.That(granary.Completed, Is.True);
            Assert.That(entities.IsQueuedForDeletion(ledger), Is.True);
        });
    }

    private ServerIntegrationInstance StartVillageServer()
    {
        var options = new ServerIntegrationOptions
        {
            Pool = false,
            ContentStart = true,
            LoadTestAssembly = false,
            Options = new() { LoadConfigAndUserData = false },
            ContentAssemblies = [typeof(Content.Server.Entry.EntryPoint).Assembly, typeof(Content.Shared.Entry.EntryPoint).Assembly],
        };

        foreach (var (key, value) in PoolManager.TestCvars)
            options.CVarOverrides[key] = value;
        options.CVarOverrides[CCVars.GameDummyTicker.Name] = "true";
        return StartServer(options);
    }
}
