using System.Linq;
using System.Numerics;
using Content.Client.Imperial.Medieval.LastBells;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Verbs;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests.Imperial.Medieval.RescueTestTools;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class VotiveCargoTest
{
    [Test]
    public async Task ParcelMustArriveAndReplacementCannotPayTwice()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var hands = server.System<SharedHandsSystem>();
        var transform = server.System<SharedTransformSystem>();
        var rate = server.ResolveDependency<IGameTiming>().TickRate;
        var (actor, p, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        LastBellsSystem.Pilgrim pilgrim = null!;
        LastBellsSystem.Project destination = null!;
        var start = p.Center.Offset(-Vector2.UnitY * 3);
        var end = start.Offset(Vector2.UnitX * 24);
        var original = EntityUid.Invalid;
        var coins = EntityUid.Invalid;
        var parcel = EntityUid.Invalid;
        var cart = EntityUid.Invalid;
        var bread = EntityUid.Invalid;

        await server.WaitAssertion(() =>
        {
            transform.SetCoordinates(actor, start);
            pilgrim = bells.Swear(actor, Patron.Kreza)!;
            coins = entities.SpawnEntity("MedievalRevent", start);
            server.System<SharedStackSystem>().SetCount(coins, 4);
            Assert.That(hands.TryPickup(actor, coins), Is.True);
            entities.SpawnEntity("MedievalNineShrine", start.Offset(Vector2.UnitX * 12));
            Assert.That(bells.DoDeed(pilgrim, p.Shrine), Is.False);
            Assert.That(entities.GetComponent<StackComponent>(coins).Count, Is.EqualTo(4));
            destination = bells.PlaceProject(RescueKind.Ark, p.Center.Offset(Vector2.UnitX * 24), new Random(2));
        });
        await Visit(p.Shrine);
        await Press("nine-act");
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            original = pilgrim.Load!.Item;
            Assert.That(entities.HasComponent<VotiveLoadComponent>(original), Is.True);
            Assert.That(entities.GetComponent<StackComponent>(coins).Count, Is.EqualTo(2));
            Assert.That(bells.Reissue(pilgrim, p.Shrine), Is.False);
            entities.DeleteEntity(original);
        });
        await pair.RunTicksSync(rate * 2);
        await Press("nine-reissue");
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            parcel = pilgrim.Load!.Item;
            Assert.That(parcel, Is.Not.EqualTo(original));
            Assert.That(entities.GetComponent<StackComponent>(coins).Count, Is.EqualTo(2));
            if (hands.IsHolding(actor, parcel))
                Assert.That(hands.TryDrop(actor, parcel), Is.True);
            transform.SetCoordinates(actor, end);
            Assert.That(bells.DoDeed(pilgrim, destination.Shrine), Is.False);
            var imitation = entities.SpawnEntity("MedievalKrezaParcel", end);
            Assert.That(bells.DoDeed(pilgrim, destination.Shrine), Is.False);
            entities.DeleteEntity(imitation);
            cart = entities.SpawnEntity("MedievalCart", end.Offset(Vector2.UnitX));
            bread = entities.SpawnEntity("MedievalFoodBreadBerry", end);
            var storage = server.System<SharedStorageSystem>();
            Assert.That(storage.Insert(cart, bread, out _), Is.True);
            Assert.That(storage.Insert(cart, parcel, out _), Is.True);
        });
        await Visit(destination.Shrine);
        await pair.Client.WaitAssertion(() =>
        {
            var window = pair.Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<ShrineWindow>().Single();
            Assert.That(window.Delivery!.Ready, Is.True);
            Assert.That(window.Delivery.Nearby, Is.True);
        });

        await Press("nine-load-finish");
        await server.WaitAssertion(() => transform.SetCoordinates(cart, end.Offset(Vector2.UnitX * 8)));
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            Assert.That(pilgrim.Stage, Is.Zero);
            Assert.That(destination.Supplies, Is.Zero);
            transform.SetCoordinates(cart, end.Offset(Vector2.UnitX));
        });
        await pair.RunTicksSync(rate * 2);
        await Press("nine-load-finish");
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            Assert.That(pilgrim.Stage, Is.EqualTo(1));
            Assert.That(pilgrim.Load, Is.Null);
            Assert.That(entities.EntityExists(parcel), Is.False);
            Assert.That(entities.GetComponent<StorageComponent>(cart).StoredItems.Keys.Single(), Is.EqualTo(bread));
            Assert.That(destination.Supplies, Is.EqualTo(1));
            Assert.That(bells.DoDeed(pilgrim, destination.Shrine), Is.False);
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("nine-convoy-summary",
                ("parcels", 1), ("litters", 0), ("patients", 0), ("decoys", 0))));

            // A companion may carry a new parcel, but the project subsidy is once per account.
            Assert.That(bells.Swear(actor, Patron.Terra), Is.Not.Null);
            var again = bells.Swear(actor, Patron.Kreza)!;
            transform.SetCoordinates(actor, start);
            Assert.That(bells.DoDeed(again, p.Shrine), Is.True);
            var second = again.Load!.Item;
            if (hands.IsHolding(actor, second))
                Assert.That(hands.TryDrop(actor, second), Is.True);
            var courier = Survivor(pair, start);
            Assert.That(hands.TryPickup(courier, second), Is.True);
            transform.SetCoordinates(actor, end);
            Assert.That(bells.DoDeed(again, destination.Shrine), Is.False);
            transform.SetCoordinates(courier, end.Offset(Vector2.UnitY));
            Assert.That(bells.DoDeed(again, destination.Shrine), Is.True);
            Assert.That(destination.Supplies, Is.EqualTo(1));
            Assert.That(again.Stage, Is.EqualTo(1));
            Assert.That(entities.IsQueuedForDeletion(second), Is.True);
        });
        await pair.CleanReturnAsync();

        async Task Visit(EntityUid site)
        {
            await pair.RunTicksSync(16);
            await server.WaitAssertion(() => server.System<SharedInteractionSystem>().UserInteraction(actor,
                entities.GetComponent<TransformComponent>(site).Coordinates, site));
            await pair.RunTicksSync(15);
        }

        Task Press(string label) => DivineElectionTest.PressShrine(pair, label);
    }

    [Test]
    public async Task WeightFollowsTheActualCarrierAndDisappearsWhenTheVowEnds()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var pulling = server.System<PullingSystem>();
        var interaction = server.System<SharedInteractionSystem>();
        var (actor, p, _) = await StoryTestSettlement.Create(pair, RescueKind.Ark);
        var start = p.Center.Offset(-Vector2.UnitY * 3);
        var load = EntityUid.Invalid;
        var helper = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            server.System<SharedTransformSystem>().SetCoordinates(actor, start);
            helper = Survivor(pair, start.Offset(Vector2.UnitX));
            entities.SpawnEntity("MedievalNineShrine", start.Offset(20 * Vector2.UnitX));
            var pilgrim = bells.Swear(actor, Patron.Soma)!;
            pilgrim.Stage = 2;
            Assert.That(bells.DoDeed(pilgrim, p.Shrine), Is.True);
            load = pilgrim.Load!.Item;
        });
        await pair.RunTicksSync(16);
        var normal = 0f;
        await server.WaitAssertion(() =>
        {
            var speed = entities.GetComponent<MovementSpeedModifierComponent>(actor);
            normal = speed.CurrentWalkSpeed;
            interaction.UserInteraction(actor, entities.GetComponent<TransformComponent>(load).Coordinates, load);
            Assert.That(entities.GetComponent<PullerComponent>(actor).Pulling, Is.EqualTo(load));
            Assert.That(speed.CurrentWalkSpeed, Is.EqualTo(normal * 0.65f).Within(0.01));
        });
        await pair.RunTicksSync(24);
        await server.WaitAssertion(() => interaction.UserInteraction(actor, start, p.Shrine));
        await pair.RunTicksSync(24);
        await pair.Client.WaitAssertion(() =>
        {
            var window = pair.Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<ShrineWindow>().Single();
            Assert.That(window.Delivery!.Nearby, Is.True);
        });
        await server.WaitAssertion(() =>
        {
            var speed = entities.GetComponent<MovementSpeedModifierComponent>(actor);
            interaction.UserInteraction(actor, entities.GetComponent<TransformComponent>(load).Coordinates, load);
            Assert.That(entities.GetComponent<PullerComponent>(actor).Pulling, Is.Null);
            Assert.That(speed.CurrentWalkSpeed, Is.EqualTo(normal).Within(0.01));
            var other = entities.GetComponent<MovementSpeedModifierComponent>(helper);
            var unburdened = other.CurrentWalkSpeed;
            Assert.That(pulling.TryStartPull(helper, load), Is.True);
            Assert.That(other.CurrentWalkSpeed, Is.EqualTo(unburdened * 0.65f).Within(0.01));
            Assert.That(bells.Swear(actor, Patron.Magnus), Is.Not.Null);
            Assert.That(other.CurrentWalkSpeed, Is.EqualTo(unburdened).Within(0.01));
            Assert.That(entities.GetComponent<PullerComponent>(helper).Pulling, Is.Null);
            Assert.That(entities.IsQueuedForDeletion(load), Is.True);
        });
        await pair.RunTicksSync(12);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EscortNeedsActualDangerAndKeepsThePatientAfterTreatment()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var (actor, p, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        await server.WaitAssertion(() =>
        {
            var end = p.Center.Offset(-Vector2.UnitY * 3);
            var start = end.Offset(-20 * Vector2.UnitX);
            var transform = server.System<SharedTransformSystem>();
            transform.SetCoordinates(actor, start);
            var patient = Survivor(pair, start.Offset(Vector2.UnitX));
            var pilgrim = bells.Swear(actor, Patron.Soma)!;
            pilgrim.Stage = 2;
            server.System<MobStateSystem>().ChangeMobState(patient, MobState.Critical);
            var pulling = server.System<PullingSystem>();
            Assert.That(pulling.TryStartPull(actor, patient), Is.True);
            Assert.That(bells.BeginEscort(pilgrim, patient), Is.False);
            var attacker = entities.SpawnEntity("MobHuman", start.Offset(Vector2.UnitY * 3));
            entities.EnsureComponent<RoadThreatComponent>(attacker);
            pilgrim.DeliveredPatient = patient;
            Assert.That(bells.BeginEscort(pilgrim, patient), Is.False);
            pilgrim.DeliveredPatient = default;
            Assert.That(bells.BeginEscort(pilgrim, patient), Is.True);
            Assert.That(pilgrim.Load!.Escort, Is.True);
            Assert.That(pulling.TryStopPull(patient, entities.GetComponent<PullableComponent>(patient)), Is.True);
            transform.SetCoordinates(actor, end);
            Assert.That(bells.DoDeed(pilgrim, p.Shrine), Is.False);
            server.System<MobStateSystem>().ChangeMobState(patient, MobState.Alive);
            transform.SetCoordinates(patient, end.Offset(Vector2.UnitX));
            Assert.That(bells.DoDeed(pilgrim, p.Shrine), Is.True);
            Assert.That(pilgrim.Vow.Passed, Is.True);
            Assert.That(entities.IsQueuedForDeletion(patient), Is.False);
            Assert.That(entities.EntityExists(patient), Is.True);
            Assert.That(p.Expansion, Is.EqualTo(1));
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("nine-convoy-summary",
                ("parcels", 0), ("litters", 0), ("patients", 1), ("decoys", 0))));
        });
        await pair.RunTicksSync(16);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DecoyRequiresAStopOnTheRoadAndSlowsOnlyMarkedEnemiesOnce()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var rate = server.ResolveDependency<IGameTiming>().TickRate;
        var (actor, p, _) = await StoryTestSettlement.Create(pair, RescueKind.Sun);
        var start = p.Center.Offset(-Vector2.UnitY * 3);
        var midway = start.Offset(Vector2.UnitX * 9);
        var end = start.Offset(Vector2.UnitX * 18);
        var target = EntityUid.Invalid;
        var load = EntityUid.Invalid;
        var threat = EntityUid.Invalid;
        var passer = EntityUid.Invalid;
        var normal = 0f;
        LastBellsSystem.Pilgrim pilgrim = null!;
        await server.WaitAssertion(() =>
        {
            var transform = server.System<SharedTransformSystem>();
            transform.SetCoordinates(actor, start);
            target = entities.SpawnEntity("MedievalNineShrine", end);
            var bait = entities.SpawnEntity("MedievalFoodBreadRye", start);
            Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, bait), Is.True);
            pilgrim = bells.Swear(actor, Patron.Zaigo)!;
            pilgrim.Stage = 2;
            Assert.That(bells.DoDeed(pilgrim, p.Shrine), Is.True);
            load = pilgrim.Load!.Item;
            Bait()!.Act!();
            Assert.That(pilgrim.Load.Working, Is.False);
            transform.SetCoordinates(actor, end);
            transform.SetCoordinates(load, end);
            Assert.That(bells.DoDeed(pilgrim, target), Is.False);
            transform.SetCoordinates(actor, midway);
            transform.SetCoordinates(load, midway.Offset(Vector2.UnitX));
            threat = entities.SpawnEntity("MobHuman", midway.Offset(4 * Vector2.UnitX));
            entities.EnsureComponent<LastBellThreatComponent>(threat);
            normal = entities.GetComponent<MovementSpeedModifierComponent>(threat).CurrentWalkSpeed;
            passer = entities.SpawnEntity("MobHuman", midway.Offset(3 * Vector2.UnitY));
        });
        await pair.RunTicksSync(16);
        await server.WaitAssertion(() =>
        {
            Bait()!.Act!();
            Assert.That(pilgrim.Load!.Working, Is.True);
        });
        await pair.RunTicksSync(rate * 5);
        await server.WaitAssertion(() =>
        {
            Assert.That(pilgrim.Load!.Lured, Is.True);
            Assert.That(Bait(), Is.Null);
            Assert.That(entities.HasComponent<VotiveDistractionComponent>(passer), Is.False);
            Assert.That(entities.HasComponent<VotiveDistractionComponent>(actor), Is.False);
            Assert.That(entities.HasComponent<VotiveDistractionComponent>(threat), Is.True);
            Assert.That(entities.GetComponent<MovementSpeedModifierComponent>(threat).CurrentWalkSpeed,
                Is.EqualTo(normal * 0.5f).Within(0.01));
            var transform = server.System<SharedTransformSystem>();
            transform.SetCoordinates(actor, end);
            Assert.That(bells.DoDeed(pilgrim, target), Is.False);
            transform.SetCoordinates(load, end);
            Assert.That(bells.DoDeed(pilgrim, target), Is.True);
            Assert.That(pilgrim.Vow.Passed, Is.True);
        });
        await pair.RunTicksSync(rate * 21);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.HasComponent<VotiveDistractionComponent>(threat), Is.False);
            Assert.That(entities.GetComponent<MovementSpeedModifierComponent>(threat).CurrentWalkSpeed,
                Is.EqualTo(normal).Within(0.01));
            Assert.That(entities.EntityExists(load), Is.False);
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("nine-convoy-summary",
                ("parcels", 0), ("litters", 0), ("patients", 0), ("decoys", 1))));
        });
        await pair.CleanReturnAsync();

        AlternativeVerb? Bait()
        {
            var verbs = new GetVerbsEvent<AlternativeVerb>(actor, load, null, null, true, true, true, []);
            entities.EventBus.RaiseLocalEvent(load, verbs);
            return verbs.Verbs.SingleOrDefault(v => v.Text == Loc.GetString("nine-decoy-lay"));
        }
    }
}
