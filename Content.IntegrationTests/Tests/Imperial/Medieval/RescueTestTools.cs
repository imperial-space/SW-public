using System.Linq;
using Content.Client.Imperial.Medieval.LastBells;
using Content.IntegrationTests.Pair;
using Content.Server.GameTicking;
using Content.Shared.Interaction;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.UnitTesting;
using static Content.Server.Imperial.Medieval.LastBells.LastBellsSystem;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

internal static class RescueTestTools
{
    internal static void Tested(Project p)
    {
        p.Needs = Bill(p.Kind, 1);
        p.Installed.UnionWith([0, 1, 2]);
        p.Tested = true;
    }

    internal static EntityUid Survivor(TestPair pair, EntityCoordinates position)
    {
        var server = pair.Server;
        var guest = server.PlayerMan.CreateAndAddSession(new NetUserId(Guid.NewGuid()), Guid.NewGuid().ToString("N")[..8]);
        server.PlayerMan.RemoveSession(guest, removeData: false);
        var minds = server.System<Content.Server.Mind.MindSystem>();
        var passenger = server.EntMan.SpawnEntity("MobHuman", position);
        minds.TransferTo(minds.CreateMind(guest.UserId).Owner, passenger);
        return passenger;
    }

    internal static string Summary(TestPair pair)
    {
        var result = new RoundEndTextAppendEvent();
        pair.Server.EntMan.EventBus.RaiseEvent(EventSource.Local, result);
        return result.Text;
    }

    internal sealed class Board(TestPair pair, EntityUid actor)
    {
        private RescueWindow Window() =>
            pair.Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<RescueWindow>().Single();

        public async Task Open(EntityUid target)
        {
            await pair.Server.WaitAssertion(() =>
            {
                var at = pair.Server.EntMan.GetComponent<TransformComponent>(target).Coordinates;
                pair.Server.System<SharedTransformSystem>().SetCoordinates(actor, at);
            });
            await pair.RunTicksSync(12);
            await pair.Server.WaitAssertion(() =>
                pair.Server.System<SharedInteractionSystem>().UserInteraction(actor,
                    pair.Server.EntMan.GetComponent<TransformComponent>(target).Coordinates, target));
            await pair.RunTicksSync(12);
        }

        public async Task Press(string label)
        {
            var client = pair.Client;
            Button button = null!;
            await client.WaitAssertion(() =>
            {
                var window = Window();
                var text = Loc.GetString(label);
                button = RescueProjectTest.Buttons(window.Contents).Single(b => b.Text == text);
                Assert.That(button.Width, Is.Positive);
                Assert.That(button.GlobalPosition.Y + button.Height, Is.LessThanOrEqualTo(window.GlobalPosition.Y + window.Height));
            });
            var point = button.PixelSize / 2;
            var screen = new ScreenCoordinates(button.GlobalPixelPosition + point, button.Window!.Id);
            foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
                await client.DoGuiEvent(button, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick,
                    state, screen, default, point / button.UIScale, point));
            await pair.RunTicksSync(15);
        }

        public async Task Inspect(Action<RescueOverview> check)
        {
            await pair.Client.WaitAssertion(() =>
            {
                var diagram = Find(Window().Contents);
                Assert.That(diagram, Is.Not.Null);
                Assert.That(diagram!.Width, Is.GreaterThanOrEqualTo(325));
                Assert.That(diagram.Height, Is.GreaterThanOrEqualTo(90));
                check(diagram);
            });
        }

        internal static RescueOverview? Find(Control parent)
        {
            if (parent is RescueOverview diagram)
                return diagram;
            foreach (var child in parent.Children)
                if (Find(child) is { } result)
                    return result;
            return null;
        }
    }
}
