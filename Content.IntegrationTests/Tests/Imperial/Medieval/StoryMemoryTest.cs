using System.Collections.Generic;
using System.Linq;
using Content.Client.Imperial.Medieval.LastBells;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.Prototypes;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Stacks;
using Robust.Shared.Maths;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Server.MagicBarrier.Components;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class StoryMemoryTest
{
    [Test]
    public async Task EveryDistrictHasAirAnExitAndSixDifferentAccounts()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var proto = server.ResolveDependency<IPrototypeManager>();
        var turf = server.System<TurfSystem>();
        var atmos = server.System<AtmosphereSystem>();
        var rooms = new List<LastBellsSystem.MemoryRoom>();
        await server.WaitAssertion(() =>
        {
            var stories = proto.EnumeratePrototypes<PersonalStoryPrototype>().ToArray();
            var districts = proto.EnumeratePrototypes<StoryMemoryPrototype>().ToArray();
            Assert.That(districts.Select(d => d.ID), Is.EquivalentTo(stories.Select(s => s.District.Id).Distinct()));
            Assert.That(districts.Select(d => string.Join("/", d.Layout)).Distinct().Count(), Is.EqualTo(10));
            foreach (var district in districts)
            {
                var inRoom = stories.Where(s => s.District.Id == district.ID).ToList();
                Assert.That(inRoom.Select(s => string.Join(",", s.Testimony)).Distinct().Count(), Is.EqualTo(6));
                Assert.That(Loc.TryGetString("memory-room-" + district.ID, out _), Is.True);
                foreach (var s in inRoom)
                {
                    Assert.That(s.Testimony.Count, Is.EqualTo(2));
                    Assert.That(s.Testimony[0], Is.Not.EqualTo(s.Testimony[1]));
                    Assert.That(s.Testimony.All(t => t is >= 0 and <= 2), Is.True);
                    Assert.That(Loc.TryGetString("memory-riddle-" + s.ID, out _), Is.True);
                    Assert.That(Loc.TryGetString("memory-answer-" + s.ID, out _), Is.True);
                }

                var chars = string.Concat(district.Layout);
                foreach (var ch in "abcS@E")
                    Assert.That(chars.Count(x => x == ch), Is.EqualTo(1), district.ID);
                Assert.That(district.Objects, Has.Count.EqualTo(3));
                Assert.That(district.Furniture, Has.Count.EqualTo(4));
                var room = bells.GetMemoryRoom(district);
                Assert.That(bells.GetMemoryRoom(district), Is.SameAs(room));
                Assert.That(room.Objects.Distinct().Count(), Is.EqualTo(5));
                Assert.That(room.Locations.Distinct().Count(), Is.EqualTo(5));
                foreach (var uid in room.Objects)
                {
                    Assert.That(entities.GetComponent<TransformComponent>(uid).Anchored, Is.True);
                    var name = entities.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID;
                    Assert.That(Loc.TryGetString("ent-" + name, out _), Is.True, name);
                }
                rooms.Add(room);
            }
        });
        await pair.RunTicksSync(16);
        await server.WaitAssertion(() =>
        {
            foreach (var room in rooms)
            {
                var floor = new HashSet<Vector2i>();
                var pending = new Queue<Vector2i>();
                pending.Enqueue(default);
                while (pending.TryDequeue(out var point))
                {
                    if (floor.Contains(point) || !turf.TryGetTileRef(room.At(point), out var tile) ||
                        tile.Value.Tile.IsEmpty || turf.IsTileBlocked(tile.Value, CollisionGroup.MobMask))
                        continue;
                    floor.Add(point);
                    pending.Enqueue(point + new Vector2i(1, 0));
                    pending.Enqueue(point + new Vector2i(-1, 0));
                    pending.Enqueue(point + new Vector2i(0, 1));
                    pending.Enqueue(point + new Vector2i(0, -1));
                }
                Assert.That(room.Locations.All(floor.Contains), Is.True, room.Kind.ID);
                Assert.That(floor.Count, Is.EqualTo(string.Concat(room.Kind.Layout).Count(c => c != '-')));
                var door = room.Objects[LastBellsSystem.MemoryExit];
                var map = entities.GetComponent<TransformComponent>(door).MapUid!.Value;
                Assert.That(entities.GetComponent<GravityComponent>(map).Enabled, Is.True);
                var mix = atmos.GetTileMixture(door);
                Assert.That(mix, Is.Not.Null);
                Assert.That(mix!.GetMoles(Gas.Oxygen), Is.GreaterThan(20));
                Assert.That(mix.Pressure, Is.GreaterThan(90));
            }
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("TellInn")]
    [TestCase("TakeDressing")]
    [TestCase("Collapse")]
    [TestCase("Exit")]
    [TestCase("Journal")]
    [TestCase("Interrupted")]
    [TestCase("Disconnect")]
    [TestCase("Timeout")]
    [TestCase("FullInn")]
    public async Task VisitUsesTheJournalAndOnlyPaysOnDelivery(string choice)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var rate = timing.TickRate;
        var session = server.PlayerMan.GetSessionById(client.Session!.UserId);
        var id = session.UserId;
        var transform = server.System<SharedTransformSystem>();
        var proto = server.ResolveDependency<IPrototypeManager>();
        var interaction = server.System<SharedInteractionSystem>();
        var (actor, project, ward) = await StoryTestSettlement.Create(pair);
        PersonalStory story = null!;
        LastBellsSystem.MemoryRoom room = null!;
        EntityCoordinates At(EntityUid uid) => entities.GetComponent<TransformComponent>(uid).Coordinates;
        void Click(int index)
        {
            var target = room.Objects[index];
            transform.SetCoordinates(actor, At(target));
            interaction.UserInteraction(actor, At(target), target);
        }

        async Task Press(string text, int times = 1)
        {
            Button button = null!;
            await client.WaitAssertion(() =>
            {
                var root = client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
                var window = root.Children.OfType<StoryWindow>().Single();
                button = RescueProjectTest.Buttons(window.Contents).First(x => x.Text == Loc.GetString("story-action-" + text));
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

        await server.WaitAssertion(() =>
        {
            entities.SpawnEntity("MedievalTavernBook", project.At(0));
            bells.FindTaverns();
            var lead = new StoryLead(901, proto.Index<PersonalStoryPrototype>("S49"), project);
            var reader = bells.Reader(id);
            reader.Offers.Add(lead);
            Assert.That(bells.AdoptStory(actor, id, lead), Is.True);
            story = reader.Active!;
            bells.ReadStories(actor);
        });
        await pair.RunTicksSync(16);
        await Press("EnterMemory");
        if (choice == "Interrupted")
        {
            await server.WaitAssertion(() => transform.SetCoordinates(actor, project.At(0)));
            await pair.RunTicksSync(rate * 5);
            await server.WaitAssertion(() =>
            {
                Assert.That(bells.MemoryVisits, Is.Empty);
                Assert.That(At(actor).EntityId, Is.EqualTo(project.Center.EntityId));
                Assert.That(story.Promise, Is.Null);
            });
            await pair.CleanReturnAsync();
            return;
        }
        await pair.RunTicksSync(rate * 5);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.MemoryVisits.ContainsKey(actor), Is.True);
            room = bells.MemoryVisits[actor].Room;
            Assert.That(room.Kind.ID, Is.EqualTo("K09"));
            Assert.That(At(actor).EntityId, Is.EqualTo(room.Grid));
            Assert.That(bells.StoryPages(actor, id).Single().Actions.Select(a => a.Action),
                Is.EquivalentTo(new[] { StoryAction.ExitMemory }));
        });
        await client.WaitAssertion(() =>
        {
            var root = client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
            var journal = root.Children.OfType<StoryWindow>().Single();
            Assert.That(journal.Position.X, Is.LessThan(20));
            Assert.That(journal.Width, Is.LessThan(500));
        });
        if (choice is "Collapse" or "Exit" or "Journal" or "Disconnect" or "Timeout")
        {
            switch (choice)
            {
                case "Collapse":
                    await server.WaitAssertion(() => entities.GetComponent<MagicBarrierComponent>(ward).Stability = 0);
                    break;
                case "Journal":
                    await Press("ExitMemory");
                    break;
                case "Disconnect":
                    await server.WaitAssertion(() => server.PlayerMan.SetAttachedEntity(session, null));
                    break;
                case "Timeout":
                    await pair.RunTicksSync(rate * 120);
                    break;
                default:
                    await server.WaitAssertion(() => Click(LastBellsSystem.MemoryExit));
                    break;
            }
            await pair.RunTicksSync(rate * 2);
            await server.WaitAssertion(() =>
            {
                Assert.That(bells.MemoryVisits, Is.Empty);
                Assert.That(At(actor).EntityId, Is.EqualTo(project.Center.EntityId));
                Assert.That(story.Promise, Is.Null);
                if (choice == "Disconnect")
                    server.PlayerMan.SetAttachedEntity(session, actor);
                Assert.That(bells.StoryPages(actor, id).SelectMany(p => p.Actions)
                    .Any(a => a.Action == StoryAction.EnterMemory), Is.False);
            });
            await pair.CleanReturnAsync();
            return;
        }

        await server.WaitAssertion(() =>
        {
            Click(0);
            Assert.That(story.HeardWitness, Is.False);
            Assert.That(story.Recalled, Is.Zero);
        });
        await pair.RunTicksSync(rate / 2);
        await server.WaitAssertion(() => Click(LastBellsSystem.MemoryWitness));
        await pair.RunTicksSync(rate / 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(story.HeardWitness, Is.True);
            Click(1);
            Assert.That(story.Recalled, Is.Zero);
        });
        foreach (var index in story.Kind.Testimony)
        {
            await pair.RunTicksSync(rate / 2);
            await server.WaitAssertion(() => Click(index));
        }
        await pair.RunTicksSync(rate / 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(story.Recalled, Is.EqualTo(2));
            Assert.That(bells.StoryPages(actor, id).Single().Actions.Any(a => a.Action == StoryAction.TellInn), Is.False);
            Click(LastBellsSystem.MemoryWitness);
        });
        await pair.RunTicksSync(rate / 2);
        var pledge = choice == "FullInn" ? "TellInn" : choice;
        await Press(pledge, 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.MemoryVisits, Is.Empty);
            Assert.That(At(actor).EntityId, Is.EqualTo(project.Center.EntityId));
            Assert.That(story.Promise, Is.EqualTo(Enum.Parse<StoryAction>(pledge)));
            Assert.That(story.Stage, Is.Zero);
            var book = bells.Taverns.Single();
            int Dressings() => entities.AllEntities<StackComponent>().Count(e =>
                entities.GetComponent<MetaDataComponent>(e.Owner).EntityPrototype?.ID == "MedievalBeeHoneyBandage");
            Assert.That(book.Points, Is.EqualTo(4));
            if (choice == "FullInn")
                book.Add(8);
            Assert.That(Dressings(), Is.Zero);
            for (var stage = 0; stage < 3; stage++)
            {
                var trial = story.Trial;
                foreach (var move in story.Challenge.Pattern.Take(story.Challenge.Goal).ToArray())
                {
                    transform.SetCoordinates(actor, At(story.Target(trial == StoryTrial.Rush ? move : 1)));
                    bells.ActInStory(story, actor, id, trial == StoryTrial.Rush ? StoryAction.Act :
                        (StoryAction) ((int) StoryAction.First + move));
                }
            }
            Assert.That(story.Ending, Is.True);
            transform.SetCoordinates(actor, story.Project.At(0));
            Assert.That(bells.DeliverStory(story, actor, id, 0), Is.True);
            Assert.That(bells.DeliverStory(story, actor, id, 0), Is.False);
            Assert.That(book.Points, Is.EqualTo(choice == "TellInn" ? 5 : choice == "FullInn" ? 12 : 4));
            Assert.That(Dressings(), Is.EqualTo(choice == "TellInn" ? 0 : 1));
        });
        await pair.CleanReturnAsync();
    }
}
