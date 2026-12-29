using System.Linq;
using Content.Server.Imperial.Medieval.Ships.ShipBuyTerminal;
using Content.Shared.Imperial.Medieval.Ships.Hull;
using Content.Shared.Imperial.Medieval.Ships.ShipBuyTerminal;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class MedievalShipOfferTest
{
    [TestCase("ShipTradeHoleNorth")]
    [TestCase("ShipTradeHoleEast")]
    [TestCase("ShipTradeHoleSouth")]
    [TestCase("ShipTradeHoleWest")]
    public async Task EachOfferSpawnsAShipAndChargesItsPrice(string terminalPrototype)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var maps = server.System<SharedMapSystem>();
            var deck = server.System<SharedShipHullSystem>().IntactHullTileId;
            var offers = server.ProtoMan.EnumeratePrototypes<ShipGridOfferPrototype>()
                .OrderBy(offer => offer.ID)
                .ToArray();
            Assert.That(offers, Is.Not.Empty);

            // Give each purchase an empty berth and a fresh terminal without a purchase cooldown.
            for (var index = 0; index < offers.Length; index++)
            {
                var offer = offers[index];
                maps.CreateMap(out var mapId, runMapInit: true);
                try
                {
                    var pier = server.MapMan.CreateGridEntity(mapId);
                    var coords = new EntityCoordinates(pier, 0.5f, 0.5f);
                    maps.SetTile(pier.Owner, pier.Comp, coords, new Tile(deck));
                    var terminal = entities.SpawnEntity(terminalPrototype, coords);
                    var buyer = entities.SpawnEntity("MobHuman", coords);
                    var account = entities.GetComponent<ShipBuyTerminalComponent>(terminal);
                    const int change = 17;
                    account.Balance = offer.Cost + change;

                    entities.EventBus.RaiseLocalEvent(terminal, new ShipBuyTerminalBuyMessage(index)
                    {
                        Actor = buyer,
                        UiKey = ShipBuyTerminalUiKey.Key,
                    });

                    var ships = server.MapMan.GetAllGrids(mapId).Where(grid => grid.Owner != pier.Owner).ToArray();
                    Assert.That(ships, Has.Length.EqualTo(1), $"{offer.ID} ({offer.GridPath})");
                    Assert.That(account.Balance, Is.EqualTo(change), offer.ID);
                    var tiles = maps.GetAllTilesEnumerator(ships[0].Owner, ships[0].Comp);
                    Assert.That(tiles.MoveNext(out _), Is.True, offer.ID);
                }
                finally
                {
                    maps.DeleteMap(mapId);
                }
            }
        });

        await pair.CleanReturnAsync();
    }
}
