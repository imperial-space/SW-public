using System.Collections.Generic;
using System.Linq;
using Content.Client.Imperial.Medieval.LastBells;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Stacks;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using Content.Server.Atmos.EntitySystems;
using Content.Server.GameTicking;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Server.MagicBarrier;
using Content.Server.MagicBarrier.Components;
using Content.Server.RoundEnd;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class RescueProjectTest
{
    [Test]
    public void CostsAndCapacityScaleWithoutRoundingAwayEssentialParts()
    {
        foreach (var kind in Enum.GetValues<RescueKind>())
        {
            var small = LastBellsSystem.Bill(kind, 3);
            var usual = LastBellsSystem.Bill(kind, 8);
            Assert.That(small.Length, Is.EqualTo(3));
            for (var i = 0; i < 3; i++)
            {
                Assert.That(small[i], Is.Not.Empty);
                for (var j = 0; j < small[i].Length; j++)
                {
                    Assert.That(small[i][j].Amount, Is.Positive);
                    Assert.That(small[i][j].Amount, Is.EqualTo((usual[i][j].Amount + 1) / 2));
                }
            }
        }

        for (var i = 1; i < 150; i++)
        {
            Assert.That(LastBellsSystem.Seats(i, false), Is.EqualTo((i + 3) / 4));
            Assert.That(LastBellsSystem.Seats(i, true), Is.EqualTo((i + 1) / 2));
        }
    }

    [Test]
    public async Task SoloPlayerCanOpenBoardAndTakeEmergencyShelterWithoutEndingRound()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var ticker = server.System<GameTicker>();
        var bells = server.System<LastBellsSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var rate = timing.TickRate;
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var client = pair.Client;
        var actor = EntityUid.Invalid;
        LastBellsSystem.Project p = null!;
        var ward = EntityUid.Invalid;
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
            ward = entities.SpawnEntity("MedievalBarrierMagic", new EntityCoordinates(grid.Owner, 0.5f, 0.5f));

            entities.SpawnEntity("MedievalRescueSite", new EntityCoordinates(grid.Owner, 0.5f, 18.5f));
        });
        await pair.RunTicksSync(rate * 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.Projects.Select(x => x.Kind).Distinct().Count(), Is.EqualTo(3));
            p = bells.Projects.Single(x => x.Center.X == 0.5f && x.Center.Y == 18.5f);
            Assert.That(entities.EntityQuery<RescueBoardComponent>().Count(), Is.EqualTo(9));
            actor = entities.SpawnEntity("MobHuman", p.At(0));
            server.PlayerMan.SetAttachedEntity(session, actor);
        });
        await pair.RunTicksSync(12);
        await server.WaitAssertion(() =>
        {
            server.System<SharedInteractionSystem>().UserInteraction(actor, p.At(0), p.Boards[0]);
        });
        await pair.RunTicksSync(10);
        Button button = null!;
        await client.WaitAssertion(() =>
        {
            var ui = client.ResolveDependency<IUserInterfaceManager>();
            var window = ui.WindowRoot.Children.OfType<RescueWindow>().Single();
            button = Buttons(window.Contents).Single(b => b.Text == Loc.GetString("rescue-action-survey"));
            Assert.That(button.Size.X, Is.Positive);
        });
        await Click(button);
        await pair.RunTicksSync(rate * 9);
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Surveyed, Is.EquivalentTo(new[] { 0 }));
            entities.GetComponent<MagicBarrierComponent>(ward).Stability = 0;
        });
        await pair.RunTicksSync(rate * 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.FocusCount, Is.EqualTo(2));
            Assert.That(bells.ApplyWork(p, 0, actor, RescueAction.Emergency, session.UserId), Is.True);
            Assert.That(bells.ApplyWork(p, 0, actor, RescueAction.Emergency, session.UserId), Is.False);
            Assert.That(p.CanShelter, Is.False);
            var transform = server.System<SharedTransformSystem>();
            transform.SetCoordinates(actor, p.At(2));
            Assert.That(bells.ApplyWork(p, 2, actor, RescueAction.Emergency, session.UserId), Is.True);
            Assert.That(p.EmergencyOpen, Is.True);
            Assert.That(Results(), Does.Contain(Loc.GetString("rescue-total", ("count", 0))));
            transform.SetCoordinates(actor, p.Center);
            Assert.That(Results(), Does.Contain(Loc.GetString("rescue-total", ("count", 1))));
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(server.System<RoundEndSystem>().IsRoundEndRequested(), Is.False);
        });
        await pair.CleanReturnAsync();

        string Results()
        {
            var results = new RoundEndTextAppendEvent();
            entities.EventBus.RaiseEvent(EventSource.Local, results);
            return results.Text;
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

    internal static IEnumerable<Button> Buttons(Control parent)
    {
        foreach (var child in parent.Children)
        {
            if (child is Button button)
                yield return button;
            foreach (var descendant in Buttons(child))
                yield return descendant;
        }
    }


    [TestCase(true)]
    [TestCase(false)]
    public async Task BuildTestAndOperateAllFiveProjects(bool sail)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            var bells = server.System<LastBellsSystem>();
            var hands = server.System<SharedHandsSystem>();
            var transform = server.System<SharedTransformSystem>();
            var origin = new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f);
            for (var x = -7; x <= 7; x++)
            for (var y = -7; y <= 7; y++)
                maps.SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
            var actor = entities.SpawnEntity("MobHuman", origin);
            server.PlayerMan.SetAttachedEntity(session, actor);
            var built = new Dictionary<RescueKind, LastBellsSystem.Project>();
            foreach (var kind in Enum.GetValues<RescueKind>())
            {
                var p = new LastBellsSystem.Project(kind, origin);
                built.Add(kind, p);
                bool Work(int i, RescueAction action)
                {
                    transform.SetCoordinates(actor, p.At(i));
                    return bells.ApplyWork(p, i, actor, action, session.UserId);
                }

                Assert.That(Work(1, RescueAction.Plan), Is.False);
                Assert.That(Work(0, RescueAction.Survey), Is.True);
                Assert.That(Work(2, RescueAction.Survey), Is.True);
                Assert.That(Work(1, RescueAction.Plan), Is.True);
                Assert.That(Work(0, RescueAction.Fit), Is.False);
                for (var i = 0; i < 3; i++)
                {
                    foreach (var n in p.Needs![i])
                    {
                        if (n.Material is Supply.Crystal or Supply.Rope)
                        {
                            for (var j = 0; j < n.Amount; j++)
                                Assert.That(Work(i, RescueAction.Substitute), Is.True);
                            continue;
                        }
                        var proto = n.Material switch
                        {
                            Supply.Planks => "MaterialWoodPlank",
                            Supply.Metal => "MedievalIronIngot",
                            Supply.Food => "MedievalFoodBreadRye",
                            Supply.Stone => "MedievalStone",
                            _ => "MedievalCoal",
                        };
                        for (var j = 0; j < n.Amount && n.Remaining > 0; j++)
                        {
                            var item = Hold(proto);
                            var stack = entities.HasComponent<StackComponent>(item);
                            if (stack)
                                server.System<SharedStackSystem>().SetCount(item, n.Amount + 1);
                            Assert.That(Work(i, RescueAction.Supply), Is.True, proto);
                            if (stack)
                                Assert.That(entities.GetComponent<StackComponent>(item).Count, Is.EqualTo(1));
                            else
                                Assert.That(Work(i, RescueAction.Supply), Is.False);
                            entities.DeleteEntity(item);
                        }
                        Assert.That(n.Remaining, Is.Zero);
                    }
                    Assert.That(Work(i, RescueAction.Fit), Is.True);
                    Assert.That(Work(i, RescueAction.Fit), Is.False);
                }
                Assert.That(Work(1, RescueAction.Trial), Is.True);
                Assert.That(Work(2 - p.Fault, RescueAction.Correct), Is.False);
                var fix = RescueAction.Correct;
                switch (kind)
                {
                    case RescueKind.Ark or RescueKind.City:
                        var prepare = kind == RescueKind.Ark ? RescueAction.Load : RescueAction.Brace;
                        Assert.That(Work(p.Fault, fix), Is.False);
                        Assert.That(Work(2 - p.Fault, prepare), Is.True);
                        p.TrialUntil = default;
                        Assert.That(Work(p.Fault, fix), Is.False);
                        Assert.That(Work(2 - p.Fault, prepare), Is.True);
                        break;
                    case RescueKind.Sun or RescueKind.Gate:
                        if (kind == RescueKind.Gate)
                        {
                            Assert.That(Work(p.Fault, RescueAction.Star), Is.False);
                            Assert.That(Work(p.Fault, RescueAction.Probe), Is.False);
                            Assert.That(Work(2 - p.Fault, RescueAction.Probe), Is.True);
                        }
                        var start = kind == RescueKind.Sun ? RescueAction.TurnWest : RescueAction.Star;
                        var wrong = (RescueAction) ((int) start + (p.Reading == 0 ? 1 : 0));
                        Assert.That(Work(p.Fault, wrong), Is.False);
                        Assert.That(p.Tested, Is.False);
                        if (kind == RescueKind.Gate)
                            Assert.That(Work(2 - p.Fault, RescueAction.Probe), Is.True);
                        fix = (RescueAction) ((int) start + p.Reading);
                        break;
                }
                Assert.That(Work(p.Fault, fix), Is.True);
                Assert.That(p.Progress, Is.EqualTo(3));
                if (kind == RescueKind.Grove)
                {
                    var stone = Hold("MedievalStone");
                    Assert.That(Work(1, RescueAction.First), Is.True);
                    entities.DeleteEntity(stone);
                    Assert.That(Work(1, RescueAction.Launch), Is.False);
                    Hold("MedievalFoodBreadRye");
                    Assert.That(Work(1, RescueAction.Second), Is.True);
                    Assert.That(Work(2, RescueAction.WitnessStone), Is.False);
                    Assert.That(Work(0, RescueAction.WitnessStone), Is.True);
                    Assert.That(Work(2, RescueAction.WitnessTable), Is.True);
                }
                else
                    Assert.That(Work(1, RescueAction.First), Is.True);
                Assert.That(Work(1, RescueAction.Launch), Is.True);
                Assert.That(p.Progress, Is.EqualTo(4));
            }

            var ward = entities.SpawnEntity("MedievalBarrierMagic", origin);
            entities.EventBus.RaiseEvent(EventSource.Local, new MagicBarrierFallenEvent(ward));
            foreach (var kind in new[] { RescueKind.Sun, RescueKind.City })
            {
                var project = built[kind];
                var missed = kind == RescueKind.Sun ? 3 : 1;
                for (var n = 0; n < missed; n++)
                {
                    project.Next = default;
                    bells.TickRescue(project);
                }
                Assert.That(project.Missed, Is.EqualTo(missed));
                Assert.That(bells.ApplyWork(project, 2, actor, RescueAction.Maintain, session.UserId), Is.False);
                Assert.That(bells.ApplyWork(project, 0, actor, RescueAction.Maintain, session.UserId), Is.True);
                Assert.That(project.Missed, Is.Zero);
            }

            var transport = built[sail ? RescueKind.Ark : RescueKind.Gate];
            bool Command(int station, RescueAction action)
            {
                transform.SetCoordinates(actor, transport.At(station));
                return bells.ApplyWork(transport, station, actor, action, session.UserId);
            }
            if (sail)
            {
                Assert.That(Command(1, RescueAction.Enter), Is.True);
                Assert.That(Command(1, RescueAction.Cancel), Is.True);
                Assert.That(Command(1, RescueAction.Depart), Is.False);
                Assert.That(Command(1, RescueAction.Enter), Is.True);
                Assert.That(Command(1, RescueAction.Depart), Is.True);
                bells.TickRescue(transport);
                Assert.That(transport.Passengers, Is.Empty);
                transport.Deadline = TimeSpan.FromSeconds(-1);
                bells.TickRescue(transport);
            }
            else
            {
                Assert.That(Command(1, RescueAction.Enter), Is.False);
                Assert.That(Command(0, RescueAction.Signal), Is.True);
                Assert.That(Command(2, RescueAction.Signal), Is.True);
                Assert.That(transport.Step, Is.Zero);
                foreach (var station in transport.Pattern)
                    Assert.That(Command(station, RescueAction.Signal), Is.True);
                Assert.That(Command(1, RescueAction.Enter), Is.True);
            }

            Assert.That(entities.GetComponent<TransformComponent>(actor).GridUid, Is.Not.EqualTo(map.Grid.Owner));
            Assert.That(entities.HasComponent<EvacuatedPassengerComponent>(actor), Is.True);
            Assert.That(transport.Passengers.Keys, Is.EquivalentTo(new[] { session.UserId }));
            Assert.That(bells.ApplyWork(built[RescueKind.Ark], 1, actor, RescueAction.Enter, session.UserId), Is.False);

            EntityUid Hold(string proto)
            {
                var item = entities.SpawnEntity(proto, entities.GetComponent<TransformComponent>(actor).Coordinates);
                Assert.That(hands.TryPickup(actor, item), Is.True, proto);
                return item;
            }
        });
        await pair.CleanReturnAsync();
    }
}
