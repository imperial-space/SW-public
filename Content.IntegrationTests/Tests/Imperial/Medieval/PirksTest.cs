using System.Linq;
using System.Numerics;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Shared._CP14.Workbench;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.ArmorIntegrity;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Imperial.Medieval.SmithingSystem.Events;
using Content.Shared.Interaction;
using Content.Shared.Stacks;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Timing;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests.Imperial.Medieval.RescueTestTools;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class PirksTest
{
    internal static ShrineAction[] Solution(LastBellsSystem.Forging piece)
    {
        for (var a = 0; a < 3; a++)
        for (var b = 0; b < 3; b++)
        for (var c = 0; c < 3; c++)
        {
            if ((piece.Links[0] + a + b) % 3 != 0 || (piece.Links[1] + a + b + c) % 3 != 0 ||
                (piece.Links[2] + b + c) % 3 != 0)
                continue;
            return Enumerable.Repeat(ShrineAction.StrikeLeft, a)
                .Concat(Enumerable.Repeat(ShrineAction.StrikeCenter, b))
                .Concat(Enumerable.Repeat(ShrineAction.StrikeRight, c)).ToArray();
        }
        throw new AssertionException("Unsolvable bracket");
    }

    [Test]
    public void EveryPositionCanBeStraightened()
    {
        for (var i = 0; i < 27; i++)
        {
            var piece = new LastBellsSystem.Forging(EntityUid.Invalid);
            piece.Links[0] = i / 9;
            piece.Links[1] = i / 3 % 3;
            piece.Links[2] = i % 3;
            foreach (var hit in Solution(piece))
                piece.Strike((int) hit - (int) ShrineAction.StrikeLeft);
            Assert.That(piece.Straight, Is.True);
        }
    }

    [TestCase(25)]
    [TestCase(10)]
    public async Task RealAnvilAndBenchProductsGoToDistinctCustomersAndArmourMustComeBack(int damage)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var rate = server.ResolveDependency<IGameTiming>().TickRate;
        var hands = server.System<SharedHandsSystem>();
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.City);
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        var customer = EntityUid.Invalid;
        var other = EntityUid.Invalid;
        var chest = EntityUid.Invalid;
        var hammer = EntityUid.Invalid;
        LastBellsSystem.Pilgrim p = null!;

        EntityUid Bench()
        {
            var item = entities.SpawnEntity("MedievalSewingNeedle", at);
            entities.EventBus.RaiseLocalEvent(actor,
                new CP14WorkbenchCraftedEvent("MedievalSewingNeedle", "MedievalSewingNeedle", item, project.Shrine));
            return item;
        }

        void Forge(int score)
        {
            var piece = entities.SpawnEntity("WorkpieceMedievalDagger", at);
            var ev = new SmithingCompleteEvent(score, actor);
            entities.EventBus.RaiseLocalEvent(piece, ref ev);
        }

        AlternativeVerb? Request(EntityUid user)
        {
            var verbs = new GetVerbsEvent<AlternativeVerb>(user, chest, null, null, true, true, true, []);
            entities.EventBus.RaiseLocalEvent(chest, verbs);
            return verbs.Verbs.SingleOrDefault(x => x.Text == Loc.GetString("nine-smith-request"));
        }

        await server.WaitAssertion(() =>
        {
            server.System<SharedTransformSystem>().SetCoordinates(actor, at);
            p = bells.Swear(actor, Patron.Pirks)!;
            customer = Survivor(pair, at);
            other = Survivor(pair, at);

            Forge(-20);
            Assert.That(p.Forged, Is.Empty);
            Forge(20);
            var dagger = p.Forged.Single();
            Assert.That(entities.GetComponent<MetaDataComponent>(dagger).EntityPrototype!.ID, Is.EqualTo("MedievalDaggerT3"));
            Assert.That(hands.TryPickup(actor, dagger), Is.True);
            Assert.That(p.Recipients, Is.Empty);
            Assert.That(hands.TryDrop(actor, dagger), Is.True);
            Assert.That(hands.TryPickup(customer, dagger), Is.True);
            Assert.That(p.Recipients.Count, Is.EqualTo(1));
            Assert.That(hands.TryDrop(customer, dagger), Is.True);
            Assert.That(hands.TryPickup(other, dagger), Is.True);
            Assert.That(hands.TryDrop(other, dagger), Is.True);
            var needle = Bench();
            Assert.That(hands.TryPickup(customer, needle), Is.True);
            Assert.That(p.Stage, Is.Zero);
            Assert.That(hands.TryDrop(customer, needle), Is.True);
            Assert.That(hands.TryPickup(other, needle), Is.True);
            Assert.That(p.Stage, Is.EqualTo(1));
            Assert.That(hands.TryDrop(other, needle), Is.True);
            Assert.That(p.Forged, Is.Empty);

            chest = entities.SpawnEntity("MedievalClothingOuterArmorIronCuirass", at);
            var armor = entities.GetComponent<MedievalArmorIntegrityComponent>(chest);
            Assert.That(hands.TryPickup(customer, chest), Is.True);
            Assert.That(Request(customer), Is.Null);
            server.System<MedievalArmorIntegritySystem>().SetCurrentArmorHP((chest, armor), armor.MaxArmorHP - damage);
            Request(customer)!.Act!();
            Assert.That(entities.HasComponent<PirksOrderComponent>(chest), Is.True);
            Assert.That(hands.TryDrop(customer, chest), Is.True);
            hammer = entities.SpawnEntity("MedievalHammerBlacksmith", at);
            Assert.That(hands.TryPickup(actor, hammer), Is.True);
            var use = new AfterInteractEvent(actor, hammer, chest, at, true);
            entities.EventBus.RaiseLocalEvent(hammer, use);
            Assert.That(use.Handled, Is.True);
        });

        await pair.RunTicksSync(rate * 9);
        await server.WaitAssertion(() =>
        {
            Assert.That(p.RepairOrder, Is.EqualTo(chest));
            Assert.That(hands.TryPickup(other, chest), Is.True);
            Assert.That(p.Stage, Is.EqualTo(1));
            Assert.That(hands.TryDrop(other, chest), Is.True);
            Assert.That(hands.TryPickup(customer, chest), Is.True);
            Assert.That(p.Stage, Is.EqualTo(2));
            Assert.That(bells.SmithTrial(p, project.Shrine, ShrineAction.RepairKits), Is.False);
            entities.DeleteEntity(hammer);
            var bag = entities.SpawnEntity("MedievalClothingBackpackSatchelLeather", at);
            entities.EventBus.RaiseLocalEvent(actor, new CP14WorkbenchCraftedEvent(
                "MedievalClothingBackpackSatchelLeather", "MedievalClothingBackpackSatchelLeather", bag, project.Shrine));
            var bread = entities.SpawnEntity("MedievalFoodBreadBerry", at);
            Assert.That(server.System<SharedStorageSystem>().Insert(bag, bread, out _), Is.True);
            Assert.That(hands.TryPickup(actor, bag), Is.True);
            Assert.That(p.Forged.Contains(bag), Is.True);
            Assert.That(bells.SmithTrial(p, project.Shrine, ShrineAction.RepairKits), Is.False);
            Assert.That(entities.IsQueuedForDeletion(bag), Is.False);
            Assert.That(hands.TryDrop(actor, bag), Is.True);
            var marked = Bench();
            Assert.That(hands.TryPickup(actor, marked), Is.True);
            Assert.That(bells.SmithTrial(p, project.Shrine, ShrineAction.RepairKits), Is.True);
            Assert.That(bells.SmithTrial(p, project.Shrine, ShrineAction.RepairKits), Is.False);
            Assert.That(entities.IsQueuedForDeletion(marked), Is.True);
            Assert.That(project.Expansion, Is.EqualTo(1));
            foreach (var id in new[] { "MedievalBlacksmithKit", "MedievalSewingKit" })
            {
                var stack = entities.EntityQuery<StackComponent, MetaDataComponent>()
                    .Single(pair => pair.Item2.EntityPrototype?.ID == id);
                Assert.That(stack.Item1.Count, Is.EqualTo(2));
            }
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("nine-smith-results",
                ("pairs", 1), ("armor", 1), ("brackets", 0), ("kits", 1), ("used", 0), ("left", 0))));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SingleShrineFillsRealBillAndCancelledRepairsRefundSharedClamps()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var rate = server.ResolveDependency<IGameTiming>().TickRate;
        var move = server.System<SharedTransformSystem>();
        var hands = server.System<SharedHandsSystem>();
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Ark);
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        var worker = EntityUid.Invalid;
        EntityUid[] seals = [];

        EntityUid Hold(string id, int count)
        {
            var item = entities.SpawnEntity(id, at);
            server.System<SharedStackSystem>().SetCount(item, count);
            Assert.That(hands.TryPickup(actor, item), Is.True);
            return item;
        }

        void Work(int side)
        {
            var station = seals[side];
            move.SetCoordinates(worker, entities.GetComponent<TransformComponent>(station).Coordinates);
            var use = new ActivateInWorldEvent(worker, station, false);
            entities.EventBus.RaiseLocalEvent(station, use);
            Assert.That(use.Handled, Is.True);
        }

        void Stock(int used, int left)
        {
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("nine-smith-results",
                ("pairs", 0), ("armor", 0), ("brackets", 1), ("kits", 0), ("used", used), ("left", left))));
        }

        await server.WaitAssertion(() =>
        {
            move.SetCoordinates(actor, at);
            var p = bells.Swear(actor, Patron.Pirks)!;
            var bill = project.Needs = LastBellsSystem.Bill(project.Kind, 1);
            int Missing() => bill.SelectMany(row => row).Sum(n => n.Remaining);
            var total = Missing();
            var metal = Hold("MedievalIronIngot", 1);
            Assert.That(bells.DoDeed(p, project.Shrine), Is.True);
            Assert.That(Missing(), Is.EqualTo(total - 1));
            entities.DeleteEntity(metal);
            var planks = Hold("MaterialWoodPlank", 2);
            Assert.That(bells.DoDeed(p, project.Shrine), Is.False);
            Assert.That(entities.GetComponent<StackComponent>(planks).Count, Is.EqualTo(2));
            p.Started -= TimeSpan.FromSeconds(31);
            Assert.That(bells.DoDeed(p, project.Shrine), Is.True);
            Assert.That(Missing(), Is.EqualTo(total - 3));
            entities.DeleteEntity(planks);
            var coal = Hold("MedievalCoal", 2);
            Assert.That(bells.DoDeed(p, project.Shrine), Is.True);
            Assert.That(bells.DoDeed(p, project.Shrine), Is.False);
            Assert.That(entities.GetComponent<StackComponent>(coal).Count, Is.EqualTo(1));
            var other = entities.SpawnEntity("MedievalNineShrine", at.Offset(Vector2.UnitX));
            Assert.That(bells.StrikeBracket(p, other, ShrineAction.StrikeCenter), Is.False);
            Assert.That(bells.StrikeBracket(p, project.Shrine, ShrineAction.Work), Is.False);
            Assert.That(p.Bracket!.Blows, Is.Zero);
            foreach (var hit in Solution(p.Bracket))
                Assert.That(bells.StrikeBracket(p, project.Shrine, hit), Is.True);
            Assert.That(bells.StrikeBracket(p, project.Shrine, ShrineAction.StrikeRight), Is.False);
            Assert.That(bells.SmithTrial(p, project.Shrine, ShrineAction.ReliefClamps), Is.False);
            entities.DeleteEntity(coal);
            var ingots = Hold("MedievalIronIngot", 3);
            Assert.That(bells.SmithTrial(p, project.Shrine, ShrineAction.ReliefClamps), Is.True);
            Assert.That(entities.GetComponent<StackComponent>(ingots).Count, Is.EqualTo(1));
            Assert.That(Missing(), Is.EqualTo(total - 4));
            Stock(0, 2);

            bells.Start(Disaster.Quake, new LastBellsSystem.Site(at.Offset(Vector2.UnitX * 24), false, null), new Random(2));
            seals = entities.EntityQuery<LastBellStationComponent>().Select(x => x.Owner)
                .OrderBy(x => entities.GetComponent<TransformComponent>(x).Coordinates.X).ToArray();
            worker = Survivor(pair, at);
            Work(0);
            Stock(0, 1);
        });
        await pair.RunTicksSync(10);
        await server.WaitAssertion(() => move.SetCoordinates(worker, at));
        await pair.RunTicksSync(rate);
        await server.WaitAssertion(() =>
        {
            Stock(0, 2);
            Work(0);
        });
        await pair.RunTicksSync(rate * 7);
        await server.WaitAssertion(() =>
        {
            Stock(1, 1);
            Assert.That(bells.ActiveCount, Is.EqualTo(1));
            Work(0);
            Stock(1, 1);
            Work(2);
        });
        await pair.RunTicksSync(rate * 7);
        await server.WaitAssertion(() =>
        {
            Stock(2, 0);
            Assert.That(bells.ActiveCount, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }
}
