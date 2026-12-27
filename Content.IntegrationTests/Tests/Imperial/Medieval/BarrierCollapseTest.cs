using System.Collections.Generic;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Server.GameTicking.Rules.Components;
using Content.Server.MagicBarrier;
using Content.Server.MagicBarrier.Components;
using Content.Server.RoundEnd;
using Content.Shared.Imperial.Medieval.MagicRunes.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class BarrierCollapseTest
{
    [Test]
    public async Task CollapseLeavesTheExistingRoundClockAlone()
    {
        // This scenario deliberately schedules a five-second round and a subsequent restart.
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Destructive = true });
        var server = pair.Server;
        var ticker = server.System<GameTicker>();
        var end = server.System<RoundEndSystem>();
        var barriers = server.System<MagicBarrierSystem>();
        var time = server.ResolveDependency<IGameTiming>();
        var entities = server.EntMan;
        EntityUid ward = default;
        await server.WaitAssertion(() =>
        {
            ticker.StartGameRule("MaxTimeRestart", out var rule);
            entities.GetComponent<MaxTimeRestartRuleComponent>(rule).RoundMaxTime = TimeSpan.FromSeconds(5);
            ticker.SetGamePreset("MedievalDevelop");
            ticker.StartRound();
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(barriers.IsBarrierActive, Is.True);

            // Unmarked terrain must also support a disaster pair.
            var maps = server.System<SharedMapSystem>();
            maps.CreateMap(out var map);
            var grid = server.MapMan.CreateGridEntity(map);
            var tiles = new List<(Vector2i, Tile)>();
            for (var x = -26; x <= 26; x++)
            for (var y = -8; y <= 8; y++)
                tiles.Add((new Vector2i(x, y), new Tile(1)));
            maps.SetTiles(grid.Owner, grid.Comp, tiles);
            ward = entities.SpawnEntity("MedievalBarrierMagic", new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            var barrier = entities.GetComponent<MagicBarrierComponent>(ward);
            barrier.Stability = 0.01f;
            barrier.EndTime = TimeSpan.Zero;
            barrier.ReloadTime = TimeSpan.FromSeconds(0.1);
        });

        await pair.RunTicksSync(time.TickRate * 2);
        await server.WaitAssertion(() =>
        {
            var barrier = entities.GetComponent<MagicBarrierComponent>(ward);
            Assert.That(barriers.IsBarrierActive, Is.False);
            Assert.That(server.System<LastBellsSystem>().ActiveCount, Is.EqualTo(2));
            Assert.That(barrier.Stability, Is.Zero);
            Assert.That(barrier.Lose, Is.Zero);
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(end.IsRoundEndRequested(), Is.False);
            Assert.That(end.ExpectedCountdownEnd, Is.Null);

            var origin = entities.GetComponent<TransformComponent>(ward).Coordinates;
            var user = entities.SpawnEntity("MobHuman", origin);
            var scroll = entities.SpawnEntity("MedievalScrollBarrier", origin);
            barriers.OnUse(ward, user, scroll, entities.GetComponent<MagicScrollComponent>(scroll));
            Assert.That(entities.IsQueuedForDeletion(scroll), Is.False);
            Assert.That(barrier.Stability, Is.Zero);
        });

        // The independent max-time rule must still finish the round on schedule.
        await pair.RunTicksSync(time.TickRate * 4);
        await server.WaitAssertion(() => Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PostRound)));
        await pair.CleanReturnAsync();
    }
}
