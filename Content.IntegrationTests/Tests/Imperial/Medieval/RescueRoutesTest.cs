using Content.Server.Imperial.Medieval.LastBells;
using Content.Shared.Imperial.Zlevels;
using Travel = Content.Server.Imperial.Medieval.LastBells.RescueRoutes.PassageMethod;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class RescueRoutesTest
{
    [Test]
    public void ComparesBothEndsOfEachPassageAndReusesSearch()
    {
        static MapCoordinates Point(int sector, float x) => new(x, 0, new MapId(sector));
        var searches = 0;
        var routes = new RescueRoutes(Point(1, 0), () =>
        {
            searches++;
            return [
                new(Point(1, 1), Point(2, 150), Travel.Walk),
                new(Point(1, 4), Point(2, 5), Travel.Click),
                new(Point(2, 5), Point(1, 4), Travel.Walk),
                new(Point(2, 6), Point(3, 10), Travel.Walk),
                new(Point(1, 200), Point(3, 9), Travel.Click),
            ];
        });
        Assert.That(routes.To(Point(1, 8))?.Crossings, Is.Zero);
        Assert.That(searches, Is.Zero);
        var path = routes.To(Point(3, 9));
        Assert.That(path?.Waypoint, Is.EqualTo(Point(1, 4)));
        Assert.That(path?.Method, Is.EqualTo(Travel.Click));
        Assert.That(path?.Crossings, Is.EqualTo(2));
        Assert.That(routes.To(Point(2, 150))?.Waypoint, Is.EqualTo(Point(1, 1)));
        Assert.That(routes.To(Point(4, 8)), Is.Null);
        Assert.That(routes.To(MapCoordinates.Nullspace), Is.Null);
        Assert.That(searches, Is.EqualTo(1));
    }

    [Test]
    public async Task OnlyUnambiguousPublicEntrancesLeadToAnotherSector()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var maps = server.System<SharedMapSystem>();
            var bells = server.System<LastBellsSystem>();
            EntityUid Sector()
            {
                maps.CreateMap(out var id);
                var grid = server.MapMan.CreateGridEntity(id);
                maps.SetTile(grid.Owner, grid.Comp, new Vector2i(0, 0), new Tile(1));
                return grid.Owner;
            }

            var origin = Sector();
            var end = Sector();
            var target = server.System<SharedTransformSystem>().GetMapCoordinates(end);
            LadderComponent Entrance(EntityUid sector, string prototype)
            {
                var uid = entities.SpawnEntity(prototype, new EntityCoordinates(sector, 0.5f, 0.5f));
                var ladder = entities.GetComponent<LadderComponent>(uid);
                ladder.GroupID = "guide";
                ladder.LadderID = "road";
                return ladder;
            }

            RescueRoutes.Route? Route() => bells.RoutesFrom(origin).To(target);
            var first = Entrance(origin, "MoveBetweenCaves");
            Assert.That(Route(), Is.Null);
            var exit = Entrance(end, "MoveBetweenLocations");
            Assert.That(Route()?.Crossings, Is.EqualTo(1));
            exit.Enabled = false;
            Assert.That(Route(), Is.Null);
            exit.Enabled = true;
            exit.LadderIndicatorState = LadderIndicatorState.Locked;
            Assert.That(Route(), Is.Null);
            exit.LadderIndicatorState = LadderIndicatorState.Unlocked;
            first.LadderDoorState = LadderDoorState.Closed;
            Assert.That(Route(), Is.Null);
            first.LadderDoorState = LadderDoorState.Opened;
            first.MoveByCollideEnabled = false;
            Assert.That(Route()?.Method, Is.EqualTo(Travel.Click));
            first.MoveByClickEnabled = false;
            Assert.That(Route(), Is.Null);
            first.MoveByClickEnabled = true;
            var hidden = Entrance(Sector(), "MedievalTrapdoorNew");
            Assert.That(Route(), Is.Null);
            exit.GroupID = "other";
            Assert.That(Route(), Is.Null);
            hidden.GroupID = "hidden";
            exit.GroupID = first.GroupID;
            Assert.That(Route()?.Crossings, Is.EqualTo(1));
            exit.LadderID = "other";
            Assert.That(Route(), Is.Null);
        });
        await pair.CleanReturnAsync();
    }
}
