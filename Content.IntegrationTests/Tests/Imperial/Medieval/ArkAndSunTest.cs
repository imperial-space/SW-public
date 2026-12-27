using System.Linq;
using System.Numerics;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Server.MagicBarrier;
using Content.Server.RoundEnd;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Stacks;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests.Imperial.Medieval.RescueTestTools;
using static Content.Server.Imperial.Medieval.LastBells.LastBellsSystem;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class ArkAndSunTest
{
    [Test]
    public async Task EmergencyBoatUsesTheIntactSideAndTakesAPatientWithoutLosingTheFirstCrossing()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var (actor, p, ward) = await StoryTestSettlement.Create(pair, RescueKind.Ark);
        var board = new Board(pair, actor);
        var user = pair.Client.Session!.UserId;
        var ark = p.Ark;
        var side = 0;
        var victim = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            Tested(p);
            p.Branch = 1;
            var first = Survivor(pair, p.Center);
            victim = Survivor(pair, p.Center);
            Assert.That(Work(1, RescueAction.Launch), Is.True);
            Assert.That(Work(1, RescueAction.Depart), Is.False);
            entities.EventBus.RaiseEvent(EventSource.Local, new MagicBarrierFallenEvent(ward));
            p.Boarding.Add(first);
            Assert.That(Work(1, RescueAction.Depart), Is.True);
            side = 2 - ark.Leak;
            Assert.That(Work(side, RescueAction.Caulk), Is.False);
            Assert.That(Work(side, RescueAction.Rig), Is.False);
            p.Deadline = TimeSpan.FromSeconds(-1);
            bells.TickRescue(p);
            Assert.That(entities.HasComponent<EvacuatedPassengerComponent>(first), Is.True);
            Assert.That(ark.Broken, Is.True);
            Assert.That(ark.Davit, Is.EqualTo(side));
            Assert.That(Work(1, RescueAction.Enter), Is.False);
            Assert.That(Work(ark.Leak, RescueAction.Rig), Is.False);
            Assert.That(p.Passengers.Count, Is.EqualTo(1));
        });

        await board.Open(p.Boards[side]);
        await board.Inspect(chart =>
        {
            Assert.That(chart.Pier!.Broken, Is.True);
            Assert.That(chart.Pier.Davit, Is.EqualTo(side));
            Assert.That(chart.Pier.Leak, Is.EqualTo(2 - side));
        });
        await board.Press("rescue-action-rig");
        await pair.RunTicksSync(timing.TickRate * 7);
        await server.WaitAssertion(() =>
        {
            Assert.That(ark.Rigged, Is.True);
            Assert.That(entities.EntityExists(ark.Wheel), Is.True);
            Assert.That(Work(side, RescueAction.Rig), Is.False);
        });
        await board.Open(ark.Wheel);
        await board.Press("rescue-action-joinskiff");
        await board.Press("rescue-action-leaveskiff");
        await server.WaitAssertion(() =>
        {
            Assert.That(ark.Sailing, Is.EqualTo(default(TimeSpan)));
            Assert.That(ark.Crew, Is.Empty);
            Assert.That(ark.Rigged, Is.True);
        });
        await board.Press("rescue-action-joinskiff");
        await server.WaitAssertion(() =>
        {
            Assert.That(ark.Crew.Single(), Is.EqualTo(actor));
            Assert.That(ark.Sailing, Is.GreaterThan(timing.CurTime + TimeSpan.FromSeconds(13)));
            Assert.That(Work(side, RescueAction.JoinSkiff), Is.False);
            var transform = server.System<SharedTransformSystem>();
            transform.SetCoordinates(victim, p.At(side).Offset(Vector2.UnitX));
            server.System<MobStateSystem>().ChangeMobState(victim, MobState.Critical);
            Assert.That(server.System<PullingSystem>().TryStartPull(actor, victim), Is.True);
            ark.Sailing = TimeSpan.FromSeconds(-1);
            bells.TickRescue(p);
            Assert.That(ark.Launched, Is.EqualTo(1));
            Assert.That(ark.Rescued, Is.EqualTo(2));
            Assert.That(ark.Rigged, Is.False);
            Assert.That(ark.Davit, Is.EqualTo(-1));
            Assert.That(entities.HasComponent<EvacuatedPassengerComponent>(actor), Is.True);
            Assert.That(entities.HasComponent<EvacuatedPassengerComponent>(victim), Is.True);
            Assert.That(Work(side, RescueAction.Rig), Is.False);
            Assert.That(Work(side, RescueAction.JoinSkiff), Is.False);
            bells.TickRescue(p);
            Assert.That(p.Passengers.Count, Is.EqualTo(3));
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("rescue-total", ("count", 3))));
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("rescue-skiff-result", ("trips", 1), ("count", 2))));
            Assert.That(server.System<RoundEndSystem>().IsRoundEndRequested(), Is.False);
        });
        await pair.CleanReturnAsync();

        bool Work(int post, RescueAction action) => bells.ApplyWork(p, post, actor, action, user);
    }

    [Test]
    public async Task EmptyTripsBracesCaulkingRepairsAndPassengerListsAreIndependent()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var bells = server.System<LastBellsSystem>();
        var (actor, p, ward) = await StoryTestSettlement.Create(pair, RescueKind.Ark);
        var user = pair.Client.Session!.UserId;
        var ark = p.Ark;
        await server.WaitAssertion(() =>
        {
            Tested(p);
            p.Branch = 0;
            server.EntMan.EventBus.RaiseEvent(EventSource.Local, new MagicBarrierFallenEvent(ward));
            Assert.That(Work(1, RescueAction.Launch), Is.True);
            Depart();
            p.Boarding.Clear();
            Sail();
            Assert.That(ark.Davit, Is.EqualTo(-1));
            Assert.That(p.Trips, Is.Zero);
            Depart();
            p.Reinforced = true;
            Sail();
            Assert.That(ark.Broken || p.Reinforced, Is.False);
            Depart();
            Assert.That(Work(ark.Leak, RescueAction.Caulk), Is.True);
            Assert.That(Work(0, RescueAction.Caulk), Is.False);
            Sail();
            Assert.That(ark.Broken, Is.False);
            Depart();
            Sail();
            Assert.That(ark.Broken, Is.True);
            var side = ark.Davit;
            Assert.That(Work(side, RescueAction.Rig), Is.True);
            Assert.That(Work(ark.Leak, RescueAction.Patch), Is.False);
            var wood = server.EntMan.SpawnEntity("MaterialWoodPlank", p.Center);
            server.System<SharedStackSystem>().SetCount(wood, 3);
            Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, wood), Is.True);
            var broken = ark.Leak;
            Assert.That(Work(broken, RescueAction.Patch), Is.True);
            Assert.That(Work(broken, RescueAction.Patch), Is.False);
            Assert.That(server.EntMan.GetComponent<StackComponent>(wood).Count, Is.EqualTo(1));
            Assert.That(ark.Broken, Is.False);
            Assert.That(ark.Rigged, Is.True);
            Assert.That(Work(1, RescueAction.Enter), Is.True);
            Assert.That(Work(side, RescueAction.JoinSkiff), Is.False);
            Assert.That(Work(1, RescueAction.Cancel), Is.True);
            Assert.That(Work(side, RescueAction.JoinSkiff), Is.True);
            Assert.That(Work(1, RescueAction.Enter), Is.False);
            bells.TickRescue(p);
            Assert.That(ark.Crew, Is.Empty);
            Assert.That(ark.Rigged, Is.True);
            Depart();
            Sail();
            Assert.That(Work(ark.Leak, RescueAction.Refit), Is.True);
            Assert.That(ark.Broken, Is.False);
            Assert.That(p.Trips, Is.EqualTo(4));
            Assert.That(ark.Launched, Is.Zero);
        });
        await pair.CleanReturnAsync();

        bool Work(int post, RescueAction action) => bells.ApplyWork(p, post, actor, action, user);

        void Depart()
        {
            p.Next = default;
            p.Boarding.Add(Survivor(pair, p.Center));
            Assert.That(Work(1, RescueAction.Depart), Is.True);
        }

        void Sail()
        {
            p.Deadline = TimeSpan.FromSeconds(-1);
            bells.TickRescue(p);
        }
    }

    [TestCase(0)]
    [TestCase(1)]
    public async Task CrystalUsesTheReflectedOrderAndHonoursTheChosenShape(int branch)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var (actor, p, ward) = await StoryTestSettlement.Create(pair, RescueKind.Sun);
        var board = new Board(pair, actor);
        var user = pair.Client.Session!.UserId;
        var sun = p.Sun;
        var transform = server.System<SharedTransformSystem>();
        Project west = null!;
        Project east = null!;
        EntityUid crystal = default;
        await server.WaitAssertion(() =>
        {
            west = bells.PlaceProject(RescueKind.Ark, p.Center.Offset(-Vector2.UnitX * 24), new Random(2));
            east = bells.PlaceProject(RescueKind.City, p.Center.Offset(Vector2.UnitX * 40), new Random(3));
            Tested(p);
        });
        await board.Open(p.Boards[1]);
        await board.Inspect(chart =>
        {
            Assert.That(chart.Sun!.Branch, Is.EqualTo(-1));
            Assert.That(chart.Sun.Direction, Is.EqualTo(new Vector2(-24, 0)));
        });
        await board.Press(branch == 0 ? "rescue-sun-first" : "rescue-sun-second");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Branch, Is.EqualTo(branch));
            Assert.That(bells.ApplyWork(p, 1, actor, RescueAction.Launch, user), Is.True);
            Assert.That(sun.Crystals, Is.Empty);
            entities.EventBus.RaiseEvent(EventSource.Local, new MagicBarrierFallenEvent(ward));
            bells.TickRescue(p);
            Assert.That(sun.Crystals.Keys, Is.EquivalentTo(new[] { west, east }));
            crystal = sun.Crystals[east];
            Assert.That(bells.ApplyWork(p, 1, actor, RescueAction.Redirect, user), Is.False);
            Check(new Vector2(-14, 0), branch == 1);
            Check(new Vector2(0, 7), branch == 0);
            Check(new Vector2(14, 0), false);
            p.Next = timing.CurTime + TimeSpan.FromSeconds(33);
        });

        await board.Open(crystal);
        await board.Inspect(chart =>
        {
            Assert.That(chart.Sun!.Due, Is.True);
            Assert.That(chart.Sun.Mirror, Is.Zero);
            Assert.That(chart.Sun.Alternative.HasValue, Is.EqualTo(branch == 1));
            if (branch == 1)
                Assert.That(chart.Sun.Alternative!.Value.X, Is.EqualTo(36));
        });
        await PressGlyph(sun.Pattern[0]);
        await server.WaitAssertion(() =>
        {
            Assert.That(sun.Operators.ContainsKey(actor), Is.False);
            Assert.That(sun.RemoteShifts, Is.Zero);
        });
        foreach (var rune in sun.Pattern.Reverse().ToArray())
            await PressGlyph(rune);
        await board.Press(branch == 0 ? "rescue-action-holdlight" : "rescue-action-redirect");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Step, Is.EqualTo(1));
            Assert.That(p.Missed, Is.Zero);
            Assert.That(sun.Operators, Is.Empty);
            Assert.That(sun.RemoteShifts, Is.EqualTo(1));
            Assert.That(sun.Turns, Is.EqualTo(branch));
            Assert.That(p.Next, Is.GreaterThan(timing.CurTime + TimeSpan.FromSeconds(88)));
            Assert.That(bells.ApplyWork(p, 2, actor, RescueAction.Maintain, user), Is.False);
            if (branch == 1)
            {
                Assert.That(sun.Target, Is.SameAs(east));
                Assert.That(sun.Fade, Is.GreaterThan(timing.CurTime + TimeSpan.FromSeconds(13)));
                Check(new Vector2(14, 0), true);
                Check(new Vector2(14, 3), false);
                Check(new Vector2(-14, 0), true);
                sun.Fade = TimeSpan.FromSeconds(-1);
                bells.TickRescue(p);
                Check(new Vector2(-14, 0), false);
                Check(new Vector2(14, 0), true);
                Check(new Vector2(40, 0), false);
            }
            else
            {
                Assert.That(sun.Target, Is.Null);
                Check(new Vector2(0, 7), true);
                Check(new Vector2(14, 0), false);
            }
            for (var i = 0; i < 3; i++)
            {
                p.Next = default;
                bells.TickRescue(p);
                Check(new Vector2(7, 0), i < 2);
            }
            Check(Vector2.Zero, true);
            entities.DeleteEntity(crystal);
            bells.TickRescue(p);
            Assert.That(sun.Crystals[east], Is.Not.EqualTo(crystal));
            crystal = sun.Crystals[east];
        });
        await board.Open(crystal);
        await board.Inspect(chart => Assert.That(chart.Sun!.Dark, Is.True));
        foreach (var rune in sun.Pattern.Reverse().ToArray())
            await PressGlyph(rune);
        await board.Press("rescue-action-holdlight");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Missed, Is.Zero);
            Assert.That(sun.RemoteShifts, Is.EqualTo(2));
            Check(new Vector2(7, 0), true);
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("rescue-sun-result", ("shifts", 2), ("turns", branch))));
            Assert.That(server.System<RoundEndSystem>().IsRoundEndRequested(), Is.False);
            p.Next = timing.CurTime + TimeSpan.FromSeconds(32);
            transform.SetCoordinates(actor, entities.GetComponent<TransformComponent>(crystal).Coordinates);
        });
        await pair.RunTicksSync(timing.TickRate + 1);
        foreach (var rune in sun.Pattern.Reverse().ToArray())
            await PressGlyph(rune);
        await server.WaitAssertion(() =>
        {
            // A local helper finishes while a remote operator has a confirmation button on screen.
            Assert.That(sun.Operators[actor].Step, Is.EqualTo(3));
            var helper = Survivor(pair, p.At(0));
            Assert.That(server.System<Content.Server.Mind.MindSystem>().TryGetMind(helper, out _, out var mind), Is.True);
            Assert.That(bells.ApplyWork(p, 0, helper, RescueAction.Maintain, mind!.UserId!.Value), Is.True);
            Assert.That(sun.Operators, Is.Empty);
        });
        await board.Press("rescue-action-holdlight");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Step, Is.EqualTo(3));
            Assert.That(sun.RemoteShifts, Is.EqualTo(2));
        });
        await pair.CleanReturnAsync();

        Task PressGlyph(RescueAction rune) => board.Press("rescue-action-" + rune.ToString().ToLowerInvariant());

        void Check(Vector2 offset, bool sheltered)
        {
            transform.SetCoordinates(actor, p.Center.Offset(offset));
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("rescue-total", ("count", sheltered ? 1 : 0))),
                offset.ToString());
        }
    }
}
