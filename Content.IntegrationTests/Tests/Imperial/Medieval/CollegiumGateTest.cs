using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.ContextMenu.UI;
using Content.Client.Imperial.Medieval.CollegiumGate;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Chat.Systems;
using Robust.Shared.Player;
using Content.Shared.Atmos;
using Content.Server.Imperial.Medieval.Boss;
using Content.Server.Imperial.Medieval.CollegiumGate;
using Content.Shared.CCVar;
using Content.Shared.Damage;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Additions;
using Content.Shared.Imperial.Medieval.CollegiumGate;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Robust.Shared.Physics.Components;
using Content.Shared.StepTrigger.Systems;
using Content.Shared.Verbs;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class CollegiumGateTest : RobustIntegrationTest
{
    [Test]
    public async Task HeldKeyAndThirdRouteOpenGateThroughClientConsole()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var (server, client) = pair;
        var map = await pair.CreateTestMap();
        var session = server.PlayerMan.GetSessionById(client.Session!.UserId);
        var gateUid = EntityUid.Invalid;
        var openingKey = EntityUid.Invalid;
        var thirdBiome = string.Empty;
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            var tile = map.Tile.Tile;
            for (var x = -3; x <= 3; x++)
            for (var y = -3; y <= 3; y++)
                maps.SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(x, y), tile);

            var position = new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f);
            gateUid = server.EntMan.SpawnEntity("MedievalCollegiumGate", position);
            var operatorUid = server.EntMan.SpawnEntity("MobHuman", position.Offset(new Vector2(2f, 2f)));
            server.EntMan.EnsureComponent<MedievalFactionMemberComponent>(operatorUid).Faction = "Collegium";
            server.PlayerMan.SetAttachedEntity(session, operatorUid);

            openingKey = server.EntMan.SpawnEntity("MedievalCollegiumGateOpeningKey", position);
            var hands = server.System<SharedHandsSystem>();
            Assert.That(hands.TryPickup(operatorUid, openingKey), Is.True);
            server.System<SharedInteractionSystem>().UserInteraction(operatorUid, position, gateUid);

            var gate = server.EntMan.GetComponent<CollegiumGateComponent>(gateUid);
            Assert.That(gate.Offers, Has.Length.EqualTo(3));
            Assert.That(gate.Offers.Select(offer => offer.Seconds +
                (offer.Modifiers.Contains(GateModifier.ShortFuse) ? 120 : 0)), Is.EqualTo(new[] { 360, 540, 720 }));
            Assert.That(gate.Run, Is.Null);
            Assert.That(hands.EnumerateHeld(operatorUid), Does.Contain(openingKey));
            thirdBiome = gate.Offers[2].Biome;
        });

        await pair.RunTicksSync(10);
        Button third = null!;
        Button open = null!;
        await client.WaitAssertion(() =>
        {
            var ui = client.ResolveDependency<IUserInterfaceManager>();
            var window = ui.WindowRoot.Children.OfType<CollegiumGateWindow>().Single();
            var buttons = GateButtons(window.Contents).ToArray();
            var choices = buttons.Where(button => button.Text == Loc.GetString("collegium-gate-preview") ||
                button.Text == Loc.GetString("collegium-gate-selected")).ToArray();
            Assert.That(choices, Has.Length.EqualTo(3));
            third = choices[2];
            open = buttons.Single(button => button.Text == Loc.GetString("collegium-gate-confirm-open"));
            foreach (var button in choices.Append(open))
            {
                Assert.That(button.Size.X, Is.GreaterThan(0));
                Assert.That(button.Size.Y, Is.GreaterThan(0));
                var inset = button.GlobalPosition - window.GlobalPosition;
                Assert.That(inset.X + button.Size.X, Is.LessThanOrEqualTo(window.Size.X));
                Assert.That(inset.Y + button.Size.Y, Is.LessThanOrEqualTo(window.Size.Y));
            }
        });

        await Click(third);
        await client.WaitAssertion(() =>
        {
            var ui = client.ResolveDependency<IUserInterfaceManager>();
            var window = ui.WindowRoot.Children.OfType<CollegiumGateWindow>().Single();
            open = GateButtons(window.Contents).Single(button => button.Text == Loc.GetString("collegium-gate-confirm-open"));
        });
        await Click(open);
        foreach (var key in new[] { "collegium-gate-release", "collegium-gate-claim" })
        {
            Button control = null!;
            await client.WaitAssertion(() =>
            {
                var window = client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children
                    .OfType<CollegiumGateWindow>().Single();
                control = GateButtons(window.Contents).Single(button => button.Text == Loc.GetString(key));
            });
            await Click(control);
            await server.WaitAssertion(() =>
            {
                var gate = server.EntMan.GetComponent<CollegiumGateComponent>(gateUid);
                Assert.That(gate.Operator != null, Is.EqualTo(key == "collegium-gate-claim"));
            });
        }
        await client.WaitAssertion(() =>
        {
            var ui = client.ResolveDependency<IUserInterfaceManager>();
            var window = ui.WindowRoot.Children.OfType<CollegiumGateWindow>().Single();
            var actions = GateButtons(window.Contents).Where(button => button.Text != null).ToArray();
            Assert.That(actions.Any(button => button.Text == Loc.GetString("collegium-gate-enter")), Is.True);
            foreach (var action in actions)
            {
                var right = action.GlobalPosition.X + action.Size.X;
                Assert.That(right, Is.LessThan(window.GlobalPosition.X + window.Size.X - 10));
            }
        });
        var cipherId = -1;
        var expectedCode = "";
        await server.WaitAssertion(() =>
        {
            var run = server.EntMan.GetComponent<CollegiumGateComponent>(gateUid).Run;
            Assert.That(run?.Offer.Biome, Is.EqualTo(thirdBiome));
            Assert.That(server.EntMan.EntityExists(openingKey), Is.False);
            var recipients = new Dictionary<ICommonSession, ChatSystem.ICChatRecipientData>();
            var gateSystem = server.System<CollegiumGateSystem>();
            gateSystem.AddSpeechListeners(gateUid, "outside", recipients);
            Assert.That(recipients, Is.Empty);
            var position = CollegiumLabyrinth.Center(run!.Layout.Entrance);
            var speaker = server.EntMan.SpawnEntity("MobHuman", new EntityCoordinates(run.Grid, position.X + 0.5f, position.Y + 0.5f));
            run.Inside.Add(speaker);
            gateSystem.AddSpeechListeners(speaker, "inside", recipients);
            gateSystem.ShowTransmission(gateUid, session.AttachedEntity!.Value, "Scout", "inside");
            Assert.That(recipients.Keys, Is.EquivalentTo(new[] { session }));
            run.Discovered.UnionWith(run.Layout.Passages.Keys);
            var cipher = run.Mechanisms.Values.Select(uid => server.EntMan.GetComponent<CollegiumGateMechanismComponent>(uid))
                .First(device => device.Kind == GateMechanismKind.Cipher);
            cipherId = cipher.Id;
            expectedCode = string.Join(" · ", cipher.Code);
        });
        await pair.RunTicksSync(40);
        GateMap gateMap = null!;
        Vector2 marker = default;
        int sealId = -1;
        await client.WaitAssertion(() =>
        {
            var window = client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<CollegiumGateWindow>().Single();
            gateMap = window.Map!;
            Assert.That(gateMap.State!.Explorers.Single().Health, Is.EqualTo(100));
            CheckMapMarkers(gateMap);
            var devices = gateMap.State!.Mechanisms;
            marker = gateMap.MarkerPosition(devices.Single(m => m.Id == cipherId));
        });
        var cipherPoint = new ScreenCoordinates(gateMap.GlobalPixelPosition + marker, gateMap.Window!.Id);
        await client.DoGuiEvent(gateMap, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick,
            BoundKeyState.Down, cipherPoint, default, marker / gateMap.UIScale, marker));
        await pair.RunTicksSync(3);
        await client.WaitAssertion(() =>
        {
            var window = client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<CollegiumGateWindow>().Single();
            Assert.That(gateMap.Selected, Is.EqualTo(cipherId));
            var expected = Loc.GetString("collegium-gate-cipher-code", ("code", expectedCode), ("count", 0));
            Assert.That(Labels(window.Contents).Any(l => l.Text == expected), Is.True);
            var devices = gateMap.State!.Mechanisms;
            var seal = devices.First(device => device.Kind == GateMechanismKind.Seal);
            sealId = seal.Id;
            marker = gateMap.MarkerPosition(seal);
            Assert.That(gateMap.PixelSizeBox.Contains((Vector2i) marker), Is.True);
            Assert.That(GateButtons(window.Contents).Any(b => b.Text == Loc.GetString("collegium-gate-seal-charge")), Is.False);
        });
        var pointer = new ScreenCoordinates(gateMap.GlobalPixelPosition + marker, gateMap.Window!.Id);
        await client.DoGuiEvent(gateMap, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick,
            BoundKeyState.Down, pointer, default, marker / gateMap.UIScale, marker));
        await pair.RunTicksSync(3);
        Button charge = null!;
        await client.WaitAssertion(() =>
        {
            var window = client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<CollegiumGateWindow>().Single();
            charge = GateButtons(window.Contents).Single(button => button.Text == Loc.GetString("collegium-gate-seal-charge"));
        });
        await Click(charge);
        await server.WaitAssertion(() =>
        {
            var run = server.EntMan.GetComponent<CollegiumGateComponent>(gateUid).Run!;
            var seal = server.EntMan.GetComponent<CollegiumGateMechanismComponent>(run.Mechanisms[sealId]);
            Assert.That(seal.PoweredUntil, Is.GreaterThan(server.ResolveDependency<IGameTiming>().CurTime));
            Assert.That(run.Ping, Is.Null);
            run.Inside.Clear();
            run.Deadline = TimeSpan.Zero;
        });
        await pair.RunTicksSync(75);
        await server.WaitAssertion(() =>
        {
            var run = server.EntMan.GetComponent<CollegiumGateComponent>(gateUid).Run!;
            Assert.That(run.Phase, Is.EqualTo(CollegiumGatePhase.Closing));
            run.Deadline = TimeSpan.Zero;
        });
        await pair.RunTicksSync(75);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.GetComponent<CollegiumGateComponent>(gateUid).Run, Is.Null);
        });

        await client.WaitAssertion(() =>
        {
            var ui = client.ResolveDependency<IUserInterfaceManager>();
            var window = ui.WindowRoot.Children.OfType<CollegiumGateWindow>().Single();
            Assert.That(GateButtons(window.Contents).Count(button =>
                button.Text == Loc.GetString("collegium-gate-preview")), Is.EqualTo(2));

            // Removing a world entity while its submenu is open must close the modal before disposal.
            var element = new ContextMenuElement();
            var popup = new ContextMenuPopup(new ContextMenuUIController(), element);
            var hiddenBeforeDisposal = false;
            popup.OnPopupHide += () =>
            {
                hiddenBeforeDisposal = !popup.MenuBody.Disposed;
                popup.MenuBody.RemoveAllChildren();
            };
            popup.Open();
            element.Dispose();
            Assert.That(popup.Visible, Is.False);
            Assert.That(hiddenBeforeDisposal, Is.True);
        });
        GateDeviceWindow disk = null!;
        Button sixth = null!;
        GateDeviceInput? pressed = null;
        await client.WaitAssertion(() =>
        {
            disk = new GateDeviceWindow();
            disk.Input += message => pressed = message;
            disk.OpenCentered();
            disk.Display(new GateDeviceState(7, GateMechanismKind.Seal, 4, [], 0, 0, 0, 0, 0));
            var buttons = GateButtons(disk.Contents).Where(button => button.Visible && int.TryParse(button.Text, out _)).ToArray();
            Assert.That(buttons.Length, Is.EqualTo(4));
            Assert.That(buttons.All(button => button.Disabled), Is.True);
            disk.Display(new GateDeviceState(7, GateMechanismKind.Cipher, 6, [3], 0, 0, 0, 0, 0));
            disk.ShowTransmission("Operator — 3 6 4");
            sixth = GateButtons(disk.Contents).Single(button => button.Text == "6");
        });
        await pair.RunTicksSync(3);
        await client.WaitAssertion(() =>
        {
            Assert.That(sixth.Visible && !sixth.Disabled, Is.True);
            Assert.That(sixth.GlobalPosition.X + sixth.Size.X, Is.LessThan(disk.GlobalPosition.X + disk.Size.X));
            Assert.That(sixth.GlobalPosition.Y + sixth.Size.Y, Is.LessThan(disk.GlobalPosition.Y + disk.Size.Y));
        });
        await Click(sixth);
        await client.WaitAssertion(() =>
        {
            Assert.That(pressed?.Rune, Is.EqualTo(6));
            Assert.That(pressed?.Step, Is.EqualTo(1));
            disk.Display(new GateDeviceState(7, GateMechanismKind.Cipher, 6, [], 4, 0, 0, 0, 0));
            Assert.That(sixth.Disabled, Is.True);
            disk.Close();
        });
        await pair.CleanReturnAsync();
        return;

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

    private static IEnumerable<Label> Labels(Control parent)
    {
        foreach (var child in parent.Children)
        {
            if (child is Label label)
                yield return label;
            foreach (var descendant in Labels(child))
                yield return descendant;
        }
    }

    private static void CheckMapMarkers(GateMap map)
    {
        var original = map.State!;
        var template = original.Mechanisms.First();
        var center = new Vector2i(1, 1);
        // Stress all four exits of a single room, each with a door and a trap.
        var crowded = new List<GateMechanismView>
        {
            template with { Id = 0, Cell = center, Direction = Vector2i.Zero, Kind = GateMechanismKind.Vent },
        };
        foreach (var delta in new Vector2i[] { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) })
        {
            crowded.Add(template with { Id = crowded.Count, Cell = center, Direction = delta, Kind = GateMechanismKind.Seal });
            crowded.Add(template with { Id = crowded.Count, Cell = center + delta, Direction = -delta, Kind = GateMechanismKind.Trap });
        }

        Check(original.Mechanisms);
        for (var size = 3; size <= 5; size++)
        {
            map.State = new CollegiumGateState(1, 0, CollegiumGatePhase.Entry, 1, "", [],
                original.Destination! with { Size = size }, [], crowded, [], null, 0, null);
            Check(crowded);
        }
        map.State = original;

        void Check(List<GateMechanismView> devices)
        {
            var bounds = new List<UIBox2>();
            foreach (var device in devices.Where(d => d.Enabled))
            {
                var rect = map.MarkerBounds(device);
                Assert.That(rect.Width, Is.Positive);
                Assert.That(new UIBox2(Vector2.Zero, map.PixelSize).Encloses(rect), Is.True);
                Assert.That(bounds.Any(other => other.Intersects(rect)), Is.False, $"Overlap at {device.Id}");
                bounds.Add(rect);
            }
        }
    }

    private static IEnumerable<Button> GateButtons(Control parent)
    {
        foreach (var child in parent.Children)
        {
            if (child is Button button)
                yield return button;
            foreach (var descendant in GateButtons(child))
                yield return descendant;
        }
    }

    [Test]
    public void GeneratedLabyrinthsConnectEntranceKeyAndExit()
    {
        for (var size = 3; size <= 5; size++)
        for (var seed = 0; seed < 80; seed++)
        {
            var maze = new CollegiumLabyrinth(size, new Random(seed));
            var visited = new HashSet<Vector2i> { maze.Entrance };
            var queue = new Queue<Vector2i>();
            queue.Enqueue(maze.Entrance);
            while (queue.TryDequeue(out var room))
            {
                foreach (var other in maze.Passages[room])
                {
                    Assert.That(maze.Passages[other], Does.Contain(room));
                    var path = maze.HalfCorridor(room, other).Concat(maze.HalfCorridor(other, room).Reverse()).ToArray();
                    Assert.That(path.Zip(path.Skip(1), (a, b) => (a - b).LengthSquared).All(length => length == 1), Is.True);
                    Assert.That(maze.CorridorTile(room, other, 8), Is.EqualTo(maze.CorridorTile(other, room, 7)));
                    if (visited.Add(other))
                        queue.Enqueue(other);
                }
            }

            Assert.That(visited, Has.Count.EqualTo(size * size));
            Assert.That(visited, Does.Contain(maze.Key).And.Contain(maze.Exit));
            Assert.That(new[] { maze.Entrance, maze.Key, maze.Exit }.Distinct().Count(), Is.EqualTo(3));

            var shortcuts = maze.Shortcuts.ToHashSet();
            bool Closed(Vector2i a, Vector2i b) => shortcuts.Contains((a, b)) || shortcuts.Contains((b, a));
            Assert.That(maze.Shortcuts, Has.Count.GreaterThanOrEqualTo(2));
            Assert.That(maze.FindNextStep(maze.Entrance, maze.Key, visited, Closed), Is.Not.Null);
            Assert.That(maze.FindNextStep(maze.Key, maze.Exit, visited, Closed), Is.Not.Null);

            var next = maze.Passages[maze.Entrance][0];
            var discovered = new HashSet<Vector2i> { maze.Entrance, next };
            Assert.That(maze.FindNextStep(maze.Entrance, next, discovered, (_, _) => false), Is.EqualTo(next));
            Assert.That(maze.FindNextStep(maze.Entrance, next, discovered, (_, _) => true), Is.Null);
            Assert.That(maze.FindNextStep(maze.Entrance, maze.Exit, new HashSet<Vector2i> { maze.Entrance },
                (_, _) => false), Is.Null);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task KeyOpensSharedDungeonAndOperatorCanRescueExactlyOne(bool blackout)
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

        var server = StartServer(options);
        var gateUid = EntityUid.Invalid;
        var mineUid = EntityUid.Invalid;
        var operatorUid = EntityUid.Invalid;
        var outside = MapId.Nullspace;
        var explorers = Array.Empty<EntityUid>();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var map = server.System<SharedMapSystem>();
            map.CreateMap(out outside);
            var grid = server.MapMan.CreateGridEntity(outside);
            for (var x = -3; x <= 3; x++)
            for (var y = -3; y <= 3; y++)
                map.SetTile(grid.Owner, grid.Comp, new Vector2i(x, y), new Tile(1));
            var position = new EntityCoordinates(grid.Owner, 0.5f, 0.5f);
            gateUid = entities.SpawnEntity("MedievalCollegiumGate", position);
            operatorUid = entities.SpawnEntity("MobHuman", position.Offset(new Vector2(2f, 2f)));
            entities.EnsureComponent<MedievalFactionMemberComponent>(operatorUid).Faction = "Collegium";
            var openingKey = entities.SpawnEntity("MedievalCollegiumGateOpeningKey", position);
            var hands = server.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(operatorUid, openingKey), Is.True);

            entities.EventBus.RaiseLocalEvent(gateUid, new ActivateInWorldEvent(operatorUid, gateUid, true));
            var gate = entities.GetComponent<CollegiumGateComponent>(gateUid);
            Assert.That(gate.Offers.Select(offer => offer.Biome).Distinct().Count(), Is.EqualTo(3));
            gate.Offers[0] = gate.Offers[0] with { Modifiers = blackout ? [GateModifier.Blackout] : [] };
            Send(entities, gateUid, operatorUid, GateCommand.Open, gate.Revision);
            Assert.That(entities.IsQueuedForDeletion(openingKey), Is.True);
            Assert.That(gate.Run, Is.Not.Null);
            var run = gate.Run!;
            Assert.That(run.Mechanisms.Count, Is.GreaterThanOrEqualTo(4));

            var paths = run.Layout.Passages.SelectMany(pair => pair.Value.SelectMany(other =>
                run.Layout.HalfCorridor(pair.Key, other))).ToHashSet();
            var lights = new HashSet<Vector2i>();
            var doorLights = new List<Vector2>();
            var controls = new List<Vector2>();
            var scenery = new HashSet<Vector2i>();
            var children = entities.GetComponent<TransformComponent>(run.Grid).ChildEnumerator;
            while (children.MoveNext(out var child))
            {
                var prototype = entities.GetComponent<MetaDataComponent>(child).EntityPrototype;
                if (prototype?.ID == "MedievalGateDoorLight")
                {
                    Assert.That(entities.GetComponent<Robust.Server.GameObjects.PointLightComponent>(child).Enabled, Is.True);
                    doorLights.Add(entities.GetComponent<TransformComponent>(child).LocalPosition);
                }
                if (entities.HasComponent<CollegiumGateClueComponent>(child) ||
                    entities.TryGetComponent<CollegiumGateMechanismComponent>(child, out var mechanism) && mechanism.Blocker != null)
                    controls.Add(entities.GetComponent<TransformComponent>(child).LocalPosition);

                if (prototype?.ID is "MedievalGateRoomLight" or "MedievalGatePassageLight")
                {
                    Assert.That(entities.GetComponent<Robust.Server.GameObjects.PointLightComponent>(child).Enabled, Is.True);
                    var pos = entities.GetComponent<TransformComponent>(child).LocalPosition;
                    lights.Add(new Vector2i((int) pos.X, (int) pos.Y));
                }
                if (blackout)
                    Assert.That(prototype?.ID, Is.Not.EqualTo("CandleWall1"));
                if (prototype?.Parents?.Contains("MedievalGateScenery") != true)
                    continue;

                var body = entities.GetComponent<PhysicsComponent>(child);
                Assert.That(body.CanCollide, Is.True);
                Assert.That(body.CollisionLayer & (int) CollisionGroup.MobMask, Is.Not.Zero);
                var positionOnGrid = entities.GetComponent<TransformComponent>(child).LocalPosition;
                var decor = new Vector2i((int) positionOnGrid.X, (int) positionOnGrid.Y);
                Assert.That(scenery.Add(decor), Is.True);
                Assert.That(paths.Contains(decor), Is.False);
                var offset = decor - CollegiumLabyrinth.Center(CollegiumLabyrinth.Cell(decor));
                Assert.That(Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y)), Is.GreaterThanOrEqualTo(3));
            }
            Assert.That(controls, Is.Not.Empty);
            if (blackout)
                Assert.That(doorLights, Is.Empty);
            else
                Assert.That(doorLights, Is.EquivalentTo(controls));
            Assert.That(scenery.Count, Is.GreaterThan(run.Layout.Passages.Count * 3));
            var rooms = run.Layout.Passages;
            Assert.That(lights.Count, Is.EqualTo(blackout ? 0 : rooms.Count + rooms.Values.Sum(n => n.Count) / 2));
            if (!blackout)
                Assert.That(rooms.Keys.All(cell => lights.Contains(CollegiumLabyrinth.Center(cell))), Is.True);

            // Keep the rescue candidate at the entrance, separate from the mine and poison victims.
            explorers = Enumerable.Range(0, 4).Select(_ => entities.SpawnEntity("MobHuman", position)).ToArray();
            foreach (var explorer in explorers)
            {
                // Simulate an expedition after the initial 45-second spawn protection.
                entities.RemoveComponent<ShieldOnStartupComponent>(explorer);
                Send(entities, gateUid, explorer, GateCommand.Enter, gate.Revision);
            }
            Assert.That(run.Inside, Has.Count.EqualTo(4));
            var arrivals = explorers.Select(explorer => entities.GetComponent<TransformComponent>(explorer).Coordinates);
            Assert.That(arrivals.Distinct().Count(), Is.EqualTo(1));
            Assert.That(run.Discovered, Is.EquivalentTo(new[] { run.Layout.Entrance }));

            var relay = entities.EntityQuery<CollegiumGateMechanismComponent>()
                .First(device => device.Gate == gateUid && device.Kind == GateMechanismKind.Relay);
            var oppositeRoom = relay.OtherSide!.Value;
            var clue = entities.EntityQuery<CollegiumGateClueComponent>()
                .Where(clue => clue.Mechanism == relay.Owner)
                .Single(clue =>
                {
                    var coordinates = entities.GetComponent<TransformComponent>(clue.Owner).Coordinates.Position;
                    return CollegiumLabyrinth.Cell(new Vector2i((int) coordinates.X, (int) coordinates.Y)) == oppositeRoom;
                });
            run.RemoteCharges = 1;
            Send(entities, gateUid, operatorUid, GateCommand.OperateDevice, gate.Revision, index: relay.Id);
            Send(entities, gateUid, operatorUid, GateCommand.Ping, gate.Revision, cell: oppositeRoom);
            Assert.That(run.RemoteCharges, Is.EqualTo(1));
            Assert.That(run.PingMarker, Is.Null);

            var traveler = explorers[0];
            var transport = server.System<BossArenaTransportSystem>();
            transport.TransportUser(traveler, entities.GetComponent<TransformComponent>(clue.Owner).Coordinates);
            run.Discovered.Add(oppositeRoom);
            Assert.That(run.Discovered, Does.Not.Contain(relay.Cell));
            Send(entities, gateUid, operatorUid, GateCommand.OperateDevice, gate.Revision, index: relay.Id);
            Assert.That(run.RemoteCharges, Is.EqualTo(1));
            Send(entities, gateUid, operatorUid, GateCommand.StartPuzzle, gate.Revision, index: relay.Id);
            Assert.That(relay.Puzzle, Is.Not.Null);
            var arithmetic = relay.Puzzle!;
            Assert.That(arithmetic.Kind, Is.EqualTo(GatePuzzleKind.Sum));
            Send(entities, gateUid, operatorUid, GateCommand.SubmitPuzzle, gate.Revision, index: relay.Id,
                ticket: arithmetic.Ticket, choice: arithmetic.First + arithmetic.Second);
            Assert.That(run.RemoteCharges, Is.EqualTo(1));
            Assert.That(relay.Enabled, Is.True);
            Assert.That(relay.PoweredUntil, Is.GreaterThan(server.ResolveDependency<IGameTiming>().CurTime));
            Send(entities, gateUid, operatorUid, GateCommand.Ping, gate.Revision, cell: oppositeRoom);
            Assert.That(run.Ping, Is.EqualTo(oppositeRoom));
            Assert.That(run.PingMarker, Is.Not.Null);

            entities.EventBus.RaiseLocalEvent(clue.Owner, new ActivateInWorldEvent(traveler, clue.Owner, true));
            void Use(EntityUid control, GateDeviceAction action, int step = 0, int rune = 0)
            {
                var message = new GateDeviceInput(action, step, rune) { Actor = traveler, UiKey = CollegiumGateUiKey.Device };
                entities.EventBus.RaiseLocalEvent(control, message);
            }

            Use(clue.Owner, GateDeviceAction.Activate);
            Assert.That(relay.Enabled, Is.False);
            Assert.That(entities.IsQueuedForDeletion(relay.Blocker!.Value), Is.True);

            CollegiumGateMechanismComponent Device(GateMechanismKind kind) =>
                entities.EntityQuery<CollegiumGateMechanismComponent>().First(device => device.Gate == gateUid && device.Kind == kind);
            void StepOn(CollegiumGateMechanismComponent device)
            {
                transport.TransportUser(traveler, entities.GetComponent<TransformComponent>(device.Owner).Coordinates);
                var step = new StepTriggeredOnEvent(device.Owner, traveler);
                entities.EventBus.RaiseLocalEvent(device.Owner, ref step);
            }

            var timing = server.ResolveDependency<IGameTiming>();
            var seal = Device(GateMechanismKind.Seal);
            var ui = server.System<Robust.Server.GameObjects.UserInterfaceSystem>();
            transport.TransportUser(traveler, entities.GetComponent<TransformComponent>(seal.Owner).Coordinates);
            entities.EventBus.RaiseLocalEvent(seal.Owner, new ActivateInWorldEvent(traveler, seal.Owner, true));
            Assert.That(ui.TryGetUiState<GateDeviceState>(seal.Owner, CollegiumGateUiKey.Device, out var sleeping), Is.True);
            Assert.That(sleeping!.Number, Is.EqualTo(seal.Id + 1));
            Assert.That(sleeping.Entered, Is.Empty);
            Use(seal.Owner, GateDeviceAction.Rune, rune: seal.Rune);
            Assert.That(seal.Enabled, Is.True);
            Use(seal.Owner, GateDeviceAction.Request);
            Assert.That(seal.RequestUntil, Is.GreaterThan(timing.CurTime));
            Send(entities, gateUid, operatorUid, GateCommand.OperateDevice, gate.Revision, index: seal.Id);
            Assert.That(ui.TryGetUiState<GateDeviceState>(seal.Owner, CollegiumGateUiKey.Device, out var awake), Is.True);
            Assert.That(awake!.Powered, Is.Positive);
            Use(seal.Owner, GateDeviceAction.Rune, rune: seal.Rune);
            Assert.That(seal.Enabled, Is.False);
            Assert.That(ui.IsUiOpen(seal.Owner, CollegiumGateUiKey.Device), Is.False);

            var cipher = Device(GateMechanismKind.Cipher);
            var backDial = entities.EntityQuery<CollegiumGateClueComponent>().Single(c => c.Mechanism == cipher.Owner).Owner;
            Assert.That(entities.GetComponent<MetaDataComponent>(backDial).EntityPrototype!.ID, Is.EqualTo("MedievalCollegiumGateCipherClue"));
            transport.TransportUser(traveler, entities.GetComponent<TransformComponent>(backDial).Coordinates);
            void Enter(EntityUid dial, int rune, int step) => Use(dial, GateDeviceAction.Rune, step, rune);

            entities.EventBus.RaiseLocalEvent(backDial, new ActivateInWorldEvent(traveler, backDial, true));
            Assert.That(ui.TryGetUiState<GateDeviceState>(backDial, CollegiumGateUiKey.Device, out var initial), Is.True);
            Assert.That(initial!.Entered, Is.Empty);
            Assert.That(initial.Number, Is.EqualTo(cipher.Id + 1));
            Enter(backDial, 1, 0);
            Use(backDial, GateDeviceAction.Clear, 1);
            Assert.That(cipher.Entered, Is.Empty);

            run.Discovered.Add(cipher.Cell);
            Send(entities, gateUid, operatorUid, GateCommand.OperateDevice, gate.Revision, index: cipher.Id);
            Assert.That(run.RemoteCharges, Is.EqualTo(1));
            Assert.That(ui.TryGetUiState<GateDeviceState>(backDial, CollegiumGateUiKey.Device, out var active), Is.True);
            Assert.That(active!.Entered, Is.Empty);
            Enter(backDial, cipher.Code[0] % 4 + 1, 0);
            Assert.That(cipher.CodeProgress, Is.EqualTo(1));
            Enter(backDial, cipher.Code[1], 1);
            Enter(backDial, cipher.Code[2], 2);
            Assert.That(cipher.Cooldown, Is.GreaterThan(timing.CurTime));
            Enter(backDial, cipher.Code[0], 0);
            Assert.That(cipher.CodeProgress, Is.Zero);
            cipher.Cooldown = TimeSpan.Zero;
            for (var step = 0; step < cipher.Code.Length; step++)
            {
                var dial = step == 1 ? cipher.Owner : backDial;
                transport.TransportUser(traveler, entities.GetComponent<TransformComponent>(dial).Coordinates);
                entities.EventBus.RaiseLocalEvent(dial, new ActivateInWorldEvent(traveler, dial, true));
                Enter(dial, cipher.Code[step], step);
                Assert.That(cipher.CodeProgress, Is.EqualTo(step + 1));
            }
            Assert.That(ui.IsUiOpen(backDial, CollegiumGateUiKey.Device), Is.False);
            Assert.That(ui.IsUiOpen(cipher.Owner, CollegiumGateUiKey.Device), Is.False);
            Assert.That(cipher.Enabled, Is.False);

            run.RemoteCharges = 2;
            var shutter = Device(GateMechanismKind.Shutter);
            run.Discovered.Add(shutter.Cell);
            var barrier = shutter.Blocker!.Value;
            Send(entities, gateUid, operatorUid, GateCommand.StartPuzzle, gate.Revision, index: shutter.Id);
            var sequence = shutter.Puzzle!;
            Assert.That(sequence.Kind, Is.EqualTo(GatePuzzleKind.Sequence));
            Send(entities, gateUid, operatorUid, GateCommand.SubmitPuzzle, gate.Revision, index: shutter.Id,
                ticket: sequence.Ticket, choice: sequence.Answers[0]);
            Assert.That(sequence.Progress, Is.Zero, "A sequence cannot be entered during its preview.");
            sequence.PreviewUntil = TimeSpan.Zero;
            foreach (var symbol in sequence.Answers)
                Send(entities, gateUid, operatorUid, GateCommand.SubmitPuzzle, gate.Revision, index: shutter.Id,
                    ticket: sequence.Ticket, choice: symbol);
            Assert.That(shutter.Blocker, Is.Null);
            Assert.That(entities.IsQueuedForDeletion(barrier), Is.True);
            Assert.That(shutter.PoweredUntil, Is.GreaterThan(timing.CurTime));
            shutter.PoweredUntil = timing.CurTime - TimeSpan.FromSeconds(1);

            var alarm = Device(GateMechanismKind.Alarm);
            run.Discovered.Add(alarm.Cell);
            Send(entities, gateUid, operatorUid, GateCommand.OperateDevice, gate.Revision, index: alarm.Id);
            Assert.That(alarm.Enabled, Is.True);
            var alarmPosition = entities.GetComponent<TransformComponent>(alarm.Owner).Coordinates;
            transport.TransportUser(traveler, alarmPosition);
            entities.EventBus.RaiseLocalEvent(alarm.Owner, new ActivateInWorldEvent(traveler, alarm.Owner, true));
            Use(alarm.Owner, GateDeviceAction.Activate);
            Assert.That(alarm.PreparedUntil, Is.GreaterThan(timing.CurTime));
            Send(entities, gateUid, operatorUid, GateCommand.OperateDevice, gate.Revision, index: alarm.Id);
            Assert.That(alarm.Enabled, Is.False);
            Assert.That(alarm.FiresAt, Is.EqualTo(TimeSpan.Zero));

            var arc = Device(GateMechanismKind.Arc);
            StepOn(arc);
            Assert.That(arc.FiresAt, Is.GreaterThan(timing.CurTime));
            Send(entities, gateUid, operatorUid, GateCommand.OperateDevice, gate.Revision, index: arc.Id);
            Assert.That(arc.Enabled, Is.True);
            Assert.That(arc.FiresAt, Is.EqualTo(TimeSpan.Zero));
            Assert.That(arc.PoweredUntil, Is.GreaterThan(timing.CurTime));
            StepOn(arc);
            Assert.That(arc.FiresAt, Is.EqualTo(TimeSpan.Zero));
            Assert.That(run.RemoteCharges, Is.Zero);

            var plate = Device(GateMechanismKind.Trap);
            var victim = entities.GetComponent<DamageableComponent>(traveler);
            var before = victim.TotalDamage;
            StepOn(plate);
            Assert.That(victim.TotalDamage.Float(), Is.GreaterThan(before.Float()));
            Assert.That(plate.Cooldown, Is.GreaterThan(timing.CurTime));
            var after = victim.TotalDamage;
            StepOn(plate);
            Assert.That(victim.TotalDamage, Is.EqualTo(after));

            var mine = Device(GateMechanismKind.Mine);
            mineUid = mine.Owner;
            transport.TransportUser(explorers[1], entities.GetComponent<TransformComponent>(mine.Owner).Coordinates);
            var vent = Device(GateMechanismKind.Vent);
            Assert.That(entities.GetComponent<CollegiumGatePoisonRoomComponent>(vent.Owner).Triggered, Is.False);
            Assert.That(vent.Puzzle, Is.Null);
            transport.TransportUser(explorers[2], entities.GetComponent<TransformComponent>(vent.Owner).Coordinates);

            var exit = entities.EntityQuery<CollegiumGateEndpointComponent>()
                .Single(endpoint => endpoint.Gate == gateUid).Owner;
            var exitPosition = entities.GetComponent<TransformComponent>(exit).Coordinates;
            transport.TransportUser(traveler, exitPosition.Offset(new Vector2(1.6f, -1.6f)));
            var exitKey = entities.EntityQuery<CollegiumGateExitKeyComponent>().Single(key => key.Gate == gateUid).Owner;
            Assert.That(hands.TryPickupAnyHand(traveler, exitKey), Is.True);
            entities.EventBus.RaiseLocalEvent(exit, new InteractUsingEvent(traveler, exitKey, exit, exitPosition));
            Assert.That(run.ExitUnlocked, Is.True);
            entities.EventBus.RaiseLocalEvent(exit, new ActivateInWorldEvent(traveler, exit, true));
            Assert.That(run.Returned, Is.EqualTo(1));
            Assert.That(entities.GetComponent<TransformComponent>(traveler).MapID, Is.EqualTo(outside));
        });

        await server.WaitRunTicks(12);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var gate = entities.GetComponent<CollegiumGateComponent>(gateUid);
            var devices = entities.EntityQuery<CollegiumGateMechanismComponent>().Where(device => device.Gate == gateUid).ToArray();
            var mine = devices.First(device => device.Kind == GateMechanismKind.Mine);
            var clock = server.ResolveDependency<IGameTiming>();
            var air = server.System<AtmosphereSystem>().GetTileMixture(explorers[1]);
            Assert.That(air?.Pressure, Is.InRange(95f, 105f));
            Assert.That(air!.GetMoles(Gas.Oxygen), Is.GreaterThan(20f));
            Assert.That(mine.FiresAt, Is.GreaterThan(clock.CurTime), "Standing on the mine should arm its real pressure sensor.");
        });

        await server.WaitRunTicks(30);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var devices = entities.EntityQuery<CollegiumGateMechanismComponent>().Where(device => device.Gate == gateUid).ToArray();
            Assert.That(devices.First(device => device.Kind == GateMechanismKind.Shutter).Blocker, Is.Not.Null);
            var clock = server.ResolveDependency<IGameTiming>();
            var vent = devices.First(device => device.Kind == GateMechanismKind.Vent);
            Assert.That(vent.FiresAt, Is.GreaterThan(clock.CurTime));
            Assert.That(vent.Puzzle!.Kind, Is.EqualTo(GatePuzzleKind.Wires));
            Assert.That(entities.GetComponent<CollegiumGatePoisonRoomComponent>(vent.Owner).Bars, Is.Not.Empty);
            vent.FiresAt = clock.CurTime - TimeSpan.FromSeconds(1);
        });

        await server.WaitRunTicks(65);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var gate = entities.GetComponent<CollegiumGateComponent>(gateUid);
            Assert.That(entities.EntityExists(mineUid), Is.False);
            Assert.That(gate.Run!.Mechanisms.Values, Does.Not.Contain(mineUid));
            var damage = entities.GetComponent<DamageableComponent>(explorers[1]);
            var transforms = server.System<SharedTransformSystem>();
            Assert.That(damage.TotalDamage.Float(), Is.GreaterThan(0f),
                $"Mine exploded, explorer at {transforms.GetMapCoordinates(explorers[1])}, biome {gate.Run!.Offer.Biome}");
            var exp = gate.Run!;
            var entrance = CollegiumLabyrinth.Center(exp.Layout.Entrance);
            server.System<BossArenaTransportSystem>().TransportUser(explorers[1],
                new EntityCoordinates(exp.Grid, entrance.X + 0.5f, entrance.Y + 0.5f));

            var vent = entities.EntityQuery<CollegiumGateMechanismComponent>()
                .First(device => device.Gate == gateUid && device.Kind == GateMechanismKind.Vent);
            var poisonRoom = entities.GetComponent<CollegiumGatePoisonRoomComponent>(vent.Owner);
            Assert.That(entities.GetComponent<DamageableComponent>(explorers[2]).Damage.DamageDict["Poison"].Float(), Is.GreaterThan(0f));
            Assert.That(poisonRoom.Effect, Is.Not.Null);
            Assert.That(gate.Run!.RemoteCharges, Is.Zero);
            var wiring = vent.Puzzle!;
            Send(entities, gateUid, operatorUid, GateCommand.StartPuzzle, gate.Revision, index: vent.Id);
            Send(entities, gateUid, operatorUid, GateCommand.SubmitPuzzle, gate.Revision, index: vent.Id,
                ticket: wiring.Ticket, choice: wiring.Answers[1]);
            Assert.That(vent.Puzzle!.Ticket, Is.Not.EqualTo(wiring.Ticket));
            wiring = vent.Puzzle;
            Assert.That(wiring.Answers.Length, Is.EqualTo(5));
            Assert.That(wiring.Progress, Is.Zero);
            wiring.RetryAt = TimeSpan.Zero;
            foreach (var symbol in wiring.Answers)
                Send(entities, gateUid, operatorUid, GateCommand.SubmitPuzzle, gate.Revision, index: vent.Id,
                    ticket: wiring.Ticket, choice: symbol);
            Assert.That(vent.Enabled, Is.False);
            Assert.That(poisonRoom.Bars, Is.Empty);
            Assert.That(poisonRoom.Effect, Is.Null);

            gate.Run.Phase = CollegiumGatePhase.Expedition;
            gate.Run.Deadline = server.ResolveDependency<IGameTiming>().CurTime - TimeSpan.FromSeconds(1);
        });

        await server.WaitRunTicks(75);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var gate = entities.GetComponent<CollegiumGateComponent>(gateUid);
            Assert.That(gate.Run!.Phase, Is.EqualTo(CollegiumGatePhase.Rescue));
            Assert.That(gate.Run.PingMarker, Is.Null);
            Send(entities, gateUid, operatorUid, GateCommand.Rescue, gate.Revision, entities.GetNetEntity(explorers[3]));
            Assert.That(gate.Run.Phase, Is.EqualTo(CollegiumGatePhase.Closing));
            Assert.That(entities.GetComponent<TransformComponent>(explorers[3]).MapID, Is.EqualTo(outside));
            Assert.That(server.System<MobStateSystem>().IsAlive(explorers[3]), Is.True);
            Assert.That(server.System<MobStateSystem>().IsDead(explorers[1]), Is.True);
            Assert.That(server.System<MobStateSystem>().IsDead(explorers[2]), Is.True);
            Send(entities, gateUid, operatorUid, GateCommand.Rescue, gate.Revision, entities.GetNetEntity(explorers[2]));
            Assert.That(entities.GetComponent<TransformComponent>(explorers[2]).MapID, Is.EqualTo(gate.Run.Map));
            Assert.That(gate.Level, Is.EqualTo(2));
            gate.Run.Deadline = TimeSpan.Zero;
        });

        await server.WaitRunTicks(75);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.GetComponent<CollegiumGateComponent>(gateUid).Run, Is.Null);
        });
    }

    private static void Send(IEntityManager entities, EntityUid gate, EntityUid actor, GateCommand command,
        int revision, NetEntity explorer = default, int index = 0, Vector2i cell = default, int ticket = 0, int choice = 0)
    {
        var message = new CollegiumGateMessage(command, revision, index, explorer, cell, ticket, choice)
        {
            Actor = actor,
            UiKey = CollegiumGateUiKey.Key,
        };
        entities.EventBus.RaiseLocalEvent(gate, message);
    }
}
