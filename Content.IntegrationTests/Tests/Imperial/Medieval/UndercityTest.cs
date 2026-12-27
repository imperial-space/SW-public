using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.Imperial.Medieval.LastBells;
using Content.Server.Atmos.EntitySystems;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Server.MagicBarrier;
using Content.Server.RoundEnd;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Physics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using static Content.Server.Imperial.Medieval.LastBells.LastBellsSystem;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class UndercityTest
{
    [Test]
    public async Task LiftPressureAndRyeShareOneShelterAcrossBothMaps()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var entities = server.EntMan;
        var user = client.Session!.UserId;
        var bells = server.System<LastBellsSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var transform = server.System<SharedTransformSystem>();
        var (actor, p, ward) = await StoryTestSettlement.Create(pair, RescueKind.City);
        CityHall hall = null!;
        EntityUid seeds = default;
        await server.WaitAssertion(() =>
        {
            Ready(p);
            Assert.That(Work(1, RescueAction.Launch), Is.True);
            Assert.That(Work(1, RescueAction.Descend), Is.False);
            Assert.That(p.Hall, Is.Null);
            entities.EventBus.RaiseEvent(EventSource.Local, new MagicBarrierFallenEvent(ward));
        });
        await pair.RunTicksSync(timing.TickRate * 2);
        await Click(p.Parts[1], "rescue-action-descend");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Hall, Is.Not.Null);
            hall = p.Hall!;
            Assert.That(Grid(actor), Is.EqualTo(hall.Grid));
            Assert.That(entities.HasComponent<EvacuatedPassengerComponent>(actor), Is.False);
            Assert.That(Work(1, RescueAction.Descend), Is.False);
            Assert.That(Work(CityWest, RescueAction.Maintain), Is.False);
            Assert.That(Work(CityPlot, RescueAction.Sift), Is.False);
            Assert.That(Results(), Does.Contain(Loc.GetString("rescue-total", ("count", 1))));
            var route = bells.RoutesFrom(actor).To(p.Center.ToMap(entities, transform));
            Assert.That(route?.Method, Is.EqualTo(RescueRoutes.PassageMethod.CityLift));
            var map = entities.GetComponent<TransformComponent>(actor).MapUid!.Value;
            Assert.That(entities.GetComponent<GravityComponent>(map).Enabled, Is.True);
            var mix = server.System<AtmosphereSystem>().GetTileMixture(actor);
            Assert.That(mix, Is.Not.Null);
            Assert.That(mix!.GetMoles(Gas.Oxygen), Is.GreaterThan(20));
            Assert.That(mix.Pressure, Is.GreaterThan(90));
            var turf = server.System<TurfSystem>();
            var floor = new HashSet<Vector2i>();
            var queue = new Queue<Vector2i>();
            Vector2i[] directions = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];
            queue.Enqueue(default);
            while (queue.TryDequeue(out var tile))
            {
                if (floor.Contains(tile) || !turf.TryGetTileRef(hall.At(tile), out var t) || t.Value.Tile.IsEmpty ||
                    turf.IsTileBlocked(t.Value, CollisionGroup.MobMask))
                    continue;
                floor.Add(tile);
                foreach (var direction in directions)
                    queue.Enqueue(tile + direction);
            }
            Assert.That(floor.Count, Is.EqualTo(string.Concat(UndercityPlan.Rows).Count(c => c != '-')));
            Assert.That(hall.Locations.Distinct().Count(), Is.EqualTo(4));
            Assert.That(hall.Locations.All(floor.Contains), Is.True);
            Assert.That(hall.Markers.Count, Is.EqualTo(6));
            transform.SetCoordinates(actor, hall.At(CityPlot));
            Assert.That(Work(CityPlot, RescueAction.Sow), Is.False);
            seeds = entities.SpawnEntity("MedievalRyeSeeds", hall.At(CityPlot));
            Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, seeds), Is.True);
        });
        await Click(hall.Board(CityPlot), "rescue-action-sow");
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.EntityExists(seeds), Is.False);
            Assert.That(p.Crop, Is.EqualTo(Sowing.Planted));
            Assert.That(Work(CityPlot, RescueAction.Sift), Is.False);
            Assert.That(p.ExtraSeats, Is.Zero);
            transform.SetCoordinates(actor, hall.At(CityEast));
            p.Next = default;
            bells.TickRescue(p);
            Assert.That(p.Missed, Is.EqualTo(1));
            Assert.That(Results(), Does.Contain(Loc.GetString("rescue-total", ("count", 0))));
            Assert.That(Work(CityEast, RescueAction.Maintain), Is.False);
            transform.SetCoordinates(actor, hall.At(CityLift));
            Assert.That(Results(), Does.Contain(Loc.GetString("rescue-total", ("count", 1))));
            transform.SetCoordinates(actor, hall.At(CityWest));
        });
        await pair.RunTicksSync(timing.TickRate + 1);
        await Click(hall.Board(CityWest), "rescue-city-vent");
        await pair.RunTicksSync(timing.TickRate * 5);
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Missed, Is.Zero);
            Assert.That(p.Crop, Is.EqualTo(Sowing.Planted));
            Assert.That(Results(), Does.Contain(Loc.GetString("rescue-total", ("count", 1))));
            transform.SetCoordinates(actor, hall.At(CityEast));
            Assert.That(Work(CityEast, RescueAction.Maintain), Is.False);
            p.Next = timing.CurTime + TimeSpan.FromSeconds(30);
            Assert.That(Work(CityEast, RescueAction.Maintain), Is.True);
            Assert.That(p.ExtraSeats, Is.EqualTo(2));
            Assert.That(p.Crop, Is.EqualTo(Sowing.Sprouted));
            Assert.That(Results(), Does.Contain(Loc.GetString("rescue-city-green")));
            Assert.That(Results(), Does.Contain(Loc.GetString("rescue-total", ("count", 1))));
            entities.DeleteEntity(hall.Board(CityLift));
            transform.SetCoordinates(actor, hall.At(CityLift));
        });
        await pair.RunTicksSync(timing.TickRate * 2);
        await Click(hall.Board(CityLift), "rescue-action-ascend");
        await server.WaitAssertion(() =>
        {
            Assert.That(Grid(actor), Is.EqualTo(p.Center.EntityId));
            Assert.That(Results(), Does.Contain(Loc.GetString("rescue-total", ("count", 1))));
            Assert.That(Work(CityLift, RescueAction.Ascend), Is.False);
            transform.SetCoordinates(actor, p.At(0));
            p.Next = timing.CurTime + TimeSpan.FromSeconds(30);
            Assert.That(Work(0, RescueAction.Maintain), Is.True);
            Assert.That(p.ExtraSeats, Is.EqualTo(2));
            transform.SetCoordinates(actor, p.Center);
            Assert.That(Work(1, RescueAction.Descend), Is.True);
            Assert.That(p.Hall, Is.SameAs(hall));
            Assert.That(Grid(actor), Is.EqualTo(hall.Grid));
            Assert.That(server.System<RoundEndSystem>().IsRoundEndRequested(), Is.False);
            Assert.That(server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.InRound));
        });
        await pair.CleanReturnAsync();

        EntityUid? Grid(EntityUid uid) => entities.GetComponent<TransformComponent>(uid).GridUid;
        bool Work(int post, RescueAction action) => bells.ApplyWork(p, post, actor, action, user);

        string Results()
        {
            var results = new RoundEndTextAppendEvent();
            entities.EventBus.RaiseEvent(EventSource.Local, results);
            return results.Text;
        }

        async Task Click(EntityUid target, string label)
        {
            await pair.RunTicksSync(10);
            await server.WaitAssertion(() =>
                server.System<SharedInteractionSystem>().UserInteraction(actor,
                    entities.GetComponent<TransformComponent>(target).Coordinates, target));
            await pair.RunTicksSync(12);
            Button button = null!;
            await client.WaitAssertion(() =>
            {
                var ui = client.ResolveDependency<IUserInterfaceManager>();
                var window = ui.WindowRoot.Children.OfType<RescueWindow>().Single();
                var plan = FindPlan(window.Contents);
                Assert.That(plan, Is.Not.Null);
                Assert.That(plan!.Width, Is.GreaterThanOrEqualTo(325));
                Assert.That(plan.Height, Is.GreaterThanOrEqualTo(150));
                var status = plan.Status!;
                if (label == "rescue-city-vent")
                {
                    Assert.That(status.West, Is.EqualTo(1));
                    Assert.That(status.Sheltered || status.Ventilated, Is.False);
                }
                if (label == "rescue-action-ascend")
                {
                    Assert.That(status.Centre, Is.EqualTo(1));
                    Assert.That(status.Sheltered && status.Sprouted && status.Ventilated, Is.True);
                }
                button = RescueProjectTest.Buttons(window.Contents).Single(b => b.Text == Loc.GetString(label));
                Assert.That(button.Size.X, Is.Positive);
                Assert.That(button.GlobalPosition.Y + button.Height, Is.LessThanOrEqualTo(window.GlobalPosition.Y + window.Height));
            });
            var point = button.PixelSize / 2;
            var screen = new ScreenCoordinates(button.GlobalPixelPosition + point, button.Window!.Id);
            foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
                await client.DoGuiEvent(button, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state,
                    screen, default, point / button.UIScale, point));
            await pair.RunTicksSync(12);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ACartOrCriticalPatientTravelsBothWaysAndTheLiftWorksDuringFailure(bool cart)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var user = pair.Client.Session!.UserId;
        var bells = server.System<LastBellsSystem>();
        var (actor, p, ward) = await StoryTestSettlement.Create(pair, RescueKind.City);
        var transform = server.System<SharedTransformSystem>();
        var pulling = server.System<PullingSystem>();
        await server.WaitAssertion(() =>
        {
            entities.EventBus.RaiseEvent(EventSource.Local, new MagicBarrierFallenEvent(ward));
            Ready(p);
            Assert.That(Work(1, RescueAction.Launch), Is.True);
            var passenger = entities.SpawnEntity(cart ? "MedievalCart" : "MobHuman", p.Center.Offset(Vector2.UnitX));
            if (!cart)
            {
                Assert.That(pulling.TryStartPull(actor, passenger), Is.True);
                Assert.That(Work(1, RescueAction.Descend), Is.False);
                Assert.That(Grid(passenger), Is.EqualTo(p.Center.EntityId));
                server.System<MobStateSystem>().ChangeMobState(passenger, MobState.Critical);
            }
            else
                Assert.That(pulling.TryStartPull(actor, passenger), Is.True);
            Assert.That(Work(1, RescueAction.Descend), Is.True);
            var hall = p.Hall!;
            Assert.That(Grid(actor), Is.EqualTo(hall.Grid));
            Assert.That(Grid(passenger), Is.EqualTo(hall.Grid));
            Assert.That(entities.GetComponent<TransformComponent>(passenger).Coordinates,
                Is.Not.EqualTo(entities.GetComponent<TransformComponent>(actor).Coordinates));
            transform.SetCoordinates(actor, hall.At(CityPlot));
            Assert.That(Work(CityPlot, RescueAction.Sift), Is.True);
            Assert.That(Work(CityPlot, RescueAction.Sift), Is.False);
            p.Next = default;
            bells.TickRescue(p);
            Assert.That(p.Missed, Is.EqualTo(1));
            transform.SetCoordinates(actor, hall.At(CityLift));
            transform.SetCoordinates(passenger, hall.At(CityLift).Offset(Vector2.UnitX));
            Assert.That(pulling.TryStartPull(actor, passenger), Is.True);
            Assert.That(Work(CityLift, RescueAction.Ascend), Is.True);
            Assert.That(Grid(passenger), Is.EqualTo(p.Center.EntityId));
            Assert.That(Grid(actor), Is.EqualTo(p.Center.EntityId));
            transform.SetCoordinates(actor, p.At(0));
            Assert.That(Work(0, RescueAction.Maintain), Is.True);
            Assert.That(p.ExtraSeats, Is.Zero);
            p.Next = server.ResolveDependency<IGameTiming>().CurTime + TimeSpan.FromSeconds(25);
            transform.SetCoordinates(actor, p.At(2));
            Assert.That(Work(2, RescueAction.Maintain), Is.True);
            Assert.That(p.ExtraSeats, Is.EqualTo(2));
        });
        await pair.CleanReturnAsync();

        EntityUid? Grid(EntityUid uid) => entities.GetComponent<TransformComponent>(uid).GridUid;
        bool Work(int post, RescueAction action) => bells.ApplyWork(p, post, actor, action, user);
    }

    [Test]
    public async Task SurfaceAndHallCompeteForTheSamePlacesWithPatientPriority()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var user = pair.Client.Session!.UserId;
        var bells = server.System<LastBellsSystem>();
        var (actor, p, ward) = await StoryTestSettlement.Create(pair, RescueKind.City);
        var transform = server.System<SharedTransformSystem>();
        await server.WaitAssertion(() =>
        {
            // Keep the second player's mind in the world without a second network client.
            var guest = server.PlayerMan.CreateAndAddSession(new NetUserId(Guid.NewGuid()), "Patient");
            server.PlayerMan.RemoveSession(guest, removeData: false);
            var patient = entities.SpawnEntity("MobHuman", p.Center.Offset(Vector2.UnitY));
            var minds = server.System<Content.Server.Mind.MindSystem>();
            minds.TransferTo(minds.CreateMind(guest.UserId).Owner, patient);
            Ready(p);
            Assert.That(bells.ApplyWork(p, 1, actor, RescueAction.Launch, user), Is.True);
            entities.EventBus.RaiseEvent(EventSource.Local, new MagicBarrierFallenEvent(ward));
            Assert.That(bells.ApplyWork(p, 1, actor, RescueAction.Descend, user), Is.True);
            var hall = p.Hall!;
            server.System<MobStateSystem>().ChangeMobState(patient, MobState.Critical);
            Check(1, 0);
            transform.SetCoordinates(patient, hall.At(CityEast));
            transform.SetCoordinates(actor, p.Center);
            Check(1, 1);

            transform.SetCoordinates(actor, hall.At(CityPlot));
            Assert.That(bells.ApplyWork(p, CityPlot, actor, RescueAction.Sift, user), Is.True);
            transform.SetCoordinates(actor, p.At(0));
            p.Next = server.ResolveDependency<IGameTiming>().CurTime + TimeSpan.FromSeconds(20);
            Assert.That(bells.ApplyWork(p, 0, actor, RescueAction.Maintain, user), Is.True);
            Check(2, 1);
            p.Next = default;
            bells.TickRescue(p);
            Check(0, 0);
            Assert.That(hall.Residents, Is.EqualTo(new[] { 0, 0, 1 }));
            transform.SetCoordinates(actor, p.Center);
            Check(1, 0);
            transform.SetCoordinates(actor, p.At(2));
            Assert.That(bells.ApplyWork(p, 2, actor, RescueAction.Maintain, user), Is.True);
            Check(2, 1);
            Assert.That(p.ExtraSeats, Is.EqualTo(2));
        });
        await pair.CleanReturnAsync();

        void Check(int total, int below)
        {
            var result = new RoundEndTextAppendEvent();
            entities.EventBus.RaiseEvent(EventSource.Local, result);
            Assert.That(result.Text, Does.Contain(Loc.GetString("rescue-total", ("count", total))));
            var outcome = p.Crop == Sowing.Empty ? "rescue-city-untended" : "rescue-city-green";
            Assert.That(result.Text, Does.Contain(Loc.GetString("rescue-city-result", ("count", below),
                ("crop", Loc.GetString(outcome)))));
        }
    }

    private static UndercityMap? FindPlan(Control parent)
    {
        if (parent is UndercityMap plan)
            return plan;
        foreach (var child in parent.Children)
            if (FindPlan(child) is { } map)
                return map;
        return null;
    }

    private static void Ready(Project p)
    {
        p.Needs = Bill(RescueKind.City, 1);
        p.Installed.UnionWith([0, 1, 2]);
        p.Tested = true;
        p.Branch = 0;
    }
}
