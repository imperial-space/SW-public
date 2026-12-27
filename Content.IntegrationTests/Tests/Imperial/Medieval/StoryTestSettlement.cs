using System.Collections.Generic;
using System.Linq;
using Content.Server.Atmos.EntitySystems;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

internal static class StoryTestSettlement
{
    internal static async Task<(EntityUid Actor, LastBellsSystem.Project Project, EntityUid Ward)> Create(
        Content.IntegrationTests.Pair.TestPair pair, RescueKind? fixedProject = null)
    {
        var server = pair.Server;
        var entities = server.EntMan;
        var ticker = server.System<GameTicker>();
        var bells = server.System<LastBellsSystem>();
        var rate = server.ResolveDependency<IGameTiming>().TickRate;
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var ward = EntityUid.Invalid;
        var actor = EntityUid.Invalid;
        LastBellsSystem.Project p = null!;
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

            var site = new EntityCoordinates(grid.Owner, 0.5f, 18.5f);
            entities.SpawnEntity("MedievalRescueSite", site);
            if (fixedProject is { } kind)
                bells.PlaceProject(kind, site, new Random(1));
        });
        await pair.RunTicksSync(rate * 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.Projects.Select(x => x.Kind).Distinct().Count(), Is.EqualTo(fixedProject.HasValue ? 1 : 3));
            p = bells.Projects.Single(x => x.Center.X == 0.5f && x.Center.Y == 18.5f);
            Assert.That(entities.EntityQuery<RescueBoardComponent>().Count(), Is.EqualTo(3 * bells.Projects.Count));
            actor = entities.SpawnEntity("MobHuman", p.At(1));
            server.PlayerMan.SetAttachedEntity(session, actor);
        });
        await pair.RunTicksSync(12);
        return (actor, p, ward);
    }
}
