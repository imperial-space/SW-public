using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Content.Client.Imperial.Medieval.Mine;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Imperial.Medieval.Factions;
using Content.Server.Imperial.Medieval.Mine;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Shared.Atmos;
using Content.Shared.CCVar;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Interaction;
using Content.Shared.Stacks;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class DeepMineTest : RobustIntegrationTest
{
    [Test]
    public void DepositsRespectBudgetsAndRoutes()
    {
        for (var depth = 1; depth <= 5; depth++)
        for (var seed = 0; seed < 200; seed++)
        {
            var plan = new MinePlan(depth, seed);
            var quota = MinePlan.Budget(depth);
            foreach (var ore in plan.Deposits.Values)
                quota[(int) ore]--;
            Assert.That(quota, Is.All.Zero);
            Assert.That(plan.Deposits.Keys.Any(plan.Road.Contains), Is.False);
            Assert.That(plan.Benefits[0], Is.Not.EqualTo(plan.Benefits[1]));
            Assert.That(plan.Risks.Sum(r => r.Count), Is.EqualTo(depth == 1 ? 0 : depth <= 3 ? 2 : 3));
            foreach (var wing in plan.Risks.Where(r => r.Count == 2))
                Assert.That(MinePlan.Compatible(wing[0], wing[1]), Is.True);
            Assert.That(plan.Deposits.Count(p => p.Key.X < 0), Is.EqualTo(50));
            var visits = new HashSet<Vector2i> { default };
            var queue = new Queue<Vector2i>(visits);
            Vector2i[] directions = [new(0, 1), new(0, -1), new(-1, 0), new(1, 0)];
            while (queue.TryDequeue(out var a))
                foreach (var d in directions)
                {
                    var b = a + d;
                    if (plan.Floor.Contains(b) && !plan.Deposits.ContainsKey(b) && visits.Add(b))
                        queue.Enqueue(b);
                }
            Assert.That(plan.SideRooms.All(visits.Contains), Is.True);
            Assert.That(plan.Road.All(visits.Contains), Is.True);
            Assert.That(visits.Any(p => p.X >= 45) && visits.Any(p => p.X <= -45), Is.True);
            if (depth == 1)
                foreach (var ore in new[] { MineOre.Coal, MineOre.Iron })
                    Assert.That(plan.Deposits.Any(kv => kv.Value == ore &&
                        kv.Key.X * kv.Key.X + kv.Key.Y * kv.Key.Y <= 64), Is.True);
            if (depth == 5)
                Assert.That(plan.Deposits[plan.Heart], Is.EqualTo(MineOre.Astrolit));
        }
    }

    [Test]
    public async Task MapsAreSharedAndDiggingDoesNotReroll()
    {
        var server = StartCampaignServer();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var map = server.System<SharedMapSystem>();
            map.CreateMap(out var outside);
            var grid = server.MapMan.CreateGridEntity(outside);
            for (var x = -3; x <= 3; x++)
            for (var y = -3; y <= 3; y++)
                map.SetTile(grid.Owner, grid.Comp, new Vector2i(x, y), new Tile(1));
            var at = new EntityCoordinates(grid.Owner, 0.5f, 0.5f);
            var head = entities.SpawnEntity("MedievalMineHeadframe", at);
            var actor = entities.SpawnEntity("MobHuman", at);
            var system = server.System<DeepMineSystem>();
            system.FindEntrance();
            Assert.That(system.Stop(0), Is.EqualTo(head));
            var maps = new HashSet<MapId>();
            for (var i = 1; i <= 5; i++)
            {
                var station = system.Stop(i);
                Assert.That(system.Stop(i), Is.EqualTo(station));
                var transform = entities.GetComponent<TransformComponent>(station);
                Assert.That(maps.Add(transform.MapID), Is.True);
                Assert.That(entities.GetComponent<GravityComponent>(transform.MapUid!.Value).Enabled, Is.True);
            }
            system.Travel(actor, 0, 2, true);
            Assert.That(entities.GetComponent<TransformComponent>(actor).MapID, Is.EqualTo(outside));
            system.Travel(actor, 0, 1, true);
            var floor = entities.GetComponent<TransformComponent>(actor).MapID;
            Assert.That(floor, Is.EqualTo(entities.GetComponent<TransformComponent>(system.Stop(1)).MapID));
            var rock = entities.EntityQuery<DeepMineRockComponent>().First(c => c.Vein &&
                entities.GetComponent<TransformComponent>(c.Owner).MapID == floor);
            var damage = server.System<DamageableSystem>();
            var type = server.ResolveDependency<IPrototypeManager>().Index<DamageTypePrototype>("Blunt");
            damage.TryChangeDamage(rock.Owner, new DamageSpecifier(type, 200), true);
            Assert.That(rock.Spent, Is.True);
            system.Travel(actor, 1, 0, true);
            Assert.That(entities.GetComponent<TransformComponent>(actor).MapID, Is.EqualTo(outside));
        });
        await server.WaitRunTicks(5);
    }

    [TestCase("ru-RU")]
    [TestCase("en-US")]
    public async Task ActingMinerCanPlaceOrderAndWalkDownAndBackFromClient(string language)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var (server, client) = pair;
        var culture = CultureInfo.GetCultureInfo(language);
        var serverLoc = server.ResolveDependency<ILocalizationManager>();
        var clientLoc = client.ResolveDependency<ILocalizationManager>();
        var serverCulture = serverLoc.DefaultCulture!;
        var clientCulture = clientLoc.DefaultCulture!;
        await server.WaitAssertion(() => serverLoc.SetCulture(culture));
        await client.WaitAssertion(() => clientLoc.SetCulture(culture));
        var map = await pair.CreateTestMap();
        var session = server.PlayerMan.GetSessionById(client.Session!.UserId);
        var actor = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var x = -3; x <= 3; x++)
            for (var y = -3; y <= 3; y++)
                maps.SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
            var position = new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f);
            actor = server.EntMan.SpawnEntity("MobHuman", position);
            var member = server.EntMan.EnsureComponent<MedievalFactionMemberComponent>(actor);
            member.Faction = "Miner";
            member.ActingHead = true;
            server.PlayerMan.SetAttachedEntity(session, actor);
            var mines = server.System<DeepMineSystem>();
            mines.FindEntrance();
            Assert.That(server.EntMan.EntityExists(mines.Stop(0)), Is.True);
            Inspect(0);
        });
        await pair.RunTicksSync(12);
        await Press("deep-mine-post");
        await Press("deep-mine-claim", ("id", 1));
        var ore = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            ore = server.EntMan.SpawnEntity("SteelOre", server.EntMan.GetComponent<TransformComponent>(actor).Coordinates);
            server.System<SharedStackSystem>().SetCount(ore, 10);
            Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, ore), Is.True);
        });
        await Press("deep-mine-store");
        await server.WaitAssertion(() => Assert.That(server.EntMan.GetComponent<StackComponent>(ore).Count, Is.EqualTo(2)));
        await Press("deep-mine-withdraw");
        await server.WaitAssertion(() =>
        {
            var total = server.EntMan.EntityQuery<StackComponent>().Where(s => s.StackTypeId == "SteelOre").Sum(s => s.Count);
            Assert.That(total, Is.EqualTo(10));
        });
        await Press("deep-mine-stairs-down");
        await pair.RunTicksSync(30);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.GetComponent<TransformComponent>(actor).MapID, Is.Not.EqualTo(map.MapId));
            Inspect(1);
        });
        await pair.RunTicksSync(12);
        await Press("deep-mine-stairs-up");
        await server.WaitAssertion(() =>
            Assert.That(server.EntMan.GetComponent<TransformComponent>(actor).MapID, Is.EqualTo(map.MapId)));
        await server.WaitAssertion(() => serverLoc.SetCulture(serverCulture));
        await client.WaitAssertion(() => clientLoc.SetCulture(clientCulture));
        await pair.CleanReturnAsync();

        void Inspect(int depth)
        {
            var board = server.System<DeepMineSystem>().Stop(depth);
            server.System<SharedInteractionSystem>().UserInteraction(actor,
                server.EntMan.GetComponent<TransformComponent>(board).Coordinates, board);
        }

        async Task Press(string key, params (string, object)[] args)
        {
            Button button = null!;
            await client.WaitAssertion(() =>
            {
                var ui = client.ResolveDependency<IUserInterfaceManager>();
                var window = ui.WindowRoot.Children.OfType<MineWindow>().Single();
                var text = Loc.GetString(key, args);
                var buttons = Buttons(window.Contents).ToArray();
                Assert.That(buttons.Select(b => b.Text), Does.Contain(text));
                button = buttons.Single(b => b.Text == text);
                Assert.That(button.Size.X, Is.GreaterThan(0));
            });
            await Click(button);
        }

        async Task Click(Button button)
        {
            var point = button.PixelSize / 2;
            var screen = new ScreenCoordinates(button.GlobalPixelPosition + point, button.Window!.Id);
            await client.DoGuiEvent(button, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, BoundKeyState.Down,
                screen, default, point / button.UIScale, point));
            await client.DoGuiEvent(button, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, BoundKeyState.Up,
                screen, default, point / button.UIScale, point));
            await pair.RunTicksSync(8);
        }
    }

    private static IEnumerable<Button> Buttons(Control parent)
    {
        foreach (var child in parent.Children)
        {
            if (child is Button button)
                yield return button;
            foreach (var descendant in Buttons(child))
                yield return descendant;
        }
    }

    [Test]
    public async Task SingleMinerCanUnlockEveryStopAndHaulACart()
    {
        var server = StartCampaignServer();
        EntityUid miner = default, cart = default;
        MapId surface = default;
        DeepMineSystem mine = null!;
        EntityCoordinates At(EntityUid uid) => server.EntMan.GetComponent<TransformComponent>(uid).Coordinates;
        void Approach(EntityUid uid) => server.System<SharedTransformSystem>().SetCoordinates(miner, At(uid));
        void Use(MineDevice kind)
        {
            foreach (var device in server.EntMan.EntityQuery<DeepMineDeviceComponent>().Where(d => d.Kind == kind).ToArray())
            {
                Approach(device.Owner);
                var use = new ActivateInWorldEvent(miner, device.Owner, true);
                server.EntMan.EventBus.RaiseLocalEvent(device.Owner, use);
                Assert.That(use.Handled, Is.True);
            }
        }

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var map = server.System<SharedMapSystem>();
            map.CreateMap(out var outside);
            var grid = server.MapMan.CreateGridEntity(outside);
            for (var x = -3; x <= 3; x++)
            for (var y = -3; y <= 3; y++)
                map.SetTile(grid.Owner, grid.Comp, new Vector2i(x, y), new Tile(1));
            var at = new EntityCoordinates(grid.Owner, 0.5f, 0.5f);
            var head = entities.SpawnEntity("MedievalMineHeadframe", at);
            surface = outside;
            miner = entities.SpawnEntity("MobHuman", at);
            var headMiner = entities.EnsureComponent<MedievalFactionMemberComponent>(miner);
            headMiner.Faction = "Miner";
            headMiner.ActingHead = true;
            mine = server.System<DeepMineSystem>();
            mine.FindEntrance();
            mine.Travel(miner, 0, 1, true);
            var capstan = entities.EntityQuery<DeepMineDeviceComponent>().Single(d => d.Kind == MineDevice.Capstan);
            var debris = entities.EntityQuery<DeepMineDeviceComponent>().Single(d => d.Kind == MineDevice.Rubble &&
                Vector2.Distance(At(d.Owner).Position, At(capstan.Owner).Position) < 1.1f);
            Approach(debris.Owner);
            entities.EventBus.RaiseLocalEvent(debris.Owner, new ActivateInWorldEvent(miner, debris.Owner, true));
        });
        await server.WaitRunTicks(480);
        await server.WaitAssertion(() => Use(MineDevice.Capstan));
        await server.WaitRunTicks(270);
        await server.WaitAssertion(() =>
        {
            Assert.That(mine.Deepest, Is.EqualTo(2));
            Approach(mine.Stop(1));
            mine.Travel(miner, 1, 2, true);
            var air = server.System<AtmosphereSystem>().GetTileMixture(miner);
            Assert.That(air?.Pressure, Is.InRange(95f, 105f));
            Assert.That(air!.GetMoles(Gas.Oxygen), Is.GreaterThan(20f));
        });
        for (var remaining = 2; remaining > 0; remaining--)
        {
            await server.WaitRunTicks(3);
            await server.WaitAssertion(() =>
            {
                var landing = mine.Stop(2);
                var weights = server.EntMan.EntityQuery<MetaDataComponent>().Where(m =>
                    m.EntityPrototype?.ID == "MedievalMineCounterweight").Select(m => m.Owner).ToArray();
                Assert.That(weights, Has.Length.EqualTo(remaining));
                var weight = weights[0];
                Approach(weight);
                Assert.That(server.System<SharedHandsSystem>().TryPickup(miner, weight), Is.True);
                Approach(landing);
                server.EntMan.EventBus.RaiseLocalEvent(landing, new InteractUsingEvent(miner, weight, landing, At(landing)));
            });
        }
        await server.WaitAssertion(() =>
        {
            Assert.That(mine.Deepest, Is.EqualTo(3));
            mine.Travel(miner, 2, 3, true);
            Use(MineDevice.Sluice);
            foreach (var x in new[] { -3, 3 })
                server.EntMan.SpawnEntity("WoodenSupport", At(mine.Stop(3)).Offset(new Vector2(x, 2)));
        });
        await server.WaitRunTicks(690);
        await server.WaitAssertion(() =>
        {
            Assert.That(mine.Deepest, Is.EqualTo(4));
            Approach(mine.Stop(3));
            mine.Travel(miner, 3, 4, true);
            var landing = mine.Stop(4);
            for (var n = 0; n < 3; n++)
                mine.TurnRing(landing, n);
            Assert.That(mine.Deepest, Is.EqualTo(4));
            Use(MineDevice.Rune);
            Approach(landing);
            var order = mine.DiscoveredRunes();
            Assert.That(order, Is.EquivalentTo(new[] { 0, 1, 2 }));
            mine.TurnRing(landing, order[0]);
            mine.TurnRing(landing, order[0]);
            Assert.That(mine.Deepest, Is.EqualTo(4));
            foreach (var rune in order)
                mine.TurnRing(landing, rune);
            Assert.That(mine.Deepest, Is.EqualTo(5));
            mine.Travel(miner, 4, 5, true);
            int Shards() => server.EntMan.EntityQuery<StackComponent>().Where(s => s.StackTypeId == "MedievalAstrolitPiece").Sum(s => s.Count);
            mine.Propose(miner, 0);
            mine.Confirm(miner, 0);
            Assert.That(Shards(), Is.Zero);
            Use(MineDevice.Seal);
            Approach(mine.Stop(5));
            mine.Propose(miner, 0);
            mine.Confirm(miner, 1);
            Assert.That(Shards(), Is.Zero);
            mine.Confirm(miner, 0);
            mine.Confirm(miner, 0);
            Assert.That(Shards(), Is.EqualTo(6));
            var transform = server.System<SharedTransformSystem>();
            var entrance = transform.GetMapCoordinates(mine.Stop(0));
            var bells = server.System<LastBellsSystem>();
            for (var n = 5; n > 0; n--)
            {
                var route = bells.RoutesFrom(miner).To(entrance);
                Assert.That(route?.Method, Is.EqualTo(RescueRoutes.PassageMethod.Ascend));
                Assert.That(route?.Waypoint, Is.EqualTo(transform.GetMapCoordinates(mine.Stop(n))));
                Assert.That(route?.Crossings, Is.EqualTo(n));
                mine.Travel(miner, n, n - 1, true);
            }
            Assert.That(bells.RoutesFrom(miner).To(transform.GetMapCoordinates(mine.Stop(1))), Is.Null);
            Assert.That(server.EntMan.GetComponent<TransformComponent>(miner).MapID, Is.EqualTo(surface));
            cart = server.EntMan.SpawnEntity("MedievalCart", At(miner).Offset(new Vector2(1, 0)));
            mine.Travel(miner, 0, 1, false);
        });
        await server.WaitRunTicks(570);
        await server.WaitAssertion(() =>
        {
            var destination = server.EntMan.GetComponent<TransformComponent>(mine.Stop(1)).MapID;
            Assert.That(server.EntMan.GetComponent<TransformComponent>(miner).MapID, Is.EqualTo(destination));
            Assert.That(server.EntMan.GetComponent<TransformComponent>(cart).MapID, Is.EqualTo(destination));
        });
    }

    [Test]
    public async Task PolishedTopazRequiresConfirmationForAPartialOrder()
    {
        var server = StartCampaignServer();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var map = server.System<SharedMapSystem>().CreateMap(out _);
            var position = new EntityCoordinates(map, 0, 0);
            var data = entities.EnsureComponent<FactionDataContainerComponent>(map);
            var prototype = server.ResolveDependency<IPrototypeManager>().Index<FactionGoalPrototype>("MinerCampaignVeinOre");
            var stage = new FactionGoalData(prototype, entities) { Active = true };
            data.Goals["Miner"] = new() { stage };
            var goal = (FactionFieldGoal) stage.Completer;
            var order = entities.SpawnEntity("MedievalFactionSupplyOrder", position);
            entities.GetComponent<FactionFieldKitComponent>(order).Goal = goal;
            goal.Kit = order;
            var miner = entities.SpawnEntity("MobHuman", position);
            var member = entities.EnsureComponent<MedievalFactionMemberComponent>(miner);
            member.Faction = "Miner";
            void Submit(EntityUid item) =>
                entities.EventBus.RaiseLocalEvent(order, new InteractUsingEvent(miner, item, order, position));

            var gem = entities.SpawnEntity("MedievalTopaz10", position);
            Submit(entities.SpawnEntity("MedievalTopazOre", position));
            Submit(gem);
            Assert.That(goal.SamplesSubmitted, Is.EqualTo(1));
            Assert.That(entities.GetComponent<StackComponent>(gem).Count, Is.EqualTo(10));
            Submit(gem);
            Submit(gem);
            Assert.That(goal.SamplesSubmitted, Is.EqualTo(2));
            Assert.That(entities.GetComponent<StackComponent>(gem).Count, Is.EqualTo(9));
            Submit(entities.SpawnEntity("MedievalCoal10", position));
            Assert.That(stage.Completed, Is.True);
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
