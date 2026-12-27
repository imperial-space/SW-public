using System.Collections.Generic;
using System.Linq;
using Content.Client.Imperial.Medieval.LastBells;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.Prototypes;
using Content.Shared.Imperial.Medieval.Artifacts;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Shared.Imperial.Medieval.ArmorIntegrity;
using Content.Shared.Stacks;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Network;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class ArtifactLegendTest
{
    [Test]
    public async Task TenLegendsHaveReachableTrialsAndRealRewards()
    {
        await using var pair = await PoolManager.GetServerClient();
        var proto = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var all = proto.EnumeratePrototypes<ArtifactLegendPrototype>().ToArray();
            Assert.That(all, Has.Length.EqualTo(10));
            Assert.That(all.Select(k => k.Power), Is.EquivalentTo(Enum.GetValues<LegendPower>()));
            Assert.That(all.Select(k => k.District).Distinct().Count(), Is.EqualTo(10));
            foreach (var k in all)
            {
                Assert.That(proto.HasIndex(k.District), Is.True);
                Assert.That(k.Trial, Is.Not.AnyOf(StoryTrial.Work, StoryTrial.Witness, StoryTrial.Unarmed));
                foreach (var name in new[] { "title", "clue", "task", "power" })
                    Assert.That(Loc.TryGetString($"legend-{name}-{k.ID}", out _), Is.True, k.ID);
                Assert.That(Loc.TryGetString("story-gift-" + k.Gift, out _), Is.True, k.ID);
            }
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("A01")]
    [TestCase("A02")]
    [TestCase("A03")]
    [TestCase("A04")]
    [TestCase("A05")]
    [TestCase("A06")]
    [TestCase("A07")]
    [TestCase("A08")]
    [TestCase("A10")]
    public async Task PersonalPowerChecksItsOwnRequirementsBeforeSpending(string code)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var hands = server.System<SharedHandsSystem>();
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var proto = server.ResolveDependency<IPrototypeManager>();
        var (actor, p, _) = await StoryTestSettlement.Create(pair);
        await server.WaitAssertion(() =>
        {
            var item = entities.SpawnEntity("TestSwordArtifact", p.Center);
            Assert.That(hands.TryPickup(actor, item), Is.True);
            var legend = bells.BindLegend(item, proto.Index<ArtifactLegendPrototype>(code), p)!;
            legend.Stage = LastBellsSystem.LegendStage.Personal;
            bool Invoke() => bells.ActOnLegend(legend, actor, session, StoryAction.Invoke);
            if (code is "A01" or "A02" or "A04" or "A05" or "A07" or "A08")
            {
                Assert.That(Invoke(), Is.False);
                Assert.That(legend.Stage, Is.EqualTo(LastBellsSystem.LegendStage.Personal));
            }
            if (code is "A04" or "A05")
            {
                var companion = entities.SpawnEntity("MobHuman", p.Center);
                if (code == "A04")
                {
                    server.System<MobStateSystem>().ChangeMobState(companion, MobState.Critical);
                    var dressings = entities.SpawnEntity("MedievalBeeHoneyBandage", p.Center);
                    Assert.That(hands.TryPickupAnyHand(actor, dressings), Is.True);
                }
                var guest = server.PlayerMan.CreateAndAddSession(new NetUserId(Guid.NewGuid()), "Companion");
                // The second survivor has a mind, but no network channel on this single-client pair.
                server.PlayerMan.RemoveSession(guest, removeData: false);
                var minds = server.System<Content.Server.Mind.MindSystem>();
                minds.TransferTo(minds.CreateMind(guest.UserId).Owner, companion);
                Assert.That(Invoke(), Is.True);
                Assert.That(Invoke(), Is.False);
                return;
            }

            var input = code switch
            {
                "A01" => "MedievalFoodBreadRyeSlice",
                "A02" => "MedievalClothingOuterArmorFur",
                "A08" => "MedievalRevent50",
                _ => null,
            };
            var other = EntityUid.Invalid;
            if (input != null)
            {
                other = entities.SpawnEntity(input, p.Center);
                Assert.That(hands.TryPickupAnyHand(actor, other), Is.True);
                if (code == "A02")
                {
                    var armor = entities.GetComponent<MedievalArmorIntegrityComponent>(other);
                    server.System<MedievalArmorIntegritySystem>().SetCurrentArmorHP((other, armor), 0);
                }
            }
            if (code == "A07")
            {
                other = entities.SpawnEntity("MedievalMobWolf", p.At(0));
                entities.EnsureComponent<LastBellThreatComponent>(other);
            }
            Assert.That(Invoke(), Is.True);
            Assert.That(Invoke(), Is.False);
            if (code == "A02")
                Assert.That(entities.GetComponent<MedievalArmorIntegrityComponent>(other).CurrentArmorHP, Is.Positive);
            if (code == "A07")
                Assert.That(entities.HasComponent<LegendHobbledComponent>(other), Is.True);
            if (code == "A08")
                Assert.That(entities.GetComponent<StackComponent>(other).Count, Is.EqualTo(35));
            if (code is "A03" or "A07" or "A10")
            {
                Assert.That(hands.TryDrop(actor, item), Is.True);
                var next = entities.SpawnEntity("TestSekirArtifact", p.Center);
                Assert.That(hands.TryPickup(actor, next), Is.True);
                var lens = bells.BindLegend(next, proto.Index<ArtifactLegendPrototype>("A06"), p)!;
                lens.Stage = LastBellsSystem.LegendStage.Personal;
                Assert.That(bells.ActOnLegend(lens, actor, session, StoryAction.Invoke), Is.False);
            }
        });
        await pair.RunTicksSync(server.ResolveDependency<IGameTiming>().TickRate + 5);
        await pair.CleanReturnAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task PassingAndRestoringTheWeaponPreservesItsRollAndSingleChoice(bool install)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var client = pair.Client;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var transform = server.System<SharedTransformSystem>();
        var hands = server.System<SharedHandsSystem>();
        LastBellsSystem.Legend legend = null!;
        string initial = "";
        string[] old = null!;
        string sprite = "";
        var (actor, p, _) = await StoryTestSettlement.Create(pair);
        await server.WaitAssertion(() =>
        {
            var item = entities.SpawnEntity("TestSuperSwordArtifact", p.Center);
            Assert.That(hands.TryPickup(actor, item), Is.True);
            var rolled = entities.GetComponent<ArtifactComponent>(item);
            initial = entities.GetComponent<MetaDataComponent>(item).EntityName;
            old = rolled.Abilities.Keys.ToArray();
            sprite = rolled.CurrentSprite;
            Assert.That(sprite, Is.Not.Empty);
            Assert.That(old, Has.Length.EqualTo(2));
            legend = bells.BindLegend(item, proto.Index<ArtifactLegendPrototype>("A09"), p)!;
            Assert.That(legend, Is.Not.Null);
            var second = entities.SpawnEntity("TestSekirArtifact", p.Center);
            Assert.That(bells.BindLegend(second, legend.Kind, p), Is.Null);
            Assert.That(bells.BindLegend(second, proto.Index<ArtifactLegendPrototype>("A04"), p), Is.Not.Null);
            Assert.That(bells.BindLegend(entities.SpawnEntity("TestSpearArtifact", p.Center),
                proto.Index<ArtifactLegendPrototype>("A10"), p), Is.Not.Null);
            Assert.That(bells.BindLegend(entities.SpawnEntity("TestSwordArtifact", p.Center),
                proto.Index<ArtifactLegendPrototype>("A03"), p), Is.Null);
            Assert.That(bells.Legends.Count, Is.EqualTo(3));
            Assert.That(bells.ActOnLegend(legend, actor, session, StoryAction.Install), Is.False);
            for (var i = 0; i < 2; i++)
                Assert.That(bells.ActOnLegend(legend, actor, session,
                    (StoryAction) ((int) StoryAction.First + legend.Challenge.Pattern[i])), Is.True);
            Assert.That(hands.TryDrop(actor, item), Is.True);
            Assert.That(bells.ActOnLegend(legend, actor, session, StoryAction.First), Is.False);
            actor = entities.SpawnEntity("MobHuman", p.Center);
            server.PlayerMan.SetAttachedEntity(session, actor);
            Assert.That(hands.TryPickup(actor, item), Is.True);
            Assert.That(legend.Challenge.Progress, Is.EqualTo(2));
            for (var i = 2; i < 4; i++)
                Assert.That(bells.ActOnLegend(legend, actor, session,
                    (StoryAction) ((int) StoryAction.First + legend.Challenge.Pattern[i])), Is.True);
            Assert.That(legend.Stage, Is.EqualTo(LastBellsSystem.LegendStage.Ready));
            transform.SetCoordinates(actor, p.At(0));
            Assert.That(bells.ActOnLegend(legend, actor, session, StoryAction.Awaken), Is.False);
            transform.SetCoordinates(actor, p.Center);
        });
        await pair.RunTicksSync(16);
        await server.WaitAssertion(() => bells.ReadStories(actor));
        await pair.RunTicksSync(12);

        async Task Press(string text, int times = 1)
        {
            Button button = null!;
            await client.WaitAssertion(() =>
            {
                var root = client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
                var window = root.Children.OfType<StoryWindow>().Single();
                button = RescueProjectTest.Buttons(window.Contents).First(x => x.Text == Loc.GetString("story-action-" + text));
                Assert.That(button.PixelSize.X, Is.Positive);
            });
            for (var i = 0; i < times; i++)
            {
                var point = button.PixelSize / 2;
                var screen = new ScreenCoordinates(button.GlobalPixelPosition + point, button.Window!.Id);
                foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
                    await client.DoGuiEvent(button, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state,
                        screen, default, point / button.UIScale, point));
            }
            await pair.RunTicksSync(timing.TickRate / 2 + 6);
        }

        await Press(install ? "Install" : "Awaken", 2);
        if (!install)
            await Press("Invoke", 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(legend.Stage, Is.EqualTo(install ?
                LastBellsSystem.LegendStage.Installed : LastBellsSystem.LegendStage.Spent));
            Assert.That(p.Reserve, Is.EqualTo(install ? 1 : 0));
            Assert.That(entities.EntityExists(legend.Seal), Is.EqualTo(install));
            Assert.That(hands.IsHolding(actor, legend.Item), Is.True);
            Assert.That(bells.RestoreLegend("A09"), Is.False);
            entities.DeleteEntity(legend.Item);
            Assert.That(bells.RestoreLegend("A09"), Is.True);
            var restored = entities.GetComponent<ArtifactComponent>(legend.Item);
            Assert.That(restored.CurrentSprite, Is.EqualTo(sprite));
            Assert.That(restored.Abilities.Keys, Is.EquivalentTo(old));
            Assert.That(entities.GetComponent<MetaDataComponent>(legend.Item).EntityName, Is.EqualTo(initial));
            Assert.That(hands.TryPickup(actor, legend.Item), Is.True);
            foreach (var action in new[] { StoryAction.Install, StoryAction.Awaken, StoryAction.Invoke })
                Assert.That(bells.ActOnLegend(legend, actor, session, action), Is.False);
            entities.DeleteEntity(legend.Item);
            Assert.That(bells.RestoreLegend("A09"), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
