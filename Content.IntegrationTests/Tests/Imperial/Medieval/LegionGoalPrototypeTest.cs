using Content.Shared.CCVar;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using System.Linq;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.Engineering;
using Content.Server.Imperial.Medieval.Factions;
using Content.Server.Imperial.Medieval.GameTicking.Rules;
using Content.Shared.Imperial.Medieval.Factions;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class LegionGoalPrototypeTest : RobustIntegrationTest
{
    [Test]
    public async Task FortificationOnlyCountsAfterConstructionFinishes()
    {
        var server = StartLegionServer();
        var map = await CreateLegionMap(server);
        var kit = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var maps = server.System<SharedMapSystem>();
            maps.SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(2, 0), map.Tile.Tile);
            var builder = entities.SpawnEntity("MobHuman", map.GridCoords);
            entities.EnsureComponent<MedievalFactionMemberComponent>(builder).Faction = "Legion";
            entities.EnsureComponent<FactionDataContainerComponent>(map.Grid.Owner);
            kit = entities.SpawnEntity("MedievalStoneWallCraft", map.GridCoords);
            entities.GetComponent<MedievalFortificationKitComponent>(kit).BuildTime = 0.15f;
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(builder, kit), Is.True);

            var position = new EntityCoordinates(map.Grid.Owner, 2.5f, 0.5f);
            var build = new AfterInteractEvent(builder, kit, null, position, canReach: true);
            entities.EventBus.RaiseLocalEvent(kit, build);
            Assert.That(build.Handled, Is.True);
            Assert.That(entities.GetComponent<FactionDataContainerComponent>(map.Grid.Owner).MobKills, Is.Empty);
        });

        await server.WaitRunTicks(16);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.EntityExists(kit), Is.False);
            var data = server.EntMan.GetComponent<FactionDataContainerComponent>(map.Grid.Owner);
            Assert.That(data.MobKills["Legion"]["LegionFortificationBuilt"], Is.EqualTo(1));
        });
    }

    [Test]
    public async Task LocalDeliveryWaitsAndClosesWhenPartnerReturns()
    {
        var server = StartLegionServer();
        var map = await CreateLegionMap(server);
        var session = await server.AddDummySession();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var legionary = entities.SpawnEntity("MobHuman", map.GridCoords);
            var legionMember = entities.EnsureComponent<MedievalFactionMemberComponent>(legionary);
            legionMember.Faction = "Legion";
            var data = entities.EnsureComponent<FactionDataContainerComponent>(map.Grid.Owner);
            var partner = entities.SpawnEntity("MobHuman", map.GridCoords);
            var partnerMember = entities.EnsureComponent<MedievalFactionMemberComponent>(partner);
            partnerMember.MemberID = 1000;
            partnerMember.Faction = "Village";
            data.CachedMembers["Village"] = new() { [1000] = new FactionMemberData { Faction = "Village" } };
            data.Relations["Legion"] = new() { ["Village"] = "Trading" };

            var stage = new FactionGoalData(prototypes.Index<FactionGoalPrototype>("LegionCampaignDelivery"), entities)
            {
                Active = true,
            };
            data.Goals["Legion"] = new() { stage };
            var goal = (FactionFieldGoal) stage.Completer;
            var parcel = entities.SpawnEntity("MedievalFactionDeliveryKit", map.GridCoords);
            entities.GetComponent<FactionFieldKitComponent>(parcel).Goal = goal;
            goal.Kit = parcel;
            goal.Origin = new MapCoordinates(30, 0, map.MapId);
            Assert.That(entities.System<SharedHandsSystem>().TryPickupAnyHand(legionary, parcel), Is.True);

            void UseParcel() => entities.EventBus.RaiseLocalEvent(parcel, new UseInHandEvent(legionary));

            UseParcel();
            Assert.That(stage.Completed, Is.False);
            var time = server.ResolveDependency<IGameTiming>();
            goal.PartnerMissingSince = time.CurTime - TimeSpan.FromMinutes(1);
            server.PlayerMan.SetAttachedEntity(session, partner);
            UseParcel();
            Assert.That(stage.Completed, Is.False);
            Assert.That(goal.PartnerMissingSince, Is.Null);

            server.PlayerMan.SetAttachedEntity(session, null);
            UseParcel();
            Assert.That(stage.Completed, Is.False);
            goal.PartnerMissingSince = time.CurTime - TimeSpan.FromMinutes(1);
            UseParcel();
            Assert.That(stage.Completed, Is.True);

            var pact = new FactionGoalData(prototypes.Index<FactionGoalPrototype>("LegionCampaignEmergencyPact"), entities)
            {
                Active = true,
            };
            data.Goals["Legion"] = new() { pact };
            var pactGoal = (FactionFieldGoal) pact.Completer;
            var orders = entities.SpawnEntity("MedievalLegionEmergencyOrders", map.GridCoords);
            entities.GetComponent<FactionFieldKitComponent>(orders).Goal = pactGoal;
            pactGoal.Kit = orders;
            pactGoal.PartnerMissingSince = time.CurTime - TimeSpan.FromMinutes(1);
            Assert.That(entities.System<SharedHandsSystem>().TryPickupAnyHand(legionary, orders), Is.True);
            entities.EventBus.RaiseLocalEvent(orders, new UseInHandEvent(legionary));
            Assert.That(pact.Completed, Is.False);
            legionMember.ActingHead = true;
            entities.EventBus.RaiseLocalEvent(orders, new UseInHandEvent(legionary));
            Assert.That(pact.Completed, Is.True);

            // An available partner can refuse negotiation. A distant detour opens after the deadline.
            server.PlayerMan.SetAttachedEntity(session, partner);
            var blocked = new FactionGoalData(prototypes.Index<FactionGoalPrototype>("LegionCampaignDelivery"), entities)
            {
                Active = true,
            };
            data.Goals["Legion"] = new() { blocked };
            goal = (FactionFieldGoal) blocked.Completer;
            parcel = entities.SpawnEntity("MedievalFactionDeliveryKit", map.GridCoords);
            entities.GetComponent<FactionFieldKitComponent>(parcel).Goal = goal;
            goal.Kit = parcel;
            goal.Origin = new MapCoordinates(70, 0, map.MapId);
            goal.DetourAvailableAt = time.CurTime + TimeSpan.FromMinutes(5);
            entities.System<SharedHandsSystem>().TryDrop(legionary, orders);
            Assert.That(entities.System<SharedHandsSystem>().TryPickupAnyHand(legionary, parcel), Is.True);
            UseParcel();
            Assert.That(blocked.Completed, Is.False);
            goal.DetourAvailableAt = time.CurTime;
            goal.Origin = new MapCoordinates(45, 0, map.MapId);
            UseParcel();
            Assert.That(blocked.Completed, Is.False);
            goal.Origin = new MapCoordinates(70, 0, map.MapId);
            UseParcel();
            Assert.That(blocked.Completed, Is.True);
        });
        await server.RemoveDummySession(session);
    }

    [Test]
    public async Task MerchantBeltAddsRebateOnlyWhenWornByLegionary()
    {
        var server = StartLegionServer();
        var map = await CreateLegionMap(server);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var human = entities.SpawnEntity("MobHuman", map.GridCoords);
            var member = entities.EnsureComponent<MedievalFactionMemberComponent>(human);
            member.Faction = "Legion";
            var data = entities.EnsureComponent<FactionDataContainerComponent>(map.Grid.Owner);
            var belt = entities.SpawnEntity("MedievalLegionMerchantBelt", map.GridCoords);
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var completed = new FactionGoalData(prototypes.Index<FactionGoalPrototype>("LegionCampaignTradeAmbush"), entities)
            {
                Completed = true,
                Bonus = new FactionGoalBonus { GuildPurchaseRebate = 0.04f },
            };
            data.Goals["Legion"] = new() { completed };
            data.Goals["Village"] = new() { completed };

            var factions = server.System<MedievalFactionsSystem>();
            Assert.That(factions.GetGuildPurchaseRebate(human, 1000), Is.EqualTo(40));
            Assert.That(server.System<InventorySystem>().TryEquip(human, belt, "belt", force: true), Is.True);
            Assert.That(factions.GetGuildPurchaseRebate(human, 1000), Is.EqualTo(90));
            member.Faction = "Village";
            Assert.That(factions.GetGuildPurchaseRebate(human, 1000), Is.EqualTo(40));
        });
    }

    [Test]
    public async Task StartingGoalRuleOffersLegionCampaignsBeforeAnyMemberJoins()
    {
        var server = StartLegionServer();
        var map = await CreateLegionMap(server);
        await server.WaitAssertion(() =>
        {
            var data = server.EntMan.EnsureComponent<FactionDataContainerComponent>(map.Grid.Owner);
            Assert.That(data.CachedMembers, Is.Empty);

            var ticker = server.System<GameTicker>();
            var rule = ticker.AddGameRule("MedievalFactionGoalsRule");
            Assert.That(data.GoalChoices, Is.Empty);

            Assert.That(ticker.StartGameRule(rule), Is.True);
            Assert.That(data.GoalChoices["Legion"], Has.Count.EqualTo(5));
            Assert.That(data.Goals, Is.Empty);
            Assert.That(data.GoalChoices, Has.Count.EqualTo(7));
            Assert.That(data.CampaignRoutes, Has.Count.EqualTo(30));
            foreach (var (id, index) in data.CampaignRoutes)
            {
                var pack = server.ResolveDependency<IPrototypeManager>().Index(id);
                Assert.That(index, Is.InRange(0, pack.Routes.Count - 1));
            }
            foreach (var faction in new[] { "Legion", "Village", "Collegium", "Miner", "Merc", "Cult" })
                Assert.That(data.GoalChoices[faction].Distinct().Count(), Is.EqualTo(5), faction);
            foreach (var offers in data.GoalChoices.Values)
                Assert.That(offers.Distinct().Count(), Is.GreaterThanOrEqualTo(2));
        });
    }

    [Test]
    public async Task ActiveCampaignsOfferDistinctBonusesOnComparableMilestones()
    {
        var server = StartLegionServer();
        await server.WaitAssertion(() =>
        {
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var rule = prototypes.Index<EntityPrototype>("MedievalFactionGoalsRule");
            Assert.That(rule.TryGetComponent<FactionGoalsRuleComponent>(out var config, server.EntMan.ComponentFactory), Is.True);
            foreach (var (faction, choices) in config!.Goals)
            {
                Assert.That(config.LeaderChoiceFactions, Does.Contain(faction));
                var profiles = new System.Collections.Generic.HashSet<string>();
                foreach (var packId in choices)
                {
                    var pack = prototypes.Index(packId);
                    Assert.That(pack.Name, Is.Not.Empty);
                    Assert.That(pack.Summary, Is.Not.Empty);
                    Assert.That(pack.Icon, Is.Not.Null);
                    Assert.That(pack.Goals.Count, Is.GreaterThanOrEqualTo(7));
                    Assert.That(pack.Goals.Distinct().Count(), Is.EqualTo(pack.Goals.Count));
                    var middle = (pack.Goals.Count - 1) / 2;
                    Assert.That(pack.Bonuses.Keys, Is.EquivalentTo(new[] { pack.Goals[1], pack.Goals[middle], pack.Goals[^1] }), pack.ID);
                    Assert.That(pack.Rewards.Count, Is.InRange(4, 5), pack.ID);
                    Assert.That(pack.Rewards.Keys.All(pack.Goals.Contains), Is.True);
                    Assert.That(pack.Rewards.ContainsKey(pack.Goals[1]) && pack.Rewards.ContainsKey(pack.Goals[^1]), Is.True);
                    foreach (var item in pack.Rewards.Values.SelectMany(items => items))
                        Assert.That(prototypes.TryIndex(item, out _), Is.True, item.Id);

                    var bonuses = pack.Bonuses.Values;
                    Assert.That(profiles.Add(string.Join(",", bonuses.Select(b => b.Description).OrderBy(key => key))), Is.True, pack.ID);
                    Assert.That(bonuses.Aggregate(1f, (v, b) => v * b.PhysicalDamageMultiplier), Is.GreaterThanOrEqualTo(0.95f));
                    Assert.That(bonuses.Aggregate(1f, (v, b) => v * b.ContractRewardMultiplier), Is.LessThanOrEqualTo(1.18f));
                    Assert.That(bonuses.Sum(b => b.GuildPurchaseRebate), Is.LessThanOrEqualTo(0.07f));
                    var encounters = 0;
                    foreach (var id in pack.Goals)
                    {
                        var stage = new FactionGoalData(prototypes.Index(id), server.EntMan);
                        Assert.That(stage.Desctiption, Is.Not.Empty);
                        if (stage.Completer is not FactionFieldGoal field)
                            continue;
                        Assert.That(field.Faction, Is.EqualTo(faction));
                        if (field.Task is not (FactionFieldTask.Hunt or FactionFieldTask.Defense))
                            continue;
                        encounters++;
                        Assert.That(field.Enemies.Count, Is.InRange(2, 3));
                        foreach (var enemy in field.Enemies)
                        {
                            Assert.That(enemy.Id, Does.StartWith("MedievalMob"));
                            Assert.That(prototypes.TryIndex(enemy, out _), Is.True, enemy.Id);
                        }
                    }
                    Assert.That(encounters, Is.InRange(2, 3));
                }
            }
        });
    }

    [Test]
    public async Task ConfiguredLegionChoicesHaveValidGoalsAndRewards()
    {
        var server = StartLegionServer();
        await server.WaitAssertion(() =>
        {
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var entities = server.ResolveDependency<IEntityManager>();
            var rule = prototypes.Index<EntityPrototype>("MedievalFactionGoalsRule");
            Assert.That(rule.TryGetComponent<FactionGoalsRuleComponent>(out var config, entities.ComponentFactory), Is.True);
            Assert.That(config.Goals.TryGetValue("Legion", out var choices), Is.True);
            Assert.That(choices, Has.Count.EqualTo(5));
            foreach (var choice in choices)
            {
                var pack = prototypes.Index(choice);
                Assert.That(pack.Goals.Count, Is.GreaterThanOrEqualTo(7), choice.ToString());
                var threats = pack.Goals.Select(goal => prototypes.Index(goal).Completer)
                    .OfType<FactionFieldGoal>().Count(goal => goal.Task is FactionFieldTask.Hunt or FactionFieldTask.Defense);
                Assert.That(threats, Is.InRange(1, 4), choice.ToString());
                Assert.That(pack.Goals.Select(goal => goal.ToString()), Does.Contain("LegionBuildFortifications"));
                Assert.That(pack.Goals.Distinct().Count(), Is.EqualTo(pack.Goals.Count), choice.ToString());
                foreach (var goal in pack.Goals)
                    Assert.That(prototypes.TryIndex(goal, out FactionGoalPrototype? _), Is.True, goal.ToString());
                foreach (var (goal, rewards) in pack.Rewards)
                {
                    Assert.That(pack.Goals, Does.Contain(goal));
                    foreach (var reward in rewards)
                        Assert.That(prototypes.TryIndex(reward, out EntityPrototype? _), Is.True, reward.ToString());
                }
                foreach (var goal in pack.Bonuses.Keys)
                    Assert.That(pack.Goals, Does.Contain(goal));
            }
            var alternative = prototypes.Index<FactionGoalPrototype>("LegionCoalitionAlternative");
            Assert.That(alternative.Completer, Is.TypeOf<AnyFactionGoal>());
            Assert.That(((AnyFactionGoal) alternative.Completer).Alternatives.Count, Is.GreaterThanOrEqualTo(2));
            var fortification = prototypes.Index<FactionGoalPrototype>("LegionBuildFortifications");
            Assert.That(fortification.Completer, Is.TypeOf<MobKillCounter>());
            Assert.That(((MobKillCounter) fortification.Completer).Id, Is.EqualTo("LegionFortificationBuilt"));
        });
    }

    [Test]
    public async Task ActingHeadCanSummonAndOnlyTheSummonedGroupCounts()
    {
        var server = StartLegionServer();
        var map = await CreateLegionMap(server);
        await server.WaitAssertion(() =>
        {
            var entities = server.ResolveDependency<IEntityManager>();
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var maps = entities.System<SharedMapSystem>();
            for (var x = -4; x <= 4; x++)
            for (var y = -4; y <= 4; y++)
                maps.SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);

            var uid = entities.SpawnEntity("MobHuman", map.GridCoords);
            var member = entities.EnsureComponent<MedievalFactionMemberComponent>(uid);
            member.Faction = "Legion";
            var data = entities.EnsureComponent<FactionDataContainerComponent>(map.Grid.Owner);
            var stage = new FactionGoalData(prototypes.Index<FactionGoalPrototype>("LegionCampaignWarPatrol"), entities)
            {
                Active = true,
            };
            data.Goals["Legion"] = new() { stage };

            var goal = (FactionFieldGoal) stage.Completer;
            var rune = entities.SpawnEntity("MedievalFactionThreatRune", map.GridCoords);
            entities.GetComponent<FactionFieldKitComponent>(rune).Goal = goal;
            goal.Kit = rune;
            Assert.That(entities.System<SharedHandsSystem>().TryPickupAnyHand(uid, rune), Is.True);

            var attempt = new UseInHandEvent(uid);
            entities.EventBus.RaiseLocalEvent(rune, attempt);
            Assert.That(attempt.Handled, Is.False);
            Assert.That(goal.Targets, Is.Empty);

            member.ActingHead = true;
            var summon = new UseInHandEvent(uid);
            entities.EventBus.RaiseLocalEvent(rune, summon);
            Assert.That(summon.Handled, Is.True);
            Assert.That(goal.Targets, Has.Count.EqualTo(goal.Enemies.Count));
            Assert.That(goal.GetCompletion(entities), Is.Zero);

            var unrelated = entities.SpawnEntity("MedievalMobSkeletWeak", map.GridCoords);
            var mobs = entities.System<MobStateSystem>();
            mobs.ChangeMobState(unrelated, MobState.Dead);
            Assert.That(goal.GetCompletion(entities), Is.Zero);

            foreach (var target in goal.Targets.Keys.ToArray())
                mobs.ChangeMobState(target, MobState.Dead);
            Assert.That(goal.GetCompletion(entities), Is.EqualTo(1f));
            entities.System<MedievalFactionsSystem>().UpdateGoals((map.Grid.Owner, data));
            Assert.That(stage.Completed, Is.True);
        });
    }

    private ServerIntegrationInstance StartLegionServer()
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

    private static async Task<TestMapData> CreateLegionMap(ServerIntegrationInstance server)
    {
        var result = new TestMapData();
        await server.WaitPost(() =>
        {
            var maps = server.System<SharedMapSystem>();
            result.MapUid = maps.CreateMap(out result.MapId);
            result.Grid = server.MapMan.CreateGridEntity(result.MapId);
            result.GridCoords = new EntityCoordinates(result.Grid, 0, 0);
            maps.SetTile(result.Grid.Owner, result.Grid.Comp, result.GridCoords, new Tile(1));
            result.Tile = maps.GetAllTiles(result.Grid.Owner, result.Grid.Comp).First();
        });
        return result;
    }
}
