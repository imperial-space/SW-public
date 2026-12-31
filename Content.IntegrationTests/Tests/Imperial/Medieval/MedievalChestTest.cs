using Content.Client.Storage.Visualizers;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Storage.EntitySystems;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class MedievalChestTest : InteractionTest
{
    [Test]
    public async Task LidFollowsStorageState()
    {
        foreach (var suffix in new[] { "", "2", "3", "4" })
        {
            await CheckChest("MedievalChest" + suffix);
            await CheckChest("MedievalChestWithLoot" + suffix);
        }

        await CheckChest("MedievalTreasureChest");
        await CheckChest("RevenantBossCoffer");
    }

    private async Task CheckChest(string prototype)
    {
        var chest = await SpawnTarget(prototype);
        var serverChest = ToServer(chest);
        var clientChest = ToClient(chest);
        var storage = SEntMan.System<SharedEntityStorageSystem>();

        await CheckLid(false);
        // Some loot chests spawn with a random lock. Exercise the lid independently of access checks.
        await Server.WaitPost(() => storage.OpenStorage(serverChest));
        await RunTicks(5);
        await CheckLid(true);
        await Server.WaitPost(() => storage.CloseStorage(serverChest));
        await RunTicks(5);
        await CheckLid(false);
        await Server.WaitPost(() => SEntMan.DeleteEntity(serverChest));

        Task CheckLid(bool open)
        {
            return Client.WaitAssertion(() =>
            {
                CEntMan.System<AppearanceSystem>().FrameUpdate(0f);
                var sprites = CEntMan.System<SpriteSystem>();
                Assert.That(sprites.TryGetLayer(clientChest, StorageVisualLayers.Door, out var lid, false), Is.True, prototype);
                Assert.That(lid!.Visible, Is.True, prototype);
                Assert.That(lid.State.Name, Is.EqualTo(open ? "open" : "closed"), prototype);
            });
        }
    }
}
