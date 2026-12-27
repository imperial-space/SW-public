using System.Linq;
using System.Numerics;
using Content.Shared.Interaction;
using Content.Server.Imperial.Medieval.Factions;
using Content.Server.Imperial.Medieval.GameTicking.Rules;
using Content.Shared.CCVar;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Stacks;
using Content.Shared.Interaction.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class FrontierCampaignTest : RobustIntegrationTest
{
    [Test]
    public async Task SupplyOrderTakesExactQuantitiesAndKeepsSeparateRoundState()
    {
        var server = StartCampaignServer();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var map = server.System<SharedMapSystem>().CreateMap(out _);
            var position = new EntityCoordinates(map, 0, 0);
            var data = entities.EnsureComponent<FactionDataContainerComponent>(map);
            var prototype = server.ResolveDependency<IPrototypeManager>().Index<FactionGoalPrototype>("MinerCampaignFoundryCharge");
            var stage = new FactionGoalData(prototype, entities) { Active = true };
            data.Goals["Miner"] = new() { stage };
            var goal = (FactionFieldGoal) stage.Completer;
            var order = entities.SpawnEntity("MedievalFactionSupplyOrder", position);
            entities.GetComponent<FactionFieldKitComponent>(order).Goal = goal;
            goal.Kit = order;
            var miner = entities.SpawnEntity("MobHuman", position);
            var member = entities.EnsureComponent<MedievalFactionMemberComponent>(miner);
            member.Faction = "Merc";
            void Submit(EntityUid item) =>
                entities.EventBus.RaiseLocalEvent(order, new InteractUsingEvent(miner, item, order, position));

            var coal = entities.SpawnEntity("MedievalCoal10", position);
            var iron = entities.SpawnEntity("MedievalIronIngot10", position);
            var stone = entities.SpawnEntity("MedievalStone", position);
            Submit(coal);
            Assert.That(goal.SamplesSubmitted, Is.Zero);
            member.Faction = "Miner";
            Submit(stone);
            Assert.That(entities.IsQueuedForDeletion(stone), Is.False);
            Assert.That(goal.SamplesSubmitted, Is.Zero);
            Submit(entities.SpawnEntity("MedievalCoal", position));
            Assert.That(stage.Progress, Is.EqualTo(1f / 6f));
            Submit(coal);
            Submit(coal);
            Assert.That(entities.GetComponent<StackComponent>(coal).Count, Is.EqualTo(7));
            Assert.That(stage.Completed, Is.False);
            Submit(iron);
            Assert.That(entities.GetComponent<StackComponent>(iron).Count, Is.EqualTo(8));
            Assert.That(stage.Completed, Is.True);
            Assert.That(entities.IsQueuedForDeletion(order), Is.True);
            var next = (FactionFieldGoal) prototype.Completer.CreateInstance();
            Assert.That(next.Materials["MedievalCoal"], Is.EqualTo(4));
            Assert.That(next.Materials["MedievalIronIngot"], Is.EqualTo(2));
        });
    }

    [Test]
    public async Task PatrolChecksAllPointsIncludingOrigin()
    {
        var server = StartCampaignServer();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var map = server.System<SharedMapSystem>().CreateMap(out _);
            var position = new EntityCoordinates(map, 0, 0);
            var data = entities.EnsureComponent<FactionDataContainerComponent>(map);
            var prototype = server.ResolveDependency<IPrototypeManager>().Index<FactionGoalPrototype>("MercCampaignRunnersBeacons");
            var stage = new FactionGoalData(prototype, entities) { Active = true };
            data.Goals["Merc"] = new() { stage };
            var goal = (FactionFieldGoal) stage.Completer;
            var user = entities.SpawnEntity("MobHuman", position);
            entities.EnsureComponent<MedievalFactionMemberComponent>(user).Faction = "Merc";
            var kit = entities.SpawnEntity("MedievalFactionReconKit", position);
            entities.GetComponent<FactionFieldKitComponent>(kit).Goal = goal;
            goal.Kit = kit;
            var transform = entities.System<SharedTransformSystem>();
            goal.Origin = transform.GetMapCoordinates(user);
            Assert.That(entities.System<SharedHandsSystem>().TryPickupAnyHand(user, kit), Is.True);

            void Mark(int x, int y)
            {
                transform.SetLocalPosition(user, new Vector2(x, y));
                entities.EventBus.RaiseLocalEvent(kit, new UseInHandEvent(user));
            }

            Mark(29, 0);
            Assert.That(goal.PatrolPoints, Is.Empty);
            Mark(30, 0);
            Mark(30, 30);
            Mark(31, 0);
            Assert.That(stage.Progress, Is.EqualTo(2f / 3f));
            Mark(0, 30);
            Assert.That(stage.Completed, Is.True);
        });
    }

    [Test]
    public async Task CultRitesOnlyCountForTheCorrectFactionAndActiveStage()
    {
        var server = StartCampaignServer();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var map = server.System<SharedMapSystem>().CreateMap(out _);
            var data = entities.EnsureComponent<FactionDataContainerComponent>(map);
            var actor = entities.SpawnEntity("MobHuman", new EntityCoordinates(map, 0, 0));
            var member = entities.EnsureComponent<MedievalFactionMemberComponent>(actor);
            var system = server.System<FactionGoalsRuleSystem>();
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            foreach (var (id, action) in new[]
            {
                ("CultCampaignOracleReading", "CultBarrierReading"),
                ("CultCampaignOracleCrystal", "CultCrystalConversion"),
                ("CultCampaignChaliceHealing", "CultHealingRite"),
                ("CultCampaignFeastMeal", "CultFeast"),
            })
            {
                member.Faction = "Cult";
                system.RecordAction(actor, action);
                var stage = new FactionGoalData(prototypes.Index<FactionGoalPrototype>(id), entities) { Active = true };
                stage.Completer.Activate(entities);
                data.Goals["Cult"] = new() { stage };
                system.RecordAction(actor, "CultBarrierRitual");
                member.Faction = "Merc";
                system.RecordAction(actor, action);
                Assert.That(stage.Completed, Is.False, id);
                member.Faction = "Cult";
                system.RecordAction(actor, action);
                Assert.That(stage.Completed, Is.True, id);
            }
        });
    }

    private ServerIntegrationInstance StartCampaignServer()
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
