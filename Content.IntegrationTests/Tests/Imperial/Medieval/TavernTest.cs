using System.Collections.Generic;
using System.Linq;
using Content.Client.Imperial.Medieval.LastBells;
using Content.Server.Atmos.EntitySystems;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Server.Imperial.Medieval.Trading;
using Content.Server.Mind;
using Content.Server.Roles.Jobs;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Content.Shared.Interaction;
using Content.Shared.Stacks;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class TavernTest
{
    [Test]
    public void GuestLimitsAndEmptyLedgerAreIndependent()
    {
        var t = new TavernLedger(default);
        var now = TimeSpan.FromMinutes(1);
        var visitors = Enumerable.Range(0, 4).Select(_ => new NetUserId(Guid.NewGuid())).ToArray();
        Assert.That(t.Record(visitors[0], now), Is.False);
        foreach (var id in visitors)
            t.Meals[id] = now + TimeSpan.FromMinutes(25);
        Assert.That(t.Record(visitors[0], now), Is.True);
        Assert.That(t.Record(visitors[1], now), Is.True);
        Assert.That(t.Record(visitors[2], now), Is.True);
        Assert.That(t.Record(visitors[3], now), Is.False);
        Assert.That(t.Record(visitors[3], now + TimeSpan.FromMinutes(10)), Is.True);
        t.Meals[visitors[0]] = now + TimeSpan.FromMinutes(22);
        Assert.That(t.Record(visitors[0], now + TimeSpan.FromMinutes(19)), Is.False);
        Assert.That(t.Record(visitors[0], now + TimeSpan.FromMinutes(20)), Is.True);
        Assert.That(t.Points, Is.EqualTo(9));
        t.Add(10);
        Assert.That(t.Points, Is.EqualTo(12));
        Assert.That(new TavernLedger(default).Points, Is.EqualTo(4));
    }

    [Test]
    public void EveryPuzzleIsSolvableAndAStaleParcelFails()
    {
        var rng = new Random(531);
        foreach (var task in Enum.GetValues<TavernTask>())
        for (var trial = 0; trial < 80; trial++)
        {
            var p = new TavernPuzzle();
            p.Start(task, rng);
            var zero = TimeSpan.Zero;
            Assert.That(p.Press(task, 3, false, zero), Is.EqualTo(TavernResult.Invalid));
            int[] path;
            switch (task)
            {
                case TavernTask.Highest:
                case TavernTask.Lowest:
                case TavernTask.Odd:
                    Assert.That(p.Press(task, p.Answer, false, zero), Is.EqualTo(TavernResult.Invalid));
                    for (var i = 0; i < 3; i++)
                        Assert.That(p.Press(task, i, true, zero), Is.EqualTo(TavernResult.Changed));
                    var answer = task == TavernTask.Highest ? p.Values.Max() : task == TavernTask.Lowest ?
                        p.Values.Min() : p.Values.Single(n => p.Values.Count(v => v == n) == 1);
                    path = [Array.IndexOf(p.Values, answer)];
                    break;
                case TavernTask.Echo:
                    path = p.Pattern;
                    break;
                case TavernTask.Mirror:
                    path = p.Pattern.Reverse().ToArray();
                    break;
                case TavernTask.Sprint:
                case TavernTask.Relay:
                    path = p.Pattern.Take(3).ToArray();
                    break;
                case TavernTask.Cups:
                    var cups = new[] { 0, 1, 2 };
                    foreach (var i in new[] { p.SwapA, p.SwapB })
                        (cups[i], cups[(i + 1) % 3]) = (cups[(i + 1) % 3], cups[i]);
                    path = [Array.IndexOf(cups, p.Pattern[0])];
                    break;
                case TavernTask.Lights:
                    var moves = Enumerable.Range(1, 7).Single(mask => (p.Lights ^
                        ((mask & 1) != 0 ? 3 : 0) ^ ((mask & 2) != 0 ? 7 : 0) ^ ((mask & 4) != 0 ? 6 : 0)) == 7);
                    path = Enumerable.Range(0, 3).Where(i => (moves & 1 << i) != 0).ToArray();
                    break;
                case TavernTask.Scales:
                    path = Enumerable.Range(0, 3).Where(i => (p.Target & 1 << i) != 0).ToArray();
                    break;
                case TavernTask.Brace:
                case TavernTask.Trade:
                    Assert.That(p.Press(task, 1, false, zero), Is.EqualTo(TavernResult.Invalid));
                    continue;
                default:
                    throw new ArgumentOutOfRangeException();
            }
            for (var i = 0; i < path.Length; i++)
                Assert.That(p.Press(task, path[i], false, zero),
                    Is.EqualTo(i == path.Length - 1 ? TavernResult.Solved : TavernResult.Changed), task.ToString());
        }
        var sprint = new TavernPuzzle();
        sprint.Start(TavernTask.Sprint, rng);
        sprint.Press(TavernTask.Sprint, sprint.Pattern[0], false, TimeSpan.Zero);
        Assert.That(sprint.Press(TavernTask.Sprint, sprint.Pattern[1], false, TimeSpan.FromSeconds(24)),
            Is.EqualTo(TavernResult.Mistake));
    }

    [Test]
    public async Task FortyErrandsUseRealRewardsAndEveryDistrictHasFour()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var all = prototypes.EnumeratePrototypes<TavernErrandPrototype>().ToArray();
            Assert.That(all.Length, Is.EqualTo(40));
            Assert.That(all.SelectMany(k => k.Stages).Distinct(), Is.EquivalentTo(Enum.GetValues<TavernTask>()));
            foreach (var road in prototypes.EnumeratePrototypes<RoadCrisisPrototype>())
            {
                var group = all.Where(k => k.District.Id == road.ID).ToList();
                Assert.That(group.Select(k => k.Aid), Is.EquivalentTo(Enum.GetValues<TavernAid>()));
                Assert.That(group.Min(k => k.Cost), Is.EqualTo(1));
                Assert.That(group.Max(k => k.Cost), Is.EqualTo(3));
            }
            foreach (var k in all)
            {
                Assert.That(k.Cost, Is.EqualTo(k.Stages.Count));
                Assert.That(prototypes.HasIndex(k.Reward), Is.True, k.ID);
                Assert.That(prototypes.HasIndex(k.District), Is.True, k.ID);
                Assert.That(Loc.TryGetString("tavern-title-" + k.ID, out _), Is.True, k.ID);
                Assert.That(Loc.TryGetString("tavern-task-" + k.ID, out _), Is.True, k.ID);
            }
            var t = new TavernLedger(default);
            foreach (var k in all.Where(k => k.Cost is 1 or 3).OrderBy(k => k.Cost).Take(1)
                         .Concat(all.Where(k => k.Cost == 3).Take(1)))
            {
                var order = new TavernOrder(1, k, t);
                t.Orders.Add(order);
                Assert.That(t.Pay(order), Is.True);
                Assert.That(t.Pay(order), Is.False);
            }
            Assert.That(t.Points, Is.Zero);
            t.TickBalance(TimeSpan.Zero);
            t.TickBalance(TimeSpan.FromMinutes(7));
            Assert.That(t.Points, Is.Zero);
            t.TickBalance(TimeSpan.FromMinutes(8));
            t.TickBalance(TimeSpan.FromMinutes(19));
            Assert.That(t.Points, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LostParcelRestartsJustTheRelayAndLostSiteRefundsTheNextOrder()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var proto = server.ResolveDependency<IPrototypeManager>();
        var timing = server.ResolveDependency<IGameTiming>();
        var session = server.PlayerMan.GetSessionById(client.Session!.UserId);
        EntityUid actor = default;
        TavernLedger ledger = null!;
        TavernOrder order = null!;
        var transform = server.System<SharedTransformSystem>();
        await server.WaitAssertion(() =>
        {
            var ticker = server.System<GameTicker>();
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
            for (var x = -46; x <= 46; x++)
            for (var y = -46; y <= 46; y++)
                tiles.Add((new Vector2i(x, y), new Tile(1)));
            maps.SetTiles(grid.Owner, grid.Comp, tiles);
            var pos = new EntityCoordinates(grid.Owner, 0.5f, 0.5f);
            actor = entities.SpawnEntity("MobHuman", new EntityCoordinates(grid.Owner, 1.5f, 0.5f));
            var minds = server.System<MindSystem>();
            var mind = minds.CreateMind(null).Owner;
            minds.TransferTo(mind, actor);
            server.System<JobSystem>().MindAddJob(mind, "MedievalTraveller");
            server.PlayerMan.SetAttachedEntity(session, actor);
            entities.SpawnEntity("MedievalTavernBook", pos);
            bells.FindTaverns();
            ledger = bells.Taverns.Single();
            order = new TavernOrder(101, proto.Index<TavernErrandPrototype>("T40"), ledger);
            ledger.Ideas.Clear();
            ledger.Ideas.Add(order);
            Assert.That(bells.PostErrand(order), Is.True);
            Assert.That(bells.TakeErrand(order, actor, session.UserId), Is.True);
            Assert.That(ledger.Points, Is.EqualTo(1));
            Assert.That(order.Task, Is.EqualTo(TavernTask.Relay));
            Visit(order.Puzzle.Pattern[0]);
            Assert.That(server.System<SharedHandsSystem>().IsHolding(actor, order.Parcel), Is.True);
            var post = order.Nodes[order.Puzzle.Pattern[1]];
            var at = entities.GetComponent<TransformComponent>(post).Coordinates;
            transform.SetCoordinates(actor, at);
            var use = new InteractUsingEvent(actor, order.Parcel, post, at);
            entities.EventBus.RaiseLocalEvent(post, use);
            Assert.That(use.Handled, Is.True);
            entities.DeleteEntity(order.Parcel);
        });

        void Visit(int index)
        {
            var post = order.Nodes[index];
            transform.SetCoordinates(actor, entities.GetComponent<TransformComponent>(post).Coordinates);
            bells.UsePost(order, actor, post, session.UserId, TavernAction.Select);
        }

        await pair.RunTicksSync(timing.TickRate + 4);
        await server.WaitAssertion(() =>
        {
            Assert.That(order.Puzzle.Progress, Is.Zero);
            Assert.That(order.Stage, Is.Zero);
            foreach (var post in order.Puzzle.Pattern.Take(3).ToArray())
                Visit(post);
            Assert.That(order.Task, Is.EqualTo(TavernTask.Lights));
            var lights = order.Puzzle.Lights;
            var moves = Enumerable.Range(1, 7).Single(mask => (lights ^
                ((mask & 1) != 0 ? 3 : 0) ^ ((mask & 2) != 0 ? 7 : 0) ^ ((mask & 4) != 0 ? 6 : 0)) == 7);
            for (var i = 0; i < 3; i++)
                if ((moves & 1 << i) != 0)
                    Visit(i);
            Assert.That(order.Task, Is.EqualTo(TavernTask.Echo));
            foreach (var post in order.Puzzle.Pattern.ToArray())
                Visit(post);
            Assert.That(order.Returning, Is.True);
            transform.SetCoordinates(actor, entities.GetComponent<TransformComponent>(ledger.Book).Coordinates);
            Assert.That(bells.TurnIn(order, actor, session.UserId), Is.True);
            Assert.That(ledger.Points, Is.EqualTo(2));
            order = ledger.Ideas.First(o => o.Kind.Cost == 1);
            Assert.That(bells.PostErrand(order), Is.True);
            Assert.That(bells.TakeErrand(order, actor, session.UserId), Is.True);
            Assert.That(ledger.Points, Is.EqualTo(1));
            var target = order.Sites[0];
            server.System<SharedMapSystem>().SetTile(target.EntityId,
                entities.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(target.EntityId), target, Tile.Empty);
        });
        await pair.RunTicksSync(timing.TickRate + 4);
        await server.WaitAssertion(() =>
        {
            Assert.That(ledger.Points, Is.EqualTo(2));
            Assert.That(ledger.Orders, Is.Empty);
            Assert.That(entities.AllEntities<TavernPostComponent>(), Is.Empty);
            bells.ReadTavern(actor, ledger.Book);
        });
        await pair.RunTicksSync(12);
        await client.WaitAssertion(() =>
        {
            var root = client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
            var window = root.Children.OfType<TavernWindow>().Single();
            var buttons = RescueProjectTest.Buttons(window.Contents).Select(b => b.Text).ToList();
            Assert.That(buttons.Count(label => label == Loc.GetString("tavern-action-Take")), Is.EqualTo(1));
            Assert.That(buttons, Does.Not.Contain(Loc.GetString("tavern-action-Post")));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task InnkeeperPostsThroughClientReturnsOnceAndAidsTheRoad()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var market = server.System<TradingSystem>();
        var proto = server.ResolveDependency<IPrototypeManager>();
        var timing = server.ResolveDependency<IGameTiming>();
        var session = server.PlayerMan.GetSessionById(client.Session!.UserId);
        EntityUid actor = default;
        TavernLedger ledger = null!;
        TavernOrder order = null!;
        EntityUid gear = default, purse = default;
        var transform = server.System<SharedTransformSystem>();
        LastBellsSystem.Blockade b = null!;
        await server.WaitAssertion(() =>
        {
            var ticker = server.System<GameTicker>();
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
            for (var x = -46; x <= 46; x++)
            for (var y = -46; y <= 46; y++)
                tiles.Add((new Vector2i(x, y), new Tile(1)));
            maps.SetTiles(grid.Owner, grid.Comp, tiles);
            var pos = new EntityCoordinates(grid.Owner, 0.5f, 0.5f);
            actor = entities.SpawnEntity("MobHuman", new EntityCoordinates(grid.Owner, 1.5f, 0.5f));
            var minds = server.System<MindSystem>();
            var mind = minds.CreateMind(null).Owner;
            minds.TransferTo(mind, actor);
            server.System<JobSystem>().MindAddJob(mind, "MedievalInnkeeper");
            server.PlayerMan.SetAttachedEntity(session, actor);
            b = bells.StartRoad(proto.Index<RoadCrisisPrototype>("K01"),
                new EntityCoordinates(grid.Owner, -35.5f, -0.5f), 1)!;
            entities.SpawnEntity("MedievalTavernBook", pos);
            entities.SpawnEntity("AreaMarkerTavern", new EntityCoordinates(grid.Owner, -2.5f, 0.5f));
            entities.SpawnEntity("AreaMarkerTavern", new EntityCoordinates(grid.Owner, -4.5f, 0.5f));
            bells.FindTaverns();
            ledger = bells.Taverns.Single();
            Assert.That(ledger.Ideas.Select(o => o.Kind.District).Distinct().Count(), Is.EqualTo(3));
            Assert.That(ledger.Ideas[0].Kind.ID, Is.EqualTo("T01"));
        });
        await pair.RunTicksSync(16);
        await server.WaitAssertion(() => bells.ReadTavern(actor, ledger.Book));
        await pair.RunTicksSync(14);

        async Task Press(string text, int times = 1)
        {
            Button button = null!;
            await client.WaitAssertion(() =>
            {
                var root = client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
                var window = root.Children.OfType<TavernWindow>().Single();
                button = RescueProjectTest.Buttons(window.Contents).First(x => x.Text == Loc.GetString("tavern-action-" + text));
                Assert.That(button.PixelSize.X, Is.Positive);
            });
            for (var i = 0; i < times; i++)
            {
                var point = button.PixelSize / 2;
                var screen = new ScreenCoordinates(button.GlobalPixelPosition + point, button.Window!.Id);
                foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
                    await client.DoGuiEvent(button, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state,
                        screen, default, point / button.UIScale, point));
            }
            await pair.RunTicksSync(timing.TickRate / 2 + 6);
        }

        await Press("Post", 2);
        await server.WaitAssertion(() =>
        {
            order = ledger.Orders.Single();
            Assert.That(ledger.Points, Is.EqualTo(4));
            Assert.That(ledger.Reserved, Is.EqualTo(1));
            gear = entities.SpawnEntity("MedievalBeeHoneyBandage", entities.GetComponent<TransformComponent>(actor).Coordinates);
            var hands = server.System<SharedHandsSystem>();
            Assert.That(hands.TryPickup(actor, gear), Is.True);
            Assert.That(bells.AttachGear(order, actor, gear), Is.True);
            Assert.That(bells.AttachGear(order, actor, gear), Is.False);
            Assert.That(hands.IsHolding(actor, gear), Is.False);
            purse = entities.SpawnEntity("MedievalRevent50", entities.GetComponent<TransformComponent>(actor).Coordinates);
            Assert.That(hands.TryPickup(actor, purse), Is.True);
        });
        await Press("Stake", 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(order.Stake, Is.EqualTo(15));
            Assert.That(entities.GetComponent<StackComponent>(purse).Count, Is.EqualTo(35));
        });
        await Press("Take", 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(order.Owner, Is.EqualTo(session.UserId));
            Assert.That(server.System<SharedHandsSystem>().IsHolding(actor, gear), Is.True);
            Assert.That(ledger.Points, Is.EqualTo(3));
            Assert.That(ledger.Reserved, Is.Zero);
            Assert.That(bells.TurnIn(order, actor, session.UserId), Is.False);
            Assert.That(entities.AllEntities<TavernPostComponent>(), Has.Length.EqualTo(3));
            var node = order.Nodes[0];
            transform.SetCoordinates(actor, entities.GetComponent<TransformComponent>(node).Coordinates);
            bells.ReadTavern(actor, node);
        });
        await pair.RunTicksSync(12);
        await Press("Inspect");
        await server.WaitAssertion(() =>
        {
            Assert.That(order.Puzzle.Seen, Is.EqualTo(1));
            void Visit(int index, TavernAction action)
            {
                var post = order.Nodes[index];
                transform.SetCoordinates(actor, entities.GetComponent<TransformComponent>(post).Coordinates);
                bells.UsePost(order, actor, post, session.UserId, action);
            }
            Visit(1, TavernAction.Inspect);
            var lost = order.Nodes[2];
            entities.DeleteEntity(lost);
        });
        await pair.RunTicksSync(timing.TickRate + 3);
        await server.WaitAssertion(() =>
        {
            Assert.That(order.Puzzle.Seen, Is.EqualTo(3));
            Assert.That(entities.EntityExists(order.Nodes[2]), Is.True);
            foreach (var i in new[] { 2, order.Puzzle.Answer })
            {
                var post = order.Nodes[i];
                transform.SetCoordinates(actor, entities.GetComponent<TransformComponent>(post).Coordinates);
                bells.UsePost(order, actor, post, session.UserId,
                    order.Puzzle.Seen == 7 ? TavernAction.Select : TavernAction.Inspect);
            }
            Assert.That(order.Returning, Is.True);
            Assert.That(bells.TurnIn(order, actor, session.UserId), Is.False);
            transform.SetCoordinates(actor, entities.GetComponent<TransformComponent>(ledger.Book).Coordinates);
            bells.ReadTavern(actor, ledger.Book);
        });
        await pair.RunTicksSync(12);
        await Press("Return", 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.TurnIn(order, actor, session.UserId), Is.False);
            Assert.That(ledger.Points, Is.EqualTo(3));
            Assert.That(ledger.Completed, Has.Count.EqualTo(1));
            Assert.That(order.Stake, Is.Zero);
            Assert.That(entities.GetComponent<StackComponent>(purse).Count, Is.EqualTo(50));
            Assert.That(ledger.Orders, Is.Empty);
            Assert.That(b.Warning, Is.EqualTo(30));
            Assert.That(market.RoadMarket!.RoadRates, Is.Not.Empty);
            bells.EndRoad(b, true);
            bells.EndRoad(b, true);
            Assert.That(ledger.Points, Is.EqualTo(5));
        });
        await pair.CleanReturnAsync();
    }
}
