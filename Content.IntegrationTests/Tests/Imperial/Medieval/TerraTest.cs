using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Pair;
using Content.Server.Botany;
using Content.Server.Botany.Components;
using Content.Server.Botany.Systems;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Content.Shared.Stacks;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests.Imperial.Medieval.RescueTestTools;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class TerraTest
{
    private static LastBellsSystem.Pilgrim Begin(TestPair pair, EntityUid actor, LastBellsSystem.Project project,
        string packet = "MedievalRyeSeeds", bool build = true)
    {
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        server.System<SharedTransformSystem>().SetCoordinates(actor, at);
        var p = bells.Swear(actor, Patron.Terra)!;
        var hands = server.System<SharedHandsSystem>();
        var seeds = entities.SpawnEntity(packet, at);
        Assert.That(hands.TryPickup(actor, seeds), Is.True);
        Assert.That(bells.DoDeed(p, project.Shrine), Is.True);
        entities.DeleteEntity(seeds);
        if (!build)
            return p;

        var planks = entities.SpawnEntity("MaterialWoodPlank", at);
        server.System<SharedStackSystem>().SetCount(planks, 2);
        Assert.That(hands.TryPickup(actor, planks), Is.True);
        Assert.That(bells.DoDeed(p, project.Shrine), Is.True);
        if (entities.EntityExists(planks))
            entities.DeleteEntity(planks);
        Assert.That(p.Stage, Is.EqualTo(2));
        Assert.That(entities.GetComponent<MetaDataComponent>(p.Crop!.Plot).EntityPrototype!.ID,
            Is.EqualTo("MedievalTerraNursery"));
        return p;
    }

    [TestCase("MedievalBeet", true)]
    [TestCase("MedievalSugarBeet", false)]
    [TestCase("MedievalRye", true)]
    [TestCase("MedievalCucumber", false)]
    [TestCase("MedievalSweetPepper", true)]
    public async Task NeighbourGathersRealCropAndShrineChecksTheExactFruit(string kind, bool supply)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var hands = server.System<SharedHandsSystem>();
        var plots = server.System<PlantHolderSystem>();
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        var helper = EntityUid.Invalid;
        var fruit = EntityUid.Invalid;
        LastBellsSystem.Pilgrim p = null!;
        LastBellsSystem.Need food = null!;
        await server.WaitAssertion(() =>
        {
            project.Needs = LastBellsSystem.Bill(project.Kind, 1);
            food = project.Needs.SelectMany(row => row).Single(n => n.Material == Supply.Food);
            food.Remaining = 1;
            var proto = server.ResolveDependency<IPrototypeManager>().Index<SeedPrototype>(kind);
            p = Begin(pair, actor, project, proto.PacketPrototype);
            var c = p.Crop!;
            var soil = entities.GetComponent<PlantHolderComponent>(c.Plot);
            Assert.That(soil.Seed!.PacketPrototype, Is.EqualTo(proto.PacketPrototype));
            Assert.That(soil.Harvest, Is.False);
            Assert.That(soil.Seed, Is.Not.SameAs(proto));

            var impostor = entities.SpawnEntity(proto.ProductPrototypes.Single(), at);
            Assert.That(hands.TryPickup(actor, impostor), Is.True);
            Assert.That(bells.DoDeed(p, project.Shrine), Is.False);
            Assert.That(bells.HarvestAction(p, project.Shrine, ShrineAction.SeedFund), Is.False);
            Assert.That(bells.HarvestAction(p, project.Shrine, ShrineAction.MarkFruit), Is.False);
            entities.DeleteEntity(impostor);

            // Exercise real growth and the normal Botany harvest event without waiting several minutes.
            for (var i = 0; i < 50 && !soil.Harvest && !soil.Dead; i++)
            {
                soil.LastCycle -= soil.CycleDelay;
                plots.Update(c.Plot, soil);
            }
            Assert.That(soil.Harvest, Is.True);
            helper = Survivor(pair, entities.GetComponent<TransformComponent>(c.Plot).Coordinates);
            Assert.That(plots.DoHarvest(c.Plot, helper), Is.True);
            Assert.That(c.Harvest.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(c.Harvest.Values, Is.All.EqualTo(helper));
            fruit = c.Harvest.Keys.First();
            Assert.That(entities.HasComponent<TerraOfferingComponent>(fruit), Is.True);
            Assert.That(hands.TryPickup(actor, fruit), Is.True);
        });
        await pair.RunTicksSync(16);
        await server.WaitAssertion(() => server.System<SharedInteractionSystem>().UserInteraction(actor, at, project.Shrine));
        await pair.RunTicksSync(16);
        await Press("nine-kitchen");
        await server.WaitAssertion(() =>
        {
            Assert.That(hands.TryDrop(actor, fruit), Is.True);
            Assert.That(hands.TryPickup(actor, p.Crop!.Harvest.Keys.Last()), Is.True);
        });
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Stage, Is.EqualTo(2));
            Assert.That(food.Remaining, Is.EqualTo(1));
        });
        await Press("nine-kitchen");
        if (!supply)
            await server.WaitAssertion(() => food.Remaining = 0);
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Vow.Passed, Is.True);
            Assert.That(food.Remaining, Is.Zero);
            Assert.That(project.Expansion, Is.EqualTo(1));
            Assert.That(bells.EatLate(project.Shrine, actor), Is.False);
            server.System<SharedTransformSystem>().SetCoordinates(helper, at);
            Assert.That(bells.EatLate(project.Shrine, helper), Is.True);
            Assert.That(bells.EatLate(project.Shrine, helper), Is.False);
            Assert.That(bells.EatLate(project.Shrine, Survivor(pair, at)), Is.EqualTo(!supply));
            Assert.That(bells.EatLate(project.Shrine, Survivor(pair, at)), Is.False);
            Assert.That(entities.EntityExists(fruit), Is.True);
            Assert.That(bells.HarvestAction(p, project.Shrine, ShrineAction.SeedFund), Is.False);
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("nine-crop-results",
                ("funds", 0), ("used", 0), ("kitchens", 1), ("shared", 1), ("reserve", 0))));
        });
        await pair.CleanReturnAsync();

        Task Press(string label) => DivineElectionTest.PressShrine(pair, label);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ReserveNeedsSameFruitAndOneFundOnlyRepairsOneSide(bool distant)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var move = server.System<SharedTransformSystem>();
        var hands = server.System<SharedHandsSystem>();
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        await server.WaitAssertion(() =>
        {
            var p = Begin(pair, actor, project, "MedievalCucumberSeeds");
            var c = p.Crop!;
            var fruit = entities.SpawnEntity("FoodApple", at);
            Assert.That(hands.TryPickup(actor, fruit), Is.True);
            Assert.That(bells.HarvestAction(p, project.Shrine, ShrineAction.MarkFruit), Is.False);
            var field = entities.SpawnEntity("hydroponicsSoil", at.Offset(Vector2.UnitX * 24));
            void Blight() => bells.Start(Disaster.Blight, new LastBellsSystem.Site(
                at.Offset(Vector2.UnitX * 24), false, field), new Random(1));
            if (distant)
            {
                entities.DeleteEntity(c.Plot);
                Blight();
            }
            else
                c.Deadline = TimeSpan.Zero;

            var destination = distant ? entities.SpawnEntity("MedievalNineShrine", at.Offset(Vector2.UnitX * 13))
                : project.Shrine;
            Assert.That(bells.HarvestAction(p, project.Shrine, ShrineAction.MarkFruit), Is.True);
            Assert.That(bells.HarvestAction(p, project.Shrine, ShrineAction.SeedFund), Is.False);
            Assert.That(hands.IsHolding(actor, fruit), Is.True);
            c.LocalDelivery = TimeSpan.Zero;
            if (distant)
            {
                Assert.That(bells.HarvestAction(p, project.Shrine, ShrineAction.SeedFund), Is.False);
                var near = entities.SpawnEntity("MedievalNineShrine", at.Offset(Vector2.UnitX * 12));
                move.SetCoordinates(actor, at.Offset(Vector2.UnitX * 12));
                Assert.That(bells.HarvestAction(p, near, ShrineAction.SeedFund), Is.False);
                move.SetCoordinates(actor, at.Offset(Vector2.UnitX * 13));
            }
            Assert.That(hands.TryDrop(actor, fruit), Is.True);
            var fake = entities.SpawnEntity("FoodApple", entities.GetComponent<TransformComponent>(actor).Coordinates);
            Assert.That(hands.TryPickup(actor, fake), Is.True);
            Assert.That(bells.HarvestAction(p, destination, ShrineAction.SeedFund), Is.False);
            entities.DeleteEntity(fake);
            Assert.That(hands.TryPickup(actor, fruit), Is.True);
            Assert.That(bells.HarvestAction(p, destination, ShrineAction.SeedFund), Is.True);
            Assert.That(p.Vow.Passed, Is.True);
            Assert.That(entities.EntityQuery<SeedComponent, MetaDataComponent>()
                .Count(pair => pair.Item2.EntityPrototype?.ID == "MedievalCucumberSeeds"), Is.EqualTo(2));
            if (!distant)
                Blight();
            Assert.That(bells.ActiveCount, Is.EqualTo(1));
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("nine-crop-results",
                ("funds", 1), ("used", 1), ("kitchens", 0), ("shared", 0), ("reserve", 1))));
            var helper = Survivor(pair, at);
            var loaf = entities.SpawnEntity("MedievalFoodBreadRye", at);
            Assert.That(hands.TryPickup(helper, loaf), Is.True);
            foreach (var station in entities.EntityQuery<LastBellStationComponent>().Select(x => x.Owner)
                         .OrderBy(x => entities.GetComponent<TransformComponent>(x).Coordinates.X).ToArray())
            {
                var point = entities.GetComponent<TransformComponent>(station).Coordinates;
                move.SetCoordinates(helper, point);
                var supply = new InteractUsingEvent(helper, loaf, station, point);
                entities.EventBus.RaiseLocalEvent(station, supply);
                if (point.X < at.X + 24)
                    Assert.That(supply.Handled, Is.False);
            }
            Assert.That(bells.ActiveCount, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NoDryGroundKeepsPlanksAndAbandoningVowPreservesPublicBed()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var hands = server.System<SharedHandsSystem>();
        var map = await pair.CreateTestMap();
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        await server.WaitAssertion(() =>
        {
            var at = new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f);
            var shrine = entities.SpawnEntity("MedievalNineShrine", at);
            var actor = entities.SpawnEntity("MobHuman", at);
            server.PlayerMan.SetAttachedEntity(session, actor);
            var p = bells.Swear(actor, Patron.Terra)!;
            var spores = entities.SpawnEntity("MedievalMushroom1Spores", at);
            Assert.That(hands.TryPickup(actor, spores), Is.True);
            Assert.That(bells.DoDeed(p, shrine), Is.True);
            Assert.That(p.Crop!.Donation.PacketPrototype, Is.EqualTo("MedievalRyeSeeds"));
            entities.DeleteEntity(spores);
            var boards = entities.SpawnEntity("MaterialWoodPlank", at);
            server.System<SharedStackSystem>().SetCount(boards, 2);
            Assert.That(hands.TryPickup(actor, boards), Is.True);
            var maps = server.System<SharedMapSystem>();
            foreach (var direction in new[] { new Vector2i(1, 0), new Vector2i(0, 1), new Vector2i(-1, 0), new Vector2i(0, -1) })
                maps.SetTile(map.Grid.Owner, map.Grid.Comp, direction, Tile.Empty);
            Assert.That(bells.DoDeed(p, shrine), Is.False);
            Assert.That(entities.GetComponent<StackComponent>(boards).Count, Is.EqualTo(2));
            Assert.That(p.Stage, Is.EqualTo(1));
            maps.SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(1, 0), map.Tile.Tile);
            Assert.That(bells.DoDeed(p, shrine), Is.True);
            var bed = p.Crop.Plot;
            Assert.That(bells.Swear(actor, Patron.Nexar), Is.Not.Null);
            var soil = entities.GetComponent<PlantHolderComponent>(bed);
            Assert.That(soil.Seed, Is.SameAs(p.Crop.Plant));
            soil.Harvest = true;
            Assert.That(server.System<PlantHolderSystem>().DoHarvest(bed, actor), Is.True);
            Assert.That(p.Crop.Harvest, Is.Empty);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RestoringBedChecksMovementAndPlantIdentityThenPreservesNeighboursCrop()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var move = server.System<SharedTransformSystem>();
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        var rate = server.ResolveDependency<IGameTiming>().TickRate;
        LastBellsSystem.Pilgrim p = null!;
        PlantHolderComponent soil = null!;
        var bed = EntityUid.Invalid;
        void Tend()
        {
            var verbs = new GetVerbsEvent<AlternativeVerb>(actor, bed, null, null, true, true, true, []);
            entities.EventBus.RaiseLocalEvent(bed, verbs);
            verbs.Verbs.Single(v => v.Text == Loc.GetString("nine-tend")).Act!();
        }

        await server.WaitAssertion(() =>
        {
            p = Begin(pair, actor, project, build: false);
            bed = entities.SpawnEntity("hydroponicsSoil", at.Offset(Vector2.UnitX));
            soil = entities.GetComponent<PlantHolderComponent>(bed);
            soil.Seed = server.ResolveDependency<IPrototypeManager>().Index<SeedPrototype>("MedievalBeet");
            soil.Health = soil.Seed.Endurance;
            soil.LastCycle = server.ResolveDependency<IGameTiming>().CurTime;
            Tend();
            Assert.That(p.Crop!.Working, Is.False);
            soil.WaterLevel = 25;
            Tend();
            Assert.That(p.Crop.Working, Is.True);
        });
        await pair.RunTicksSync(8);
        await server.WaitAssertion(() => move.SetCoordinates(actor, at.Offset(-Vector2.UnitX * 4)));
        await pair.RunTicksSync(rate);
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Stage, Is.EqualTo(1));
            Assert.That(p.Crop!.Working, Is.False);
            move.SetCoordinates(actor, at);
            Tend();
            soil.Seed = server.ResolveDependency<IPrototypeManager>().Index<SeedPrototype>("MedievalCucumber");
        });
        await pair.RunTicksSync(rate * 5);
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Stage, Is.EqualTo(1));
            Assert.That(soil.WaterLevel, Is.EqualTo(25));
            soil.PestLevel = 3;
            soil.Toxins = 4;
            Tend();
        });
        await pair.RunTicksSync(rate * 5);
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Stage, Is.EqualTo(2));
            Assert.That(soil.WaterLevel, Is.GreaterThanOrEqualTo(90));
            Assert.That(soil.PestLevel + soil.Toxins, Is.Zero);
            Assert.That(soil.Seed!.PacketPrototype, Is.EqualTo("MedievalCucumberSeeds"));
            Assert.That(p.Crop!.Plot, Is.EqualTo(bed));
            soil.Harvest = true;
            Assert.That(server.System<PlantHolderSystem>().DoHarvest(bed, actor), Is.True);
            foreach (var fruit in p.Crop.Harvest.Keys)
                entities.DeleteEntity(fruit);
            bells.TickDeeds();
            Assert.That(p.Crop.Lost, Is.True);
            var spare = entities.SpawnEntity("MedievalFoodSweetPepper", at);
            Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, spare), Is.True);
            Assert.That(bells.HarvestAction(p, project.Shrine, ShrineAction.MarkFruit), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
