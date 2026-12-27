using System.Collections.Generic;
using System.Linq;
using Content.Client.Imperial.Medieval.LastBells;
using Content.Client.Imperial.Medieval.Factions.UI;
using Content.Shared.Imperial.Zlevels;
using Content.Shared.Interaction;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Content.Server.Atmos.EntitySystems;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.Boss;
using Content.Server.Imperial.Medieval.Factions;
using Content.Server.Imperial.Medieval.GameTicking.Rules;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Server.MagicBarrier.Components;
using Content.Server.Station.Components;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.ContentPack;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Utility;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class CampaignRoutesTest
{
    [Test]
    public async Task AllRoutesKeepTheRewardScheduleAndHaveDistinctMissionsAndEndings()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var proto = server.ResolveDependency<IPrototypeManager>();
            var rule = proto.Index<EntityPrototype>("MedievalFactionGoalsRule");
            Assert.That(rule.TryGetComponent<FactionGoalsRuleComponent>(out var config, server.EntMan.ComponentFactory), Is.True);
            var benefits = new HashSet<(CampaignWard, CampaignGift)>();
            foreach (var (faction, choices) in config!.Goals)
            {
                if (faction == "Insurgency")
                    continue;
                var packs = choices.Select(id => proto.Index(id)).ToArray();
                Assert.That(packs.Select(p => p.Ward).Distinct().Count(), Is.EqualTo(5));
                Assert.That(packs.Select(p => p.Gift).Distinct().Count(), Is.EqualTo(5));
                foreach (var pack in packs)
                {
                    Assert.That(benefits.Add((pack.Ward, pack.Gift)), Is.True, pack.ID);
                    Assert.That(pack.Benefit(), Does.Not.Contain("campaign-"));
                    Assert.That(pack.Routes, Has.Count.EqualTo(3), pack.ID);
                    Assert.That(pack.Routes.Select(r => r.Mission).Distinct().Count(), Is.EqualTo(3), pack.ID);
                    Assert.That(pack.Routes.Select(r => r.Order.IndexOf(0)).Distinct().Count(), Is.EqualTo(3), pack.ID);
                    Assert.That(pack.Routes.Select(r => r.Order.Last()).Distinct().Count(), Is.EqualTo(3), pack.ID);
                    Assert.That(pack.Resolve(-1).Select(s => s.Id), Is.EqualTo(pack.Goals));
                    for (var i = 0; i < pack.Routes.Count; i++)
                    {
                        var route = pack.Routes[i];
                        Assert.That(route.Valid(pack.Goals.Count), Is.True, pack.ID);
                        var stages = pack.Resolve(i);
                        Assert.That(stages.Select(s => s.Id), Is.EquivalentTo(pack.Goals.Append(route.Mission)), pack.ID);
                        Assert.That(stages.Where(s => s.Bonus != null).Select(s => s.Bonus),
                            Is.EqualTo(pack.Goals.Where(pack.Bonuses.ContainsKey).Select(id => pack.Bonuses[id])), pack.ID);
                        Assert.That(stages.Where(s => s.Rewards != null).Select(s => s.Rewards),
                            Is.EqualTo(pack.Goals.Where(pack.Rewards.ContainsKey).Select(id => pack.Rewards[id])), pack.ID);
                        Assert.That(stages[1].Bonus, Is.Not.Null);
                        Assert.That(stages[^1].Bonus, Is.Not.Null);
                        Assert.That(stages[^1].Rewards, Is.EqualTo(pack.Rewards[pack.Goals[^1]]));
                        var previousBattle = false;
                        var hunted = false;
                        var received = new HashSet<EntProtoId>();
                        foreach (var stage in stages)
                        {
                            var objective = proto.Index(stage.Id);
                            var battle = objective.Completer is FactionFieldGoal
                                { Task: FactionFieldTask.Hunt or FactionFieldTask.Defense };
                            Assert.That(battle && previousBattle, Is.False, pack.ID);
                            previousBattle = battle;
                            hunted |= objective.Completer is FactionFieldGoal { Task: FactionFieldTask.Hunt };
                            if (objective.Completer is FactionFieldGoal { Task: FactionFieldTask.Research } study)
                            {
                                if (study.AcceptedSamples.Count > 0)
                                {
                                    Assert.That(study.AcceptedSamples.Any(received.Contains), Is.True, objective.ID);
                                    if (study.ShuffleSamples)
                                        Assert.That(study.AcceptedSamples.All(received.Contains), Is.True, objective.ID);
                                }
                                else if (study.SampleTag == "MonsterLoot")
                                    Assert.That(hunted, Is.True, objective.ID);
                            }
                            var paths = objective.Completer is AnyFactionGoal choice
                                ? choice.Alternatives : new List<FactionGoalCompleter> { objective.Completer };
                            foreach (var eventGoal in paths.OfType<MobKillCounter>())
                            {
                                if (eventGoal.Id == "VillageStockadeBuilt")
                                    Assert.That(received.Contains("MedievalStockadeCraft"), Is.True, objective.ID);
                                if (eventGoal.Id == "LegionFortificationBuilt")
                                    Assert.That(received.Contains("MedievalStoneWallCraft"), Is.True, objective.ID);
                            }
                            if (stage.Rewards != null)
                                received.UnionWith(stage.Rewards);
                            if (stage.Id != route.Mission)
                                continue;
                            Assert.That(objective.Completer, Is.TypeOf<FactionReliefGoal>());
                            Assert.That(Loc.GetString(objective.Name), Is.Not.EqualTo(objective.Name));
                            Assert.That(Loc.GetString(objective.Description), Is.Not.EqualTo(objective.Description));
                            Assert.That(objective.Completer.CreateInstance(), Is.Not.SameAs(objective.Completer));
                        }
                    }
                }
            }

            Assert.That(benefits, Has.Count.EqualTo(30));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("backup0", "Sector0V03")]
    [TestCase("backup9", "Sector8V28")]
    public async Task MedievalSectorCanInitializeWithCampaigns(string sector, string fallback)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var loader = server.System<MapLoaderSystem>();
            var path = new ResPath($"/Maps/Imperial/Medieval/{sector}.yml");
            if (!server.ResolveDependency<IResourceManager>().ContentFileExists(path))
                path = new ResPath($"/Maps/Imperial/Medieval/{fallback}.yml");
            Assert.That(loader.TryLoadMap(path,
                out var map, out _, new DeserializationOptions { InitializeMaps = true }), Is.True);
            var factions = server.System<MedievalFactionsSystem>();
            if (!factions.TryGetFactionDataContainer(out _))
                server.EntMan.EnsureComponent<FactionDataContainerComponent>(map!.Value.Owner);
            var ticker = server.System<GameTicker>();
            var rule = ticker.AddGameRule("MedievalFactionGoalsRule");
            Assert.That(ticker.StartGameRule(rule), Is.True);
            Assert.That(factions.TryGetFactionDataContainer(out var data), Is.True);
            Assert.That(data!.Value.Comp.CampaignRoutes, Has.Count.EqualTo(30));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task InvasionCanLoadItsArenaAndRollCampaignsInTheSameRound()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var ticker = server.System<GameTicker>();
        await server.WaitAssertion(() =>
        {
            ticker.SetGamePreset("MedievalDevelop");
            ticker.StartRound();
            ticker.AddGameRule("MedievalSkeletonInvasionRule");
            Assert.That(server.EntMan.EntityQuery<SkeletonInvasionRuleComponent>().Any(), Is.True);
            Assert.That(server.EntMan.AllEntities<BossComponent>()
                .Any(b => server.EntMan.GetComponent<MetaDataComponent>(b.Owner).EntityPrototype?.ID == "SkeletonSkullBoss"),
                Is.True);
            Assert.That(server.EntMan.EntityQuery<FactionGoalsRuleComponent>().Any(), Is.True);
        });
        var map = await pair.CreateTestMap();
        var factions = server.System<MedievalFactionsSystem>();
        await server.WaitAssertion(() =>
        {
            if (!factions.TryGetFactionDataContainer(out _))
                server.EntMan.EnsureComponent<FactionDataContainerComponent>(map.Grid.Owner);
        });
        await pair.RunTicksSync(server.ResolveDependency<IGameTiming>().TickRate * 4);
        await server.WaitAssertion(() =>
        {
            Assert.That(factions.TryGetFactionDataContainer(out var data), Is.True);
            Assert.That(data!.Value.Comp.CampaignRoutes, Has.Count.EqualTo(30));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SoloAssignmentsChooseOneBeneficiaryAndWardSurvivesCollapse()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var ticker = server.System<GameTicker>();
        var bells = server.System<LastBellsSystem>();
        var factions = server.System<MedievalFactionsSystem>();
        var proto = server.ResolveDependency<IPrototypeManager>();
        var timing = server.ResolveDependency<IGameTiming>();
        var rate = timing.TickRate;
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var actor = EntityUid.Invalid;
        var ward = EntityUid.Invalid;
        var settlement = EntityUid.Invalid;
        var caveGrid = EntityUid.Invalid;
        var passage = MapCoordinates.Nullspace;
        var otherWest = MapCoordinates.Nullspace;
        var choice = 0;
        var east = MapCoordinates.Nullspace;
        FactionGoalData aid = null!;
        await server.WaitAssertion(() =>
        {
            var missing = new FactionGoalData(proto.Index<FactionGoalPrototype>("CampaignReliefDrill"), entities);
            var goal = (FactionReliefGoal) missing.Completer;
            goal.Activate(entities);
            Assert.That(bells.UpdateAssignment("Legion", missing, goal), Is.False);
            goal.MissingSince = timing.CurTime - TimeSpan.FromSeconds(36);
            Assert.That(bells.UpdateAssignment("Legion", missing, goal), Is.True);
            Assert.That(missing.Completer, Is.TypeOf<FactionFieldGoal>());
            Assert.That(((FactionFieldGoal) missing.Completer).Task, Is.EqualTo(FactionFieldTask.Patrol));
        });
        await server.WaitAssertion(() =>
        {
            ticker.SetGamePreset("MedievalDevelop");
            ticker.StartRound();
            var maps = server.System<SharedMapSystem>();
            var map = maps.CreateMap(out var surface);
            var gravity = entities.EnsureComponent<GravityComponent>(map);
            gravity.Enabled = gravity.Inherent = true;
            var moles = new float[Atmospherics.AdjustedNumberOfGases];
            moles[(int) Gas.Oxygen] = 21.82f;
            moles[(int) Gas.Nitrogen] = 82.1f;
            server.System<AtmosphereSystem>().SetMapAtmosphere(map, false, new GasMixture(moles, Atmospherics.T20C));
            var grid = server.MapMan.CreateGridEntity(surface);
            var tiles = new List<(Vector2i, Tile)>();
            for (var x = -52; x <= 52; x++)
            for (var y = -26; y <= 26; y++)
                tiles.Add((new Vector2i(x, y), new Tile(1)));
            maps.SetTiles(grid.Owner, grid.Comp, tiles);
            entities.SpawnEntity("MedievalLastBellSite", new EntityCoordinates(grid.Owner, -17.5f, 0.5f));
            entities.SpawnEntity("MedievalLastBellLowland", new EntityCoordinates(grid.Owner, 18.5f, 0.5f));
            settlement = grid.Owner;
            entities.EnsureComponent<BecomesStationComponent>(settlement);
            entities.SpawnEntity("MedievalJobSpawnerLegion", new EntityCoordinates(settlement, 0.5f, 0.5f));
            maps.CreateMap(out var underground);
            var cave = server.MapMan.CreateGridEntity(underground);
            maps.SetTile(cave.Owner, cave.Comp, new Vector2i(0, 0), new Tile(1));
            caveGrid = cave.Owner;
            ward = entities.SpawnEntity("MedievalBarrierMagic", new EntityCoordinates(cave.Owner, 0.5f, 0.5f));

            entities.SpawnEntity("MedievalRescueSite", new EntityCoordinates(grid.Owner, 0.5f, 18.5f));
        });
        await pair.RunTicksSync(rate * 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.Projects.Select(x => x.Kind).Distinct().Count(), Is.EqualTo(3));
            Assert.That(bells.Projects.All(p => p.Center.EntityId == settlement), Is.True);
            var first = bells.Projects[0];
            var second = bells.Projects[1];
            var transform = server.System<SharedTransformSystem>();
            actor = entities.SpawnEntity("MobHuman", first.Center);
            server.PlayerMan.SetAttachedEntity(session, actor);
            var member = entities.EnsureComponent<MedievalFactionMemberComponent>(actor);
            member.Faction = "Village";
            if (!factions.TryGetFactionDataContainer(out var data))
            {
                entities.EnsureComponent<FactionDataContainerComponent>(first.Center.EntityId);
                Assert.That(factions.TryGetFactionDataContainer(out data), Is.True);
            }
            aid = new FactionGoalData(proto.Index<FactionGoalPrototype>("CampaignReliefAid"), entities);
            data!.Value.Comp.Goals["Village"] = new() { aid };
            factions.UpdateGoals(data.Value);
            Assert.That(aid.CanRequestRoute, Is.True);
            Assert.That(aid.RouteDestinations, Has.Count.EqualTo(3));
            choice = (int) second.Kind + 1;
            otherWest = transform.GetMapCoordinates(second.Boards[0]);
            east = transform.GetMapCoordinates(first.Boards[2]);
            transform.SetCoordinates(actor, first.At(0));

            var from = entities.SpawnEntity("MoveBetweenCaves", new EntityCoordinates(caveGrid, 0.5f, 0.5f));
            var to = entities.SpawnEntity("MoveBetweenLocations", first.At(0));
            foreach (var entrance in new[] { from, to })
            {
                var ladder = entities.GetComponent<LadderComponent>(entrance);
                ladder.GroupID = "settlement";
                ladder.LadderID = "public";
            }
            passage = transform.GetMapCoordinates(from);
        });
        await pair.RunTicksSync(12);
        var client = pair.Client;
        Button button = null!;
        FactionMenu menu = null!;
        await client.WaitAssertion(() =>
        {
            menu = new FactionMenu();
            menu.PopulateGoals([aid]);
            menu.OpenCentered();
            button = RescueProjectTest.Buttons(menu).Single(b => b.Text == Loc.GetString("campaign-path-button"));
            button.Parent!.Children.OfType<OptionButton>().Single().SelectId(choice);
        });
        await pair.RunTicksSync(4);
        async Task Click(Button target)
        {
            var point = target.PixelSize / 2;
            var screen = new ScreenCoordinates(target.GlobalPixelPosition + point, target.Window!.Id);
            foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
                await client.DoGuiEvent(target, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state,
                    screen, default, point / target.UIScale, point));
        }
        await Click(button);
        await pair.RunTicksSync(12);
        await client.WaitAssertion(() =>
        {
            Assert.That(client.System<FactionRouteSystem>().Waypoint, Is.EqualTo(otherWest));
            menu.Close();
        });
        await server.WaitAssertion(() => server.System<SharedTransformSystem>()
            .SetCoordinates(actor, new EntityCoordinates(caveGrid, 0.5f, 0.5f)));
        await pair.RunTicksSync(rate + 10);
        await client.WaitAssertion(() => Assert.That(client.System<FactionRouteSystem>().Waypoint, Is.EqualTo(passage)));
        await server.WaitAssertion(() => server.System<SharedTransformSystem>().SetCoordinates(actor, bells.Projects[0].At(0)));
        await pair.RunTicksSync(rate + 10);
        await client.WaitAssertion(() => Assert.That(client.System<FactionRouteSystem>().Waypoint, Is.EqualTo(otherWest)));
        await server.WaitAssertion(() =>
        {
            var site = bells.Projects[0];
            server.System<SharedInteractionSystem>().UserInteraction(actor, site.At(0), site.Boards[0]);
        });
        await pair.RunTicksSync(12);
        await client.WaitAssertion(() =>
        {
            var ui = client.ResolveDependency<IUserInterfaceManager>();
            var window = ui.WindowRoot.Children.OfType<RescueWindow>().Single();
            button = RescueProjectTest.Buttons(window.Contents).Single(b => b.Text == Loc.GetString("campaign-action-aid"));
            Assert.That(button.Size.X, Is.Positive);
        });
        await Click(button);
        await pair.RunTicksSync(rate * 3);
        await server.WaitAssertion(() =>
        {
            Assert.That(factions.TryGetFactionDataContainer(out var data), Is.True);
            Assert.That(data!.Value.Comp.Goals["Village"][0].Progress, Is.Zero);
        });
        await pair.RunTicksSync(rate * 9);
        await client.WaitAssertion(() => Assert.That(client.System<FactionRouteSystem>().Waypoint, Is.EqualTo(east)));
        await server.WaitAssertion(() =>
        {
            var first = bells.Projects[0];
            var second = bells.Projects[1];
            var transform = server.System<SharedTransformSystem>();
            var member = entities.GetComponent<MedievalFactionMemberComponent>(actor);
            Assert.That(factions.TryGetFactionDataContainer(out var data), Is.True);
            var container = data!.Value;
            Assert.That(container.Comp.Goals["Village"][0].Progress, Is.EqualTo(0.5f));
            Assert.That(aid.RouteDestinations.Keys, Is.EquivalentTo(new[] { (int) first.Kind }));
            bool Work(LastBellsSystem.Project p, int index, RescueAction action = RescueAction.Campaign)
            {
                transform.SetCoordinates(actor, p.At(index));
                return bells.ApplyWork(p, index, actor, action, session.UserId);
            }

            foreach (var task in Enum.GetValues<ReliefTask>().Where(t => t != ReliefTask.Relay))
            {
                var stage = new FactionGoalData(proto.Index<FactionGoalPrototype>("CampaignRelief" + task), entities);
                container.Comp.Goals["Village"] = new() { stage };
                factions.UpdateGoals(container);
                var mission = (FactionReliefGoal) stage.Completer;
                if (task == ReliefTask.Signal)
                {
                    Assert.That(Work(first, mission.Pattern[0]), Is.True);
                    Assert.That(Work(first, mission.Pattern[0]), Is.False);
                    Assert.That(mission.Step, Is.Zero);
                }
                if (task == ReliefTask.Drill)
                {
                    Assert.That(Work(first, 1), Is.True);
                    mission.Deadline = timing.CurTime - TimeSpan.FromSeconds(1);
                    factions.UpdateGoals(container);
                    Assert.That(mission.Step, Is.Zero);
                }
                if (task == ReliefTask.Shoring)
                    Assert.That(Work(first, 0), Is.False);
                var action = task == ReliefTask.Shoring ? RescueAction.CampaignLabor : RescueAction.Campaign;
                foreach (var index in mission.Pattern)
                {
                    if (mission.Step != 0)
                        Assert.That(Work(second, index, action), Is.False);
                    transform.SetCoordinates(actor, first.At(index));
                    Assert.That(bells.NextPost(mission, bells.RoutesFrom(actor))?.Board, Is.EqualTo(first.Boards[index]));
                    Assert.That(Work(first, index, action), Is.True, task.ToString());
                }
                Assert.That(stage.Completed, Is.True);
                Assert.That(stage.CanRequestRoute, Is.False);
                Assert.That(bells.CampaignWorkTime(actor), Is.EqualTo(1f));
            }

            container.Comp.Goals.Remove("Village");
            var pack = proto.Index<FactionGoalsPackPrototype>("VillageCampaignHarvestPack");
            container.Comp.CampaignRoutes[pack.ID] = 1;
            server.System<FactionGoalsRuleSystem>().SetPack(container.Comp, "Village", pack);
            var stages = container.Comp.Goals["Village"];
            Assert.That(stages.Select(s => s.GoalProto), Is.EqualTo(pack.Resolve(1).Select(s => s.Id)));
            foreach (var stage in stages.SkipLast(1))
            {
                stage.Active = false;
                stage.Completed = true;
            }
            factions.UpdateGoals(container);
            Assert.That(Work(first, 1), Is.True);
            Assert.That(Work(first, 1), Is.False);
            var relay = (FactionReliefGoal) stages[^1].Completer;
            Assert.That(stages[^1].RouteDestinations, Has.Count.EqualTo(2));
            Assert.That(bells.NextPost(relay, bells.RoutesFrom(actor), (int) first.Kind), Is.Null);
            transform.SetCoordinates(actor, second.At(1));
            Assert.That(bells.NextPost(relay, bells.RoutesFrom(actor))?.Board, Is.EqualTo(second.Boards[1]));
            member.Faction = "Legion";
            Assert.That(Work(second, 1), Is.False);
            member.Faction = "Village";
            Assert.That(Work(second, 1), Is.True);
            Assert.That(stages[^1].Completed, Is.True);
            Assert.That(Work(second, 1), Is.False);
            bells.CompleteCampaign("Village", pack, stages);
            Assert.That(first.Gifts, Is.Empty);
            Assert.That(second.Gifts, Has.Count.EqualTo(1));
            Assert.That(second.Supplies, Is.EqualTo(4));
            Assert.That(Work(second, 0, RescueAction.Survey), Is.True);
            Assert.That(Work(second, 2, RescueAction.Survey), Is.True);
            Assert.That(Work(second, 1, RescueAction.Plan), Is.True);
            Assert.That(second.Needs!.SelectMany(row => row).Sum(n => n.Amount - n.Remaining), Is.EqualTo(4));
            entities.GetComponent<MagicBarrierComponent>(ward).Stability = 0;
        });
        await pair.RunTicksSync(rate * 2);
        await client.WaitAssertion(() => Assert.That(client.System<FactionRouteSystem>().Waypoint, Is.Null));
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.FocusCount, Is.Positive);
            Assert.That(entities.AllEntities<LastBellStationComponent>().All(s =>
                entities.GetComponent<TransformComponent>(s.Owner).GridUid == settlement), Is.True);
            Assert.That(bells.CampaignWorkTime(actor), Is.EqualTo(0.8f));
            Assert.That(bells.SequenceSeconds(actor), Is.EqualTo(18));
            Assert.That(bells.CampaignProtected(actor, Disaster.Ash), Is.True);
            Assert.That(bells.CampaignProtected(actor, Disaster.Flood), Is.True);
            Assert.That(bells.CampaignProtected(actor, Disaster.Quake), Is.False);
            var late = entities.SpawnEntity("MobHuman", bells.Projects[0].Center);
            var member = entities.EnsureComponent<MedievalFactionMemberComponent>(late);
            member.Faction = "Village";
            Assert.That(bells.CampaignProtected(late, Disaster.Ash), Is.True);
            member.Faction = "Cult";
            Assert.That(bells.CampaignProtected(late, Disaster.Ash), Is.False);
            Assert.That(bells.SequenceSeconds(late), Is.EqualTo(15));

            // Finish other branches after the fall, including two competing for the same failure protection.
            Assert.That(factions.TryGetFactionDataContainer(out var data), Is.True);
            var container = data!.Value.Comp;
            var target = bells.Projects.First(p => p.Kind != RescueKind.Grove);
            void Finish(string faction, string id)
            {
                var pack = proto.Index<FactionGoalsPackPrototype>(id);
                server.System<FactionGoalsRuleSystem>().SetPack(container, faction, pack);
                var stages = container.Goals[faction];
                bells.CompleteCampaign(faction, pack, stages);
                foreach (var stage in stages)
                {
                    if (stage.Completer is FactionReliefGoal mission)
                        mission.Site = target;
                    stage.Active = false;
                    stage.Completed = true;
                }
                bells.CompleteCampaign(faction, pack, stages);
            }

            Finish("Legion", "LegionCampaignWarPack");
            Assert.That(target.Reinforced, Is.True);
            Assert.That(target.ExtraSeats, Is.EqualTo(1));
            Finish("Miner", "MinerCampaignFoundryPack");
            Assert.That(target.ExtraSeats, Is.EqualTo(3));
            Finish("Merc", "ChainMercCoalitionPack");
            Assert.That(target.ExtraSeats, Is.EqualTo(5));
            Finish("Collegium", "CollegiumCampaignArchivePack");
            Assert.That(target.Reserve, Is.EqualTo(1));
            int Stock(string id) => entities.EntityQuery<MetaDataComponent>().Count(m => m.EntityPrototype?.ID == id);
            var bread = Stock("MedievalFoodBreadRye");
            var bandages = Stock("MedievalBeeHoneyBandage");
            Finish("Cult", "CultCampaignChalicePack");
            Assert.That(Stock("MedievalFoodBreadRye") - bread, Is.EqualTo(3));
            Assert.That(Stock("MedievalBeeHoneyBandage") - bandages, Is.EqualTo(3));
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
        });
        await pair.CleanReturnAsync();
    }
}
