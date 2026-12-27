using System.Linq;
using System.Numerics;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Server.MagicBarrier;
using Content.Server.RoundEnd;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests.Imperial.Medieval.RescueTestTools;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class GateAndGroveTest
{
    [Test]
    public async Task ProbeCoilAndTwoCrossingsPreservePeopleAndCartContents()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var (actor, p, ward) = await StoryTestSettlement.Create(pair, RescueKind.Gate);
        var board = new Board(pair, actor);
        var user = pair.Client.Session!.UserId;
        var side = 0;
        var cart = EntityUid.Invalid;
        var load = EntityUid.Invalid;
        var first = -1;
        await server.WaitAssertion(() =>
        {
            Tested(p);
            p.Tested = false;
            Assert.That(Work(1, RescueAction.Trial), Is.True);
            side = 2 - p.Fault;
            Assert.That(Work(p.Fault, RescueAction.Probe), Is.False);
            Assert.That(Work(p.Fault, RescueAction.Star), Is.False);
        });
        await board.Open(p.Boards[side]);
        await board.Press("rescue-action-probe");
        await pair.RunTicksSync(timing.TickRate * 4);
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Gate.Probed, Is.True);
            Assert.That(p.LitStation, Is.EqualTo(p.Fault));
            Assert.That(entities.EntityExists(p.GuideLight), Is.True);
            Assert.That(p.Gate.FreightSide, Is.EqualTo(side));
            Assert.That(Work(p.Fault, (RescueAction) ((int) RescueAction.Star + p.Reading)), Is.True);
            var ingot = entities.SpawnEntity("MedievalIronIngot", p.At(side));
            server.System<SharedStackSystem>().SetCount(ingot, 2);
            Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, ingot), Is.True);
            Assert.That(Work(1, RescueAction.WindCoil), Is.True);
            Assert.That(Work(1, RescueAction.WindCoil), Is.False);
            Assert.That(entities.GetComponent<StackComponent>(ingot).Count, Is.EqualTo(1));
            entities.DeleteEntity(ingot);
            Assert.That(Work(1, RescueAction.Second), Is.True);
            Assert.That(Work(1, RescueAction.Launch), Is.True);
            Assert.That(Work(1, RescueAction.Signal), Is.False);
            entities.EventBus.RaiseEvent(EventSource.Local, new MagicBarrierFallenEvent(ward));
            first = p.Pattern[0];
            Assert.That(Work(first, RescueAction.Signal), Is.True);
            Assert.That(Work(p.Pattern[2], RescueAction.Signal), Is.True);
            Assert.That(p.Step, Is.EqualTo(1));
            Assert.That(p.Reinforced, Is.False);
            p.Deadline = TimeSpan.FromSeconds(-1);
            Assert.That(Work(p.Pattern[1], RescueAction.Signal), Is.False);
            bells.TickRescue(p);
            Assert.That(p.Step, Is.Zero);
            Assert.That(p.Trips, Is.Zero);
            p.Reinforced = true;
            Assert.That(Work(first, RescueAction.Signal), Is.True);
            p.Deadline = TimeSpan.FromSeconds(-1);
            bells.TickRescue(p);
            Assert.That(p.Step, Is.EqualTo(1));
            Assert.That(p.Deadline, Is.EqualTo(timing.CurTime + TimeSpan.FromSeconds(35)));
            Assert.That(p.Reinforced, Is.False);
            p.Deadline = TimeSpan.FromSeconds(-1);
            bells.TickRescue(p);
            Assert.That(p.Step, Is.Zero);
        });

        await board.Open(p.Boards[first]);
        await board.Inspect(chart =>
        {
            Assert.That(chart.Gate!.First, Is.EqualTo(first));
            Assert.That(chart.Gate.Station, Is.EqualTo(first));
            Assert.That(chart.Gate.FreightSide, Is.EqualTo(side));
        });
        await board.Press("rescue-action-signal");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Step, Is.EqualTo(1));
            Assert.That(Work(p.Pattern[1], RescueAction.Signal), Is.True);
            Assert.That(Work(p.Pattern[2], RescueAction.Signal), Is.True);
            Assert.That(Work(side, RescueAction.Ground), Is.False);
            Assert.That(Work(side, RescueAction.SendCart), Is.False);
            Assert.That(p.Deadline, Is.EqualTo(timing.CurTime + TimeSpan.FromSeconds(30)));
        });

        await board.Open(p.Boards[2 - side]);
        await board.Press("rescue-action-ground");
        await pair.RunTicksSync(timing.TickRate * 5);
        await board.Open(p.Boards[side]);
        await board.Inspect(chart => Assert.That(chart.Gate!.Grounded, Is.True));
        await server.WaitAssertion(() =>
        {
            var at = p.At(side).Offset(Vector2.UnitX);
            cart = entities.SpawnEntity("MedievalCart", at);
        });
        // The cart must already be replicated when a player starts pulling it.
        await pair.RunTicksSync(12);
        await server.WaitAssertion(() =>
        {
            var at = p.At(side).Offset(Vector2.UnitX);
            Assert.That(server.System<PullingSystem>().TryStartPull(actor, cart), Is.True);
            Assert.That(Work(side, RescueAction.SendCart), Is.False);
            load = entities.SpawnEntity("MedievalFoodBreadBerry", at);
            Assert.That(server.System<SharedStorageSystem>().Insert(cart, load, out _), Is.True);
            Assert.That(Work(2 - side, RescueAction.SendCart), Is.False);
            var hidden = entities.SpawnEntity("MobHuman", new EntityCoordinates(load, Vector2.Zero));
            Assert.That(Work(side, RescueAction.SendCart), Is.False);
            entities.DeleteEntity(hidden);
        });
        await pair.RunTicksSync(timing.TickRate * 2);
        await board.Press("rescue-action-sendcart");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Gate.Carts, Is.EqualTo(1));
            Assert.That(p.LitStation, Is.EqualTo(-1));
            Assert.That(p.Gate.Sent, Is.True);
            Assert.That(p.FreeSeats, Is.EqualTo(1));
            Assert.That(p.Passengers, Is.Empty);
            Assert.That(entities.GetComponent<StorageComponent>(cart).StoredItems.ContainsKey(load), Is.True);
            Assert.That(entities.GetComponent<TransformComponent>(cart).GridUid, Is.Not.EqualTo(p.Center.EntityId));
            Assert.That(entities.GetComponent<TransformComponent>(actor).GridUid, Is.EqualTo(p.Center.EntityId));
            Assert.That(Work(side, RescueAction.SendCart), Is.False);
            p.Deadline = TimeSpan.FromSeconds(-1);
            bells.TickRescue(p);
            Assert.That(p.Next, Is.EqualTo(timing.CurTime + TimeSpan.FromSeconds(12)));
            Assert.That(p.Gate.FreightSide, Is.EqualTo(2 - side));
            Assert.That(p.Gate.Sent || p.Gate.Grounded, Is.False);
            Assert.That(p.Pattern, Is.EquivalentTo(new[] { 0, 1, 2 }));
            Assert.That(p.Pattern[0], Is.Not.EqualTo(first));
            Assert.That(Work(p.Pattern[0], RescueAction.Signal), Is.False);
            p.Next = default;
            foreach (var station in p.Pattern)
                Assert.That(Work(station, RescueAction.Signal), Is.True);
            server.System<SharedTransformSystem>().SetCoordinates(actor, p.Center);
            Assert.That(Work(1, RescueAction.Enter), Is.True);
            Assert.That(entities.GetComponent<TransformComponent>(actor).GridUid,
                Is.EqualTo(entities.GetComponent<TransformComponent>(cart).GridUid));
            p.Deadline = TimeSpan.FromSeconds(-1);
            bells.TickRescue(p);
            Assert.That(p.Next, Is.EqualTo(timing.CurTime + TimeSpan.FromSeconds(60)));
            Assert.That(p.Passengers.Count, Is.EqualTo(1));
            Assert.That(Summary(pair), Does.Contain(entities.GetComponent<MetaDataComponent>(load).EntityName));
            Assert.That(server.System<RoundEndSystem>().IsRoundEndRequested(), Is.False);
        });
        await pair.CleanReturnAsync();

        bool Work(int post, RescueAction action) => bells.ApplyWork(p, post, actor, action, user);
    }

    [Test]
    public async Task WitnessOpensInnerRingThenTheTableFeedsEachResidentOnlyOnce()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var rate = server.ResolveDependency<IGameTiming>().TickRate;
        var (actor, p, ward) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        var board = new Board(pair, actor);
        var user = pair.Client.Session!.UserId;
        await server.WaitAssertion(() =>
        {
            Tested(p);
            var stone = entities.SpawnEntity("MedievalStone", p.Center);
            server.System<SharedStackSystem>().SetCount(stone, 2);
            Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, stone), Is.True);
            Assert.That(Work(1, RescueAction.First), Is.True);
            Assert.That(Work(1, RescueAction.First), Is.False);
            Assert.That(Work(1, RescueAction.Launch), Is.False);
            Assert.That(Work(2, RescueAction.WitnessStone), Is.False);
            Assert.That(Work(0, RescueAction.WitnessRelic), Is.False);
            Assert.That(entities.GetComponent<StackComponent>(stone).Count, Is.EqualTo(1));
            entities.DeleteEntity(stone);
        });
        await board.Open(p.Boards[0]);
        await board.Inspect(chart =>
        {
            Assert.That(chart.Grove!.West, Is.Zero);
            Assert.That(chart.Grove.WestLit, Is.False);
            Assert.That(chart.Grove.East, Is.EqualTo(-1));
        });
        await board.Press("rescue-action-witnessstone");
        await pair.RunTicksSync(rate * 7);
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Grove.Seals, Is.EqualTo(1));
            Assert.That(p.LitStation, Is.EqualTo(1));
            Assert.That(p.Reserve, Is.EqualTo(2));
            Assert.That(Work(0, RescueAction.WitnessStone), Is.False);
            entities.EventBus.RaiseEvent(EventSource.Local, new MagicBarrierFallenEvent(ward));
        });
        await board.Open(p.Boards[1]);
        await board.Press("rescue-grove-light");
        await pair.RunTicksSync(rate * 7);
        await board.Inspect(chart =>
        {
            Assert.That(chart.Grove!.Sheltered, Is.True);
            Assert.That(chart.Grove.Capacity, Is.EqualTo(3));
        });
        await board.Open(p.Boards[2]);
        await pair.RunTicksSync(rate * 2);
        await board.Inspect(chart => Assert.That(chart.Grove!.Sheltered, Is.False));
        await server.WaitAssertion(() =>
        {
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("rescue-total", ("count", 0))));
            var meal = entities.SpawnEntity("MedievalFoodBreadRye", p.At(2));
            Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, meal), Is.True);
            Assert.That(Work(2, RescueAction.Second), Is.False);
            Assert.That(Work(1, RescueAction.Second), Is.True);
            Assert.That(Work(0, RescueAction.WitnessTable), Is.False);
            Assert.That(Work(1, RescueAction.Launch), Is.False);
        });
        await pair.RunTicksSync(rate * 2);
        await board.Press("rescue-action-witnesstable");
        await pair.RunTicksSync(rate * 8);
        await board.Inspect(chart =>
        {
            Assert.That(chart.Grove!.EastLit && chart.Grove.WestLit, Is.True);
            Assert.That(chart.Grove.Sheltered, Is.True);
            Assert.That(chart.Grove.Residents, Is.EqualTo(1));
        });
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Grove.Treated.Single(), Is.EqualTo(user));
            Assert.That(p.LitStation, Is.EqualTo(-1));
            Assert.That(Work(2, RescueAction.WitnessTable), Is.False);
            server.System<SharedTransformSystem>().SetCoordinates(actor, p.Center.Offset(Vector2.UnitX * 8));
        });
        await pair.RunTicksSync(rate * 2);
        await board.Open(p.Boards[1]);
        await pair.RunTicksSync(rate * 2);
        await server.WaitAssertion(() =>
        {
            var packs = entities.EntityQuery<StackComponent>().Where(s => s.StackTypeId == "MedievalBeeHoneyBandage");
            Assert.That(packs.Single().Count, Is.EqualTo(1));
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("rescue-grove-result", ("seals", 2),
                ("treated", 1), ("saved", 1))));
            Assert.That(server.System<RoundEndSystem>().IsRoundEndRequested(), Is.False);
        });
        await pair.CleanReturnAsync();

        bool Work(int post, RescueAction action) => bells.ApplyWork(p, post, actor, action, user);
    }

    [Test]
    public async Task AnotherWitnessCanFinishAnAbsentDonorsPledgeWithoutTakingAnotherOffering()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var (actor, p, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        var user = pair.Client.Session!.UserId;
        await server.WaitAssertion(() =>
        {
            Tested(p);
            var donor = Survivor(pair, p.Center);
            Assert.That(server.System<Content.Server.Mind.MindSystem>().TryGetMind(donor, out _, out var mind), Is.True);
            var donorId = mind!.UserId ?? mind.OriginalOwnerUserId!.Value;
            var held = entities.SpawnEntity("MedievalFoodBreadRye", p.Center);
            Assert.That(server.System<SharedHandsSystem>().TryPickup(donor, held), Is.True);
            Assert.That(bells.ApplyWork(p, 1, donor, RescueAction.Second, donorId), Is.True);
            Assert.That(bells.ApplyWork(p, 0, donor, RescueAction.WitnessTable, donorId), Is.False);
            server.System<SharedTransformSystem>().SetCoordinates(donor, p.Center.Offset(15 * Vector2.UnitX));
            Assert.That(bells.ApplyWork(p, 0, actor, RescueAction.WitnessTable, user), Is.True);
            Assert.That(bells.ApplyWork(p, 0, actor, RescueAction.WitnessTable, user), Is.False);
            var gift = p.Grove.Gifts.Single();
            Assert.That(gift.Account, Is.EqualTo(donorId));
            Assert.That(gift.Witness, Is.EqualTo(entities.GetComponent<MetaDataComponent>(actor).EntityName));
            Assert.That(bells.ApplyWork(p, 1, actor, RescueAction.Launch, user), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SacrificedRelicProtectsApproachWithoutClaimingAPlaceOutsideTheRing()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var (actor, p, ward) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        var user = pair.Client.Session!.UserId;
        var board = new Board(pair, actor);
        var relic = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            Tested(p);
            relic = entities.SpawnEntity("TestSwordArtifact", p.Center);
            Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, relic), Is.True);
        });
        await board.Open(p.Boards[1]);
        await board.Press("rescue-grove-third");
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.EntityExists(relic), Is.False);
            Assert.That(bells.ApplyWork(p, 0, actor, RescueAction.WitnessRelic, user), Is.True);
            Assert.That(bells.ApplyWork(p, 1, actor, RescueAction.Launch, user), Is.True);
            entities.EventBus.RaiseEvent(EventSource.Local, new MagicBarrierFallenEvent(ward));
            var transform = server.System<SharedTransformSystem>();
            transform.SetCoordinates(actor, p.Center.Offset(Vector2.UnitX * 12));
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("rescue-total", ("count", 0))));
            Assert.That(bells.Shielded(actor, Disaster.Ash), Is.True);
            transform.SetCoordinates(actor, p.Center.Offset(Vector2.UnitX * 13));
            Assert.That(bells.Shielded(actor, Disaster.Ash), Is.False);
        });
        // Allow the client to leave the altar and the shelter tracker to process the move.
        await pair.RunTicksSync(server.ResolveDependency<IGameTiming>().TickRate * 2);
        await board.Open(p.Boards[1]);
        await pair.RunTicksSync(server.ResolveDependency<IGameTiming>().TickRate * 2);
        await board.Inspect(chart =>
        {
            Assert.That(chart.Grove!.WestLit, Is.True);
            Assert.That(chart.Grove.EastLit, Is.False);
            Assert.That(chart.Grove.Sheltered, Is.True);
            Assert.That(chart.Grove.Residents, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }
}
