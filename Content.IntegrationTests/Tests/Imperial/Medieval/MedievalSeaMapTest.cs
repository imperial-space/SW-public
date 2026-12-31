using System.Numerics;
using Content.Server.Atmos.Components;
using Content.Server.Imperial.Medieval.Ships.NpcShip;
using Content.Server.Imperial.Medieval.Ships.ShipBuyTerminal;
using Content.Shared.Gravity;
using Content.Shared.Imperial.Medieval.Ships.Sea;
using NUnit.Framework;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class MedievalSeaMapTest
{
    [Test]
    public async Task SeaTestMapLoads()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var mapLoader = server.System<MapLoaderSystem>();
            Assert.That(mapLoader.TryLoadMap(
                new ResPath("/Maps/Imperial/Medieval/medieval_sea_test.yml"),
                out var map,
                out _,
                new DeserializationOptions { InitializeMaps = true }), Is.True);

            var entMan = server.ResolveDependency<IEntityManager>();
            var mapUid = map!.Value.Owner;

            Assert.That(entMan.HasComponent<SeaComponent>(mapUid), Is.True);

            var gravity = entMan.GetComponent<GravityComponent>(mapUid);
            Assert.That(gravity.Enabled, Is.True);
            Assert.That(gravity.Inherent, Is.True);

            var atmosphere = entMan.GetComponent<MapAtmosphereComponent>(mapUid);
            Assert.That(atmosphere.Space, Is.False);
            Assert.That(atmosphere.Mixture.TotalMoles, Is.GreaterThan(0f));

            var terminalQuery = entMan.EntityQueryEnumerator<ShipBuyTerminalComponent>();
            var terminalCount = 0;
            while (terminalQuery.MoveNext(out _))
                terminalCount++;

            Assert.That(terminalCount, Is.EqualTo(4));

            var npcShip = server.System<NpcShipSystem>();
            Assert.That(
                npcShip.TrySpawnDuelShips(map!.Value.Comp.MapId, Vector2.Zero, 100f, out var first, out var second),
                Is.True);
            Assert.That(entMan.GetComponent<NpcShipComponent>(first).Target, Is.EqualTo(second));
            Assert.That(entMan.GetComponent<NpcShipComponent>(second).Target, Is.EqualTo(first));
            Assert.That(entMan.GetComponent<NpcShipComponent>(first).TargetNpcShips, Is.True);
            Assert.That(entMan.GetComponent<NpcShipComponent>(second).TargetNpcShips, Is.True);
        });

        await pair.CleanReturnAsync();
    }
}
