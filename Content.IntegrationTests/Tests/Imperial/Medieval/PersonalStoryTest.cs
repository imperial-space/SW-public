using System.Collections.Generic;
using System.Linq;
using Content.Client.Imperial.Medieval.LastBells;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.Prototypes;
using Robust.Shared.Network;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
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
public sealed class PersonalStoryTest
{
    [Test]
    public async Task AllStoriesHaveThreeDistinctTrialsAndTwoLocalisedConsequences()
    {
        await using var pair = await PoolManager.GetServerClient();
        var proto = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var stories = proto.EnumeratePrototypes<PersonalStoryPrototype>().ToArray();
            Assert.That(stories, Has.Length.EqualTo(60));
            Assert.That(stories.Select(s => string.Join(",", s.Trials)).Distinct().Count(), Is.EqualTo(stories.Length));
            Assert.That(stories.Select(s => string.Join(",", s.Clues)).Distinct().Count(), Is.EqualTo(stories.Length));
            Assert.That(stories.GroupBy(s => s.District).Count(), Is.EqualTo(10));
            Assert.That(stories.GroupBy(s => s.District).All(g => g.Count() == 6), Is.True);
            Assert.That(stories.SelectMany(s => s.Trials).Distinct(), Is.EquivalentTo(Enum.GetValues<StoryTrial>()));
            Assert.That(stories.SelectMany(s => new[] { s.West, s.East }).Distinct(), Is.EquivalentTo(Enum.GetValues<StoryEffect>()));
            foreach (var s in stories)
            {
                Assert.That(proto.HasIndex(s.District), Is.True);
                Assert.That(s.Trials.Count, Is.EqualTo(3), s.ID);
                Assert.That(s.Trials.Distinct().Count(), Is.EqualTo(3), s.ID);
                Assert.That(s.East, Is.Not.EqualTo(s.West));
                foreach (var key in new[] { "title", "hook", "west", "east" })
                    Assert.That(Loc.TryGetString($"story-{key}-{s.ID}", out _), Is.True, s.ID);
                Assert.That(s.Clues, Has.Count.EqualTo(3), s.ID);
                for (var i = 0; i < 3; i++)
                {
                    Assert.That(Loc.TryGetString($"story-step-{s.ID}-{i}", out _), Is.True, s.ID);
                    Assert.That(Loc.TryGetString($"story-note-{s.ID}-{i}", out _), Is.True, s.ID);
                    Assert.That(Loc.TryGetString("ent-" + s.Clues[i].Id, out _), Is.True, s.ID);
                    var item = proto.Index(s.Clues[i]);
                    Assert.That(item.Components.ContainsKey("StoryClue"), Is.True, s.ID);
                    Assert.That(item.Components.ContainsKey("Item"), Is.False, s.ID);
                }
            }
            foreach (var effect in Enum.GetValues<StoryEffect>())
                Assert.That(Loc.TryGetString("story-gift-" + effect, out _), Is.True, effect.ToString());
            foreach (var gear in LastBellsSystem.StoryGear.Values)
                Assert.That(proto.HasIndex<EntityPrototype>(gear), Is.True, gear);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public void CluesStayLocalAndTimedTrialsRejectLateResponses()
    {
        var random = new Random(87);
        var now = TimeSpan.FromSeconds(10);
        var c = new StoryChallenge();
        for (var round = 0; round < 50; round++)
        {
            foreach (var trial in Enum.GetValues<StoryTrial>())
            {
                c.Roll(trial, random);
                Assert.That(c.Press(trial, -1, StoryAction.Act, now), Is.EqualTo(StoryResult.Invalid));
                int[] sequence;
                switch (trial)
                {
                    case StoryTrial.Compare:
                        Assert.That(c.Press(trial, 1, StoryAction.First, now), Is.EqualTo(StoryResult.Invalid));
                        for (var i = 0; i < 3; i++)
                            Assert.That(c.Press(trial, i, StoryAction.Act, now), Is.EqualTo(StoryResult.Changed));
                        sequence = [Array.FindIndex(c.Values, v => c.Values.Count(w => w == v) == 1)];
                        break;
                    case StoryTrial.Trace:
                    case StoryTrial.Rush:
                        for (var i = 0; i < 3; i++)
                            Assert.That(c.Press(trial, c.Pattern[i], StoryAction.Act, now),
                                Is.EqualTo(i == 2 ? StoryResult.Complete : StoryResult.Changed));
                        continue;
                    case StoryTrial.Echo:
                        sequence = c.Pattern;
                        break;
                    case StoryTrial.Reverse:
                        sequence = c.Pattern.Reverse().ToArray();
                        break;
                    case StoryTrial.Sort:
                        sequence = Enumerable.Range(0, 3).OrderBy(i => c.Values[i]).ToArray();
                        break;
                    case StoryTrial.Swap:
                        var cups = new[] { 0, 1, 2 };
                        foreach (var i in new[] { c.SwapA, c.SwapB })
                            (cups[i], cups[(i + 1) % 3]) = (cups[(i + 1) % 3], cups[i]);
                        sequence = [Array.IndexOf(cups, c.Start)];
                        break;
                    case StoryTrial.Heat:
                        Assert.That(c.Press(trial, 1, StoryAction.Act, now), Is.EqualTo(StoryResult.Changed));
                        Assert.That(c.Press(trial, 1, StoryAction.Act, c.Until), Is.EqualTo(StoryResult.Complete));
                        continue;
                    case StoryTrial.Valves:
                        var moves = Enumerable.Range(1, 7).Single(mask => (c.Progress ^
                            ((mask & 1) != 0 ? 3 : 0) ^ ((mask & 2) != 0 ? 7 : 0) ^ ((mask & 4) != 0 ? 6 : 0)) == 7);
                        sequence = Enumerable.Range(0, 3).Where(i => (moves & 1 << i) != 0).ToArray();
                        break;
                    case StoryTrial.Weigh:
                        sequence = Enumerable.Range(0, 3).Where(i => (c.Target & 1 << i) != 0).ToArray();
                        break;
                    case StoryTrial.Balance:
                        var paths = new Queue<(int At, int[] Path)>();
                        paths.Enqueue((c.Progress, []));
                        var seen = new HashSet<int>();
                        while (paths.Peek().At != c.Target)
                        {
                            var (at, path) = paths.Dequeue();
                            if (at is < 0 or > 15 || !seen.Add(at))
                                continue;
                            paths.Enqueue((at - 2, [.. path, 0]));
                            paths.Enqueue((at + 3, [.. path, 1]));
                            paths.Enqueue((at + 5, [.. path, 2]));
                        }
                        sequence = paths.Dequeue().Path;
                        break;
                    case StoryTrial.Work:
                    case StoryTrial.Unarmed:
                    case StoryTrial.Witness:
                        Assert.That(c.Press(trial, 1, StoryAction.Act, now), Is.EqualTo(StoryResult.Invalid));
                        continue;
                    default:
                        throw new ArgumentOutOfRangeException();
                }
                for (var i = 0; i < sequence.Length; i++)
                    Assert.That(c.Press(trial, 1, (StoryAction) ((int) StoryAction.First + sequence[i]), now),
                        Is.EqualTo(i == sequence.Length - 1 ? StoryResult.Complete : StoryResult.Changed));
            }
        }
        c.Roll(StoryTrial.Rush, random);
        c.Press(StoryTrial.Rush, c.Pattern[0], StoryAction.Act, now);
        Assert.That(c.Press(StoryTrial.Rush, c.Pattern[1], StoryAction.Act, now + TimeSpan.FromSeconds(28)),
            Is.EqualTo(StoryResult.Retry));
        c.Roll(StoryTrial.Heat, random);
        c.Press(StoryTrial.Heat, 1, StoryAction.Act, now);
        Assert.That(c.Press(StoryTrial.Heat, 1, StoryAction.Act, c.Until + TimeSpan.FromSeconds(4)),
            Is.EqualTo(StoryResult.Retry));
    }

    [Test]
    public async Task FieldSamplesStayPrivateAndPreserveProgressThroughAbsenceAndLoss()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var transform = server.System<SharedTransformSystem>();
        var interaction = server.System<SharedInteractionSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var proto = server.ResolveDependency<IPrototypeManager>();
        var (actor, site, _) = await StoryTestSettlement.Create(pair);
        PersonalStory story = null!;
        PersonalStory other = null!;
        void Click(PersonalStory target, int index)
        {
            var uid = target.Target(index);
            var position = entities.GetComponent<TransformComponent>(uid).Coordinates;
            transform.SetCoordinates(actor, position);
            interaction.UserInteraction(actor, position, uid);
        }

        await server.WaitAssertion(() =>
        {
            PersonalStory Begin(NetUserId id, string code, int serial)
            {
                var lead = new StoryLead(serial, proto.Index<PersonalStoryPrototype>(code), site);
                var reader = bells.Reader(id);
                reader.Offers.Add(lead);
                Assert.That(bells.AdoptStory(actor, id, lead), Is.True);
                return reader.Active!;
            }
            story = Begin(session.UserId, "S01", 800);
            other = Begin(new NetUserId(Guid.NewGuid()), "S03", 801);
            Assert.That(story.Scene, Is.Not.Null);
            Assert.That(other.Scene, Is.Not.Null);
            var all = story.Scene!.Concat(other.Scene!).Select(u => entities.GetComponent<TransformComponent>(u)).ToList();
            Assert.That(all.All(x => x.Anchored), Is.True);
            Assert.That(all.Select(x => x.Coordinates).Distinct().Count(), Is.EqualTo(6));
            Click(other, 0);
            Assert.That(other.Challenge.Seen, Is.Zero);
            Assert.That(story.Challenge.Seen, Is.Zero);
        });
        await pair.RunTicksSync(timing.TickRate / 2);
        await server.WaitAssertion(() => Click(story, 0));
        await pair.RunTicksSync(timing.TickRate / 2);
        await pair.Client.WaitAssertion(() =>
        {
            var root = pair.Client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
            Assert.That(root.Children.OfType<StoryWindow>().Any(), Is.False);
        });
        var reading = 0;
        await server.WaitAssertion(() =>
        {
            Assert.That(story.Challenge.Seen, Is.EqualTo(1));
            reading = story.Challenge.Values[0];
            server.PlayerMan.SetAttachedEntity(session, null);
            story.AwaySince = timing.CurTime - TimeSpan.FromSeconds(121);
        });
        await pair.RunTicksSync(2 * timing.TickRate);
        await server.WaitAssertion(() =>
        {
            Assert.That(story.Scene, Is.Null);
            Assert.That(story.Dormant, Is.True);
            server.PlayerMan.SetAttachedEntity(session, actor);
        });
        await pair.RunTicksSync(2 * timing.TickRate);
        await server.WaitAssertion(() =>
        {
            Assert.That(story.Scene, Is.Not.Null);
            Assert.That(story.Challenge.Values[0], Is.EqualTo(reading));
            Click(story, 1);
            Assert.That(story.Challenge.Seen, Is.EqualTo(3));
            entities.DeleteEntity(story.Target(2));
        });
        await pair.RunTicksSync(2 * timing.TickRate);
        await server.WaitAssertion(() =>
        {
            Assert.That(story.AtBoards, Is.True);
            Assert.That(story.Scene, Is.Null);
            Assert.That(story.Challenge.Seen, Is.EqualTo(3));
            Assert.That(story.Challenge.Values[0], Is.EqualTo(reading));
            transform.SetCoordinates(actor, site.At(2));
            bells.ActInStory(story, actor, session.UserId, StoryAction.Act);
            transform.SetCoordinates(actor, site.At(1));
            bells.ActInStory(story, actor, session.UserId, (StoryAction) ((int) StoryAction.First + story.Challenge.Target));
            Assert.That(story.Stage, Is.EqualTo(1));
            Assert.That(story.AtBoards, Is.False);
            Assert.That(story.Scene, Is.Not.Null);
            Assert.That(other.Challenge.Seen, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(0)]
    [TestCase(2)]
    public async Task JournalRequiresOriginalEvidenceAtTheChosenPostAndSurvivesRespawn(int ending)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var rate = timing.TickRate;
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var client = pair.Client;
        var (actor, p, ward) = await StoryTestSettlement.Create(pair);
        var id = session.UserId;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var transform = server.System<SharedTransformSystem>();
        PersonalStory story = null!;
        StoryReader reader = null!;
        await server.WaitAssertion(() =>
        {
            reader = bells.Reader(id);
            bells.StoryOffers(reader, actor);
            Assert.That(reader.Offers.Select(o => o.Kind.Calling).Distinct().Count(), Is.EqualTo(3));
            Assert.That(reader.Offers.Select(o => o.Start).Distinct().Count(), Is.EqualTo(3));
            reader.Offers[0] = new StoryLead(701, proto.Index<PersonalStoryPrototype>("S49"), p);
            bells.ReadStories(actor);
        });
        await pair.RunTicksSync(16);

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

        var guestId = new NetUserId(Guid.NewGuid());
        await Press("Adopt", 2);
        await server.WaitAssertion(() =>
        {
            story = reader.Active!;
            Assert.That(story.Kind.ID, Is.EqualTo("S49"));
            var guest = bells.Reader(guestId);
            guest.JoinedAt = 3600;
            Assert.That(bells.EntryStage(guest), Is.EqualTo(1));
            guest.Offers.Add(story.Lead);
            Assert.That(bells.AdoptStory(actor, guestId, story.Lead), Is.False);
            bells.StoryOffers(guest, actor);
            Assert.That(guest.Offers.All(o => o.Kind.ID != "S49"), Is.True);
            Assert.That(bells.StoryPages(actor, guestId).All(page => page.Id != story.Lead.Id), Is.True);

            story.Companion = guestId;
            story.MissingSince = TimeSpan.Zero;
            Assert.That(story.HasChoice(guestId, TimeSpan.FromSeconds(200)), Is.False);
            story.Handover = true;
            Assert.That(story.HasChoice(guestId, TimeSpan.FromSeconds(89)), Is.False);
            Assert.That(story.HasChoice(guestId, TimeSpan.FromSeconds(90)), Is.True);
            guest.Active = story;
            bells.ReadStories(actor);
        });
        await pair.RunTicksSync(16);
        await Press("Dismiss", 2);
        await Press("Pause");
        await server.WaitAssertion(() =>
        {
            Assert.That(story.Paused, Is.True);
            Assert.That(entities.EntityQuery<StoryClueComponent>().Any(), Is.False);
        });
        await Press("Resume");
        await server.WaitAssertion(() =>
        {
            Assert.That(story.Companion, Is.Null);
            Assert.That(story.Handover, Is.False);
            Assert.That(bells.Reader(guestId).Active, Is.Null);
            Assert.That(reader.Active, Is.SameAs(story));
            Assert.That(story.Stage, Is.Zero);
            bells.ActInStory(story, actor, id, StoryAction.First);
            Assert.That(story.Challenge.Progress, Is.Zero);
            for (var stage = 0; stage < 2; stage++)
            {
                var moves = story.Challenge.Pattern.Take(story.Challenge.Goal).ToArray();
                Assert.That(story.Scene, Is.Not.Null);
                var target = story.Target(1);
                var at = entities.GetComponent<TransformComponent>(target).Coordinates;
                Assert.That((at.Position - story.Project.Center.Position).Length(), Is.AtLeast(8f));
                transform.SetCoordinates(actor, story.Project.At(1));
                bells.ActInStory(story, actor, id, (StoryAction) ((int) StoryAction.First + moves[0]));
                Assert.That(story.Challenge.Progress, Is.Zero);
                transform.SetCoordinates(actor, at);
                foreach (var move in moves)
                    bells.ActInStory(story, actor, id, (StoryAction) ((int) StoryAction.First + move));
                Assert.That(entities.IsQueuedForDeletion(target), Is.True);
                Assert.That(story.Stage, Is.EqualTo(stage + 1));
            }
            Assert.That(story.Trial, Is.EqualTo(StoryTrial.Rush));
            Assert.That(story.Scene!.Distinct().Count(), Is.EqualTo(3));
        });
        var destination = MapCoordinates.Nullspace;
        for (var move = 0; move < 3; move++)
        {
            await pair.RunTicksSync(rate / 2);
            await server.WaitAssertion(() =>
            {
                destination = transform.GetMapCoordinates(story.Target(story.Challenge.Pattern[move]));
            });
            await client.WaitAssertion(() =>
                Assert.That(client.System<FactionRouteSystem>().Waypoint, Is.EqualTo(destination)));
            await server.WaitAssertion(() =>
            {
                var target = story.Target(story.Challenge.Pattern[move]);
                var at = entities.GetComponent<TransformComponent>(target).Coordinates;
                transform.SetCoordinates(actor, at);
                server.System<SharedInteractionSystem>().UserInteraction(actor, at, target);
            });
        }
        await pair.RunTicksSync(rate / 2);
        await client.WaitAssertion(() => Assert.That(client.System<FactionRouteSystem>().Waypoint, Is.Null));
        await server.WaitAssertion(() =>
        {
            destination = transform.GetMapCoordinates(story.Project.Boards[ending]);
        });
        await Press(ending == 0 ? "GuideWest" : "GuideEast");
        await client.WaitAssertion(() => Assert.That(client.System<FactionRouteSystem>().Waypoint, Is.EqualTo(destination)));
        await server.WaitAssertion(() =>
        {
            Assert.That(story.Ending, Is.True);
            Assert.That(story.Scene, Is.Null);
            Assert.That(entities.EntityQuery<StoryClueComponent>().Any(), Is.False);
            Assert.That(server.System<SharedHandsSystem>().IsHolding(actor, story.Evidence), Is.True);
            actor = entities.SpawnEntity("MobHuman", story.Project.At(1));
            server.PlayerMan.SetAttachedEntity(session, actor);
            Assert.That(bells.Reader(id).Active, Is.SameAs(story));
            if (story.Evidence.IsValid())
                entities.DeleteEntity(story.Evidence);
            // A returning owner must immediately revoke an inherited ending, even between server updates.
            story.Companion = guestId;
            bells.Reader(guestId).Active = story;
            story.Handover = true;
            story.MissingSince = timing.CurTime - TimeSpan.FromSeconds(91);
            Assert.That(story.HasChoice(guestId, timing.CurTime), Is.True);
            Assert.That(bells.StoryPages(actor, guestId).SelectMany(page => page.Actions)
                .Any(action => action.Action == StoryAction.Recover), Is.False);
            Assert.That(bells.RecoverEvidence(story, actor, id), Is.True);
            Assert.That(bells.RecoverEvidence(story, actor, id), Is.False);
            Assert.That(bells.DeliverStory(story, actor, id, ending), Is.False);
            transform.SetCoordinates(actor, story.Project.At(ending));
            Assert.That(bells.DeliverStory(story, actor, id, 2 - ending), Is.False);
        });
        await pair.RunTicksSync(16);
        await server.WaitAssertion(() =>
        {
            server.System<SharedInteractionSystem>().UserInteraction(actor, story.Project.At(ending), story.Project.Boards[ending]);
        });
        await pair.RunTicksSync(16);
        await Press(ending == 0 ? "DeliverWest" : "DeliverEast", 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.StoryCount, Is.EqualTo(1));
            Assert.That(reader.Completed, Is.EqualTo(1));
            Assert.That(reader.History, Has.Count.EqualTo(1));
            for (var i = 0; i < 3; i++)
                Assert.That(reader.History[0], Does.Contain(Loc.GetString($"story-note-S49-{i}")));
            Assert.That(bells.Reader(guestId).History, Has.Count.EqualTo(1));
            Assert.That(bells.Reader(guestId).Completed, Is.Zero);
            Assert.That(bells.Reader(guestId).Active, Is.Null);
            Assert.That(entities.EntityExists(story.Evidence), Is.False);
            Assert.That(bells.DeliverStory(story, actor, id, ending), Is.False);
            Assert.That(story.Project.Reserve, Is.EqualTo(ending == 0 ? 1 : 0));
            Assert.That(story.Project.ExtraSeats, Is.EqualTo(ending == 2 ? 1 : 0));
            Assert.That(reader.Offers.Count, Is.EqualTo(3));
            Assert.That(reader.Offers.All(o => o.Kind.Calling != story.Kind.Calling), Is.True);
            entities.GetComponent<MagicBarrierComponent>(ward).Stability = 0;
        });
        await pair.RunTicksSync(rate * 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.EntryStage(reader), Is.EqualTo(2));
            Assert.That(bells.AdoptStory(actor, id, reader.Offers[0]), Is.True);
            Assert.That(reader.Active!.Stage, Is.EqualTo(2));
            story = reader.Active!;
            Assert.That(story.Scene, Is.Not.Null);
            if (ending == 0)
                entities.DeleteEntity(story.Target(1));
            bells.ReadStories(actor);
        });
        await pair.RunTicksSync(rate * 2);
        if (ending != 0)
            await Press("Relocate", 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(story.Stage, Is.EqualTo(2));
            Assert.That(story.AtBoards, Is.True);
            Assert.That(story.Scene, Is.Null);
            Assert.That(story.Target(1), Is.EqualTo(story.Project.Boards[1]));
            Assert.That(entities.EntityQuery<StoryClueComponent>().Any(), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
