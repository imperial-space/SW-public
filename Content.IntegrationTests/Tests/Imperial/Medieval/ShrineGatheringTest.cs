using System.Linq;
using System.Numerics;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Server.Mind;
using Content.Server.Roles.Jobs;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Additions;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests.Imperial.Medieval.RescueTestTools;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class ShrineGatheringTest
{
    [Test]
    public async Task WatchRequiresTheSignalAndProtectsOneVolunteerAgainstOneHostileHit()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        await server.WaitAssertion(() =>
        {
            var start = project.Center.Offset(-Vector2.UnitY * 3);
            var end = start.Offset(Vector2.UnitX * 22);
            var destination = entities.SpawnEntity("MedievalNineShrine", end);
            var move = server.System<SharedTransformSystem>();
            move.SetCoordinates(actor, start);
            var p = bells.Swear(actor, Patron.Valtor)!;
            Assert.That(bells.DoDeed(p, project.Shrine), Is.True);
            move.SetCoordinates(actor, start.Offset(5 * Vector2.UnitX));
            move.SetCoordinates(actor, start);
            Assert.That(p.Watch, Is.Null, "Leaving between ticks must break the watch");
            Assert.That(bells.DoDeed(p, project.Shrine), Is.True);
            p.Started -= TimeSpan.FromSeconds(21);
            bells.TickDeeds();
            Assert.That(p.Stage, Is.EqualTo(1));
            p.Stage = 2;
            Assert.That(bells.DoDeed(p, project.Shrine), Is.True);
            p.Started -= TimeSpan.FromSeconds(13);
            move.SetCoordinates(actor, end);
            Assert.That(p.Watch, Is.Null, "Clock alone does not grant departure permission");
            Assert.That(bells.DoDeed(p, destination), Is.True, "The new book starts a fresh watch");
            Assert.That(p.Vow.Passed, Is.False);
            Assert.That(p.Watch!.Signal, Is.False);
            move.SetCoordinates(actor, start);
            Assert.That(bells.DoDeed(p, project.Shrine), Is.True);
            var watch = p.Watch!;
            var guest = Survivor(pair, start.Offset(Vector2.UnitX));
            var stranger = Survivor(pair, start.Offset(-Vector2.UnitX));
            Assert.That(bells.JoinWatch(watch, actor, project.Shrine), Is.False);
            Assert.That(bells.JoinWatch(watch, guest, project.Shrine), Is.True);
            Assert.That(bells.JoinWatch(watch, stranger, project.Shrine), Is.False);
            p.Started -= TimeSpan.FromSeconds(13);
            bells.TickDeeds();
            Assert.That(watch.Signal, Is.False);
            move.SetCoordinates(guest, start.Offset(Vector2.UnitX * 7));
            bells.TickDeeds();
            Assert.That(watch.Signal, Is.True);

            var foe = entities.SpawnEntity("MobHuman", start);
            entities.EnsureComponent<RoadThreatComponent>(foe);
            var damage = new DamageSpecifier(server.ResolveDependency<IPrototypeManager>().Index<DamageTypePrototype>("Blunt"), 10);
            bool Blocked(EntityUid target, EntityUid attacker)
            {
                var hit = new BeforeDamageChangedEvent(damage, attacker);
                entities.EventBus.RaiseLocalEvent(target, ref hit);
                return hit.Cancelled;
            }

            Assert.That(Blocked(guest, foe), Is.True, "New spawn protection must preserve the watch charge");
            entities.RemoveComponent<ShieldOnStartupComponent>(guest);
            entities.RemoveComponent<ShieldOnStartupComponent>(stranger);
            Assert.That(Blocked(guest, stranger), Is.False);
            Assert.That(Blocked(stranger, foe), Is.False);
            Assert.That(Blocked(guest, foe), Is.True);
            Assert.That(Blocked(guest, foe), Is.False);
            move.SetCoordinates(guest, end.Offset(Vector2.UnitY));
            move.SetCoordinates(actor, end);
            Assert.That(bells.DoDeed(p, destination), Is.True);
            Assert.That(p.Watch, Is.Null);
            Assert.That(p.Vow.Passed, Is.True);
            Assert.That(bells.JoinWatch(watch, stranger, project.Shrine), Is.False);
            Assert.That(Summary(pair), Does.Contain(Result(pairs: 1, hits: 1)));
        });
        await pair.RunTicksSync(16);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task StalledVolunteerCannotPinTheGuardOrKeepTheirShield()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        await server.WaitAssertion(() =>
        {
            var start = project.Center.Offset(-Vector2.UnitY * 3);
            var end = start.Offset(Vector2.UnitX * 22);
            var move = server.System<SharedTransformSystem>();
            move.SetCoordinates(actor, start);
            var p = bells.Swear(actor, Patron.Valtor)!;
            p.Stage = 2;
            Assert.That(bells.DoDeed(p, project.Shrine), Is.False);
            var destination = entities.SpawnEntity("MedievalNineShrine", end);
            Assert.That(bells.DoDeed(p, project.Shrine), Is.True);
            var guest = Survivor(pair, start.Offset(Vector2.UnitX));
            var watch = p.Watch!;
            Assert.That(bells.JoinWatch(watch, guest, project.Shrine), Is.True);
            p.Started -= TimeSpan.FromSeconds(31);
            bells.TickDeeds();
            Assert.That(watch.Signal, Is.True);
            Assert.That(watch.Account, Is.Null);
            move.SetCoordinates(actor, end);
            Assert.That(bells.DoDeed(p, destination), Is.True);
            Assert.That(p.Vow.Passed, Is.True);
        });
        await pair.RunTicksSync(16);
        await pair.CleanReturnAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task SharedTallyNeedsTwoTradesAndCanContinueAfterTheGuestLeaves(bool stays)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        var hands = server.System<SharedHandsSystem>();
        var move = server.System<SharedTransformSystem>();
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        await server.WaitAssertion(() =>
        {
            var minds = server.System<MindSystem>();
            void GiveJob(EntityUid person, string job)
            {
                if (!minds.TryGetMind(person, out var mind, out _))
                {
                    mind = minds.CreateMind(null).Owner;
                    minds.TransferTo(mind, person);
                }
                server.System<JobSystem>().MindAddJob(mind, job);
            }

            move.SetCoordinates(actor, at);
            server.PlayerMan.SetAttachedEntity(session, null);
            GiveJob(actor, "MedievalInnkeeper");
            entities.SpawnEntity("MedievalNineShrine", at.Offset(20 * Vector2.UnitX));
            server.PlayerMan.SetAttachedEntity(session, actor);
            var guest = Survivor(pair, at.Offset(Vector2.UnitX));
            GiveJob(guest, "MedievalTraveller");
            var secondCook = Survivor(pair, at.Offset(Vector2.UnitY));
            GiveJob(secondCook, "MedievalInnkeeper");
            var inn = entities.SpawnEntity("MedievalTavernBook", at.Offset(3 * Vector2.UnitX));
            bells.FindTaverns();
            var book = bells.Taverns.Single(t => t.Book == inn);
            var points = book.Points;
            var p = bells.Swear(actor, Patron.Nexar)!;
            var bread = entities.SpawnEntity("MedievalFoodBreadRye", at);
            bells.MarkDish(actor, bread);
            Assert.That(hands.TryPickup(actor, bread), Is.True);
            var system = server.System<HungerSystem>();
            var hunger = entities.EnsureComponent<HungerComponent>(guest);
            system.SetHunger(guest, 100, hunger);
            Assert.That(bells.DoDeed(p, project.Shrine), Is.True);
            Assert.That(p.Stage, Is.Zero);
            var table = p.Table!;
            Assert.That(bells.JoinTable(table, actor, project.Shrine), Is.False);
            Assert.That(bells.JoinTable(table, secondCook, project.Shrine), Is.False);
            Assert.That(bells.JoinTable(table, guest, project.Shrine), Is.True);
            Assert.That(system.GetHunger(hunger), Is.EqualTo(115).Within(0.01));
            Assert.That(bells.JoinTable(table, guest, project.Shrine), Is.False);
            Assert.That(p.Stage, Is.EqualTo(1));
            Assert.That(bells.ResolveSeal(p, project.Shrine, (ShrineAction) ((int) ShrineAction.SignA + (p.Seal + 1) % 3)), Is.True);
            Assert.That(book.Points, Is.EqualTo(points));
            if (!stays)
                move.SetCoordinates(guest, at.Offset(Vector2.UnitX * 10));
            Assert.That(bells.ResolveSeal(p, project.Shrine, (ShrineAction) ((int) ShrineAction.SignA + p.Seal)), Is.True);
            Assert.That(p.Stage, Is.EqualTo(2));
            Assert.That(p.Table, Is.Null);
            Assert.That(bells.Shielded(guest, Disaster.Ash), Is.EqualTo(stays));
            Assert.That(bells.Shielded(actor, Disaster.Night), Is.EqualTo(stays));
            Assert.That(bells.Shielded(actor, Disaster.Quake), Is.False);
            Assert.That(book.Points, Is.EqualTo(points + (stays ? 1 : 0)));
            Assert.That(bells.ResolveSeal(p, project.Shrine, ShrineAction.SignA), Is.False);
            Assert.That(book.Points, Is.EqualTo(points + (stays ? 1 : 0)));
            if (stays)
                Assert.That(Summary(pair), Does.Contain(Result(tables: 1)));
        });
        await pair.RunTicksSync(16);
        await pair.CleanReturnAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task SupperWindowReservesTheSelectedUseAndNeverFeedsTheDonor(bool build)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        LastBellsSystem.Pilgrim p = null!;
        LastBellsSystem.Need food = null!;
        var bread = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            server.System<SharedTransformSystem>().SetCoordinates(actor, at);
            project.Needs = LastBellsSystem.Bill(project.Kind, 1);
            food = project.Needs.SelectMany(row => row).Single(n => n.Material == Supply.Food);
            p = bells.Swear(actor, Patron.Nexar)!;
            p.Stage = 2;
            bread = entities.SpawnEntity("MedievalFoodBreadRye", at);
            Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, bread), Is.True);
        });
        await pair.RunTicksSync(16);
        await server.WaitAssertion(() => server.System<SharedInteractionSystem>().UserInteraction(actor, at, project.Shrine));
        await pair.RunTicksSync(16);
        if (build)
        {
            await Press("nine-table-supply");
            await server.WaitAssertion(() => food.Remaining = 0);
            await Press("nine-confirm");
            await server.WaitAssertion(() =>
            {
                Assert.That(p.Stage, Is.EqualTo(2));
                Assert.That(entities.EntityExists(bread), Is.True);
                food.Remaining = food.Amount;
            });
            await pair.RunTicksSync(120);
        }
        await Press(build ? "nine-table-supply" : "nine-late-leave");
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Vow.Passed, Is.True);
            Assert.That(entities.EntityExists(bread), Is.False);
            Assert.That(food.Remaining, Is.EqualTo(food.Amount - (build ? 1 : 0)));
            Assert.That(project.Expansion, Is.EqualTo(1));
            Assert.That(bells.EatLate(project.Shrine, actor), Is.False);
            var guest = Survivor(pair, at.Offset(Vector2.UnitX));
            var other = Survivor(pair, at.Offset(Vector2.UnitY));
            Assert.That(bells.EatLate(project.Shrine, guest), Is.EqualTo(!build));
            Assert.That(bells.EatLate(project.Shrine, guest), Is.False);
            Assert.That(bells.EatLate(project.Shrine, other), Is.False);
            Assert.That(bells.Shielded(guest, Disaster.Ash), Is.EqualTo(!build));
            Assert.That(Summary(pair), Does.Contain(build ? Result(stores: 1) : Result(late: 1)));
        });
        await pair.RunTicksSync(16);
        await pair.CleanReturnAsync();

        Task Press(string label) => DivineElectionTest.PressShrine(pair, label);
    }

    [Test]
    public async Task TravellerWithoutAVowCanTakeSupperFromTheBookOnce()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        var time = server.ResolveDependency<IGameTiming>();
        var donor = new NetUserId(Guid.NewGuid());
        await server.WaitAssertion(() =>
        {
            server.System<SharedTransformSystem>().SetCoordinates(actor, at);
            Assert.That(bells.CurrentVow(actor), Is.Null);
            bells.LeaveSupper(project.Shrine, donor, time.CurTime);
            Assert.That(bells.EatLate(project.Shrine, actor), Is.False);
            bells.LeaveSupper(project.Shrine, donor, time.CurTime + TimeSpan.FromMinutes(10));
            bells.LeaveSupper(project.Shrine, new NetUserId(Guid.NewGuid()), time.CurTime + TimeSpan.FromMinutes(10));
            var hunger = entities.EnsureComponent<HungerComponent>(actor);
            server.System<HungerSystem>().SetHunger(actor, 100, hunger);
        });
        await pair.RunTicksSync(16);
        await server.WaitAssertion(() => server.System<SharedInteractionSystem>().UserInteraction(actor, at, project.Shrine));
        await pair.RunTicksSync(16);
        await DivineElectionTest.PressShrine(pair, "nine-late-eat");
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.CurrentVow(actor), Is.Null);
            Assert.That(server.System<HungerSystem>().GetHunger(entities.GetComponent<HungerComponent>(actor)),
                Is.EqualTo(130).Within(1));
            Assert.That(bells.EatLate(project.Shrine, actor), Is.False);
            Assert.That(bells.Shielded(actor, Disaster.Night), Is.True);
            Assert.That(bells.EatLate(project.Shrine, Survivor(pair, at.Offset(Vector2.UnitY))), Is.True);
            Assert.That(Summary(pair), Does.Contain(Result(late: 2)));
        });
        await pair.RunTicksSync(16);
        await pair.CleanReturnAsync();
    }

    private static string Result(int pairs = 0, int hits = 0, int tables = 0, int late = 0, int stores = 0) =>
        Loc.GetString("nine-gatherings", ("pairs", pairs), ("hits", hits), ("tables", tables),
            ("late", late), ("stores", stores));
}
