using System.Collections.Generic;
using System.Linq;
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
public sealed class LastBellsTest
{
    [Test]
    public void SelectionRespectsPopulationMapAndIncompatibilities()
    {
        var seen = new HashSet<Disaster>();
        for (var seed = 0; seed < 1000; seed++)
        {
            var population = seed % 55;
            var water = seed % 2 == 0;
            var crops = seed % 3 == 0;
            var invasion = seed % 5 == 0;
            var group = DisasterPlan.Choose(new Random(seed), population, water, crops, invasion,
                new HashSet<Disaster> { Disaster.Night }, new HashSet<Disaster> { Disaster.Quake });
            Assert.That(group.Distinct().Count(), Is.EqualTo(population >= 40 ? 3 : 2));
            Assert.That(group.All(DisasterPlan.Combat), Is.False);
            Assert.That(group.Contains(Disaster.Flood) && (!water || group.Contains(Disaster.Quake)), Is.False);
            Assert.That(group.Contains(Disaster.Knell) && (invasion || group.Contains(Disaster.Hunt)), Is.False);
            Assert.That(group.Contains(Disaster.Blight) && !crops, Is.False);
            Assert.That(group.Contains(Disaster.Ash) && group.Contains(Disaster.Night), Is.False);
            seen.UnionWith(group);
        }

        Assert.That(seen, Is.EquivalentTo(Enum.GetValues<Disaster>()));
    }

    [Test]
    public async Task SurfaceSearchRejectsIsolatedGrassAndUsesAnOffAxisClearing()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var maps = server.System<SharedMapSystem>();
            var bells = server.System<LastBellsSystem>();
            maps.CreateMap(out var surface);
            var grid = server.MapMan.CreateGridEntity(surface);
            var tiles = new List<(Vector2i, Tile)>();
            EntityCoordinates At(int x, int y) => new(grid.Owner, x + 0.5f, y + 0.5f);

            // Level ground crosses a chasm on the east and a rock wall on the west.
            // Neither side is reachable until a path opens.
            for (var x = -26; x <= 26; x++)
            for (var y = -8; y <= 8; y++)
                tiles.Add((new Vector2i(x, y), new Tile(1)));
            maps.SetTiles(grid.Owner, grid.Comp, tiles);
            var center = entities.SpawnEntity("MedievalBarrierMagic", At(0, 0));
            entities.SpawnEntity("MedievalLastBellSite", At(18, 0));
            entities.SpawnEntity("MedievalLastBellLowland", At(-18, 0));
            var bridge = EntityUid.Invalid;
            for (var y = -8; y <= 8; y++)
            {
                entities.SpawnEntity("BasaltUndestructibleRock", At(-9, y));
                var pit = entities.SpawnEntity("FloorChromiteChasm", At(9, y));
                if (y == 4)
                    bridge = pit;
            }
            Assert.That(bells.FindSites(center, new Random(11)), Is.Empty);
            Assert.That(bells.FindSites(center, new Random(11), true), Is.Empty);
            entities.DeleteEntity(bridge);
            var east = bells.FindSites(center, new Random(11)).Single();
            Assert.That(east.Position, Is.EqualTo(At(18, 0)));

            // A second settlement has only one walkable square connected by a narrow road.
            maps.CreateMap(out var second);
            grid = server.MapMan.CreateGridEntity(second);
            tiles.Clear();
            for (var x = -1; x <= 26; x++)
                tiles.Add((new Vector2i(x, 0), new Tile(1)));
            for (var x = 27; x <= 37; x++)
            for (var y = -1; y <= 9; y++)
                tiles.Add((new Vector2i(x, y), new Tile(1)));
            maps.SetTiles(grid.Owner, grid.Comp, tiles);
            var ward = entities.SpawnEntity("MedievalBarrierMagic", At(0, 0));
            var clearing = bells.FindSites(ward, new Random(7), true).Single();
            Assert.That(clearing.Position, Is.EqualTo(At(32, 4)));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CollapseWarnsThenStaggersTwoSitesAndRepairsDoNotEndTheRound()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var ticker = server.System<GameTicker>();
        var bells = server.System<LastBellsSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var rate = timing.TickRate;
        var start = TimeSpan.Zero;
        var ward = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            ticker.SetGamePreset("MedievalDevelop");
            ticker.StartRound();
            start = timing.CurTime;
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
            for (var x = -26; x <= 26; x++)
            for (var y = -8; y <= 8; y++)
                tiles.Add((new Vector2i(x, y), new Tile(1)));
            maps.SetTiles(grid.Owner, grid.Comp, tiles);
            entities.SpawnEntity("MedievalLastBellSite", new EntityCoordinates(grid.Owner, -17.5f, 0.5f));
            entities.SpawnEntity("MedievalLastBellLowland", new EntityCoordinates(grid.Owner, 18.5f, 0.5f));
            ward = entities.SpawnEntity("MedievalBarrierMagic", new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            var barrier = entities.GetComponent<MagicBarrierComponent>(ward);
            barrier.Stability = 0;
            Assert.That(bells.FocusCount, Is.Zero);
        });
        await pair.RunTicksSync(rate * 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.FocusCount, Is.EqualTo(2));
            Assert.That(entities.EntityQuery<LastBellStationComponent>().Count(), Is.EqualTo(6));
            entities.EventBus.RaiseEvent(EventSource.Local, new MagicBarrierFallenEvent(ward));
            Assert.That(bells.FocusCount, Is.EqualTo(2));
        });
        await pair.RunTicksSync(rate * 40);
        await server.WaitAssertion(() => Assert.That(bells.WaveCount, Is.Zero));
        await pair.RunTicksSync(rate * 7);
        await server.WaitAssertion(() =>
        {
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(bells.ActiveCount, Is.EqualTo(2));
            Assert.That(timing.CurTime - start, Is.GreaterThan(TimeSpan.FromSeconds(46)));
            Assert.That(bells.WaveCount, Is.EqualTo(1));
        });
        await pair.RunTicksSync(rate * 30);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.WaveCount, Is.EqualTo(2));
            var stations = entities.AllEntities<LastBellStationComponent>().Select(c => c.Owner)
                .OrderBy(u => entities.GetComponent<TransformComponent>(u).Coordinates.X).ToArray();
            foreach (var group in stations.Chunk(3))
            {
                foreach (var index in bells.WorkOrder(group[1]))
                {
                    var station = group[index];
                    var user = entities.SpawnEntity("MobHuman",
                        entities.GetComponent<TransformComponent>(station).Coordinates);
                    var use = new ActivateInWorldEvent(user, station, true);
                    entities.EventBus.RaiseLocalEvent(station, use);
                    Assert.That(use.Handled, Is.True);
                }
            }
        });
        await pair.RunTicksSync(rate * 15);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.ActiveCount, Is.Zero);
            Assert.That(entities.EntityQuery<LastBellStationComponent>().Any(), Is.False);
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(server.System<MagicBarrierSystem>().IsBarrierActive, Is.False);
            Assert.That(server.System<RoundEndSystem>().IsRoundEndRequested(), Is.False);
            var results = new RoundEndTextAppendEvent();
            entities.EventBus.RaiseEvent(EventSource.Local, results);
            Assert.That(results.Text, Does.Contain(Loc.GetString("last-bells-summary", ("count", 2), ("total", 2))));
        });
        await pair.CleanReturnAsync();
    }
}
