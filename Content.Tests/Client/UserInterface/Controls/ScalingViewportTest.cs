using System;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client.Viewport;
using NUnit.Framework;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.UnitTesting;

namespace Content.Tests.Client.UserInterface.Controls;

[TestFixture]
public sealed class ScalingViewportTest : RobustIntegrationTest
{
    [Test]
    public async Task CursorProjectionUsesLocalPanWithoutChangingTheBaseEyeOffset()
    {
        using var client = new ClientIntegrationInstance(new()
        {
            LoadTestAssembly = false,
            Options = new()
            {
                LoadContentResources = false,
                LoadConfigAndUserData = false,
                PrototypeDirectory = new("/ViewportTestNoWorld/"),
                MountOptions = new()
                {
                    DirMounts = { Path.GetFullPath("../../RobustToolbox/Resources", TestContext.CurrentContext.TestDirectory) },
                },
            },
            BeforeStart = () => IoCManager.Resolve<IEntitySystemManager>().LoadExtraSystemType<ProjectionObserver>(),
        });
        await client.WaitIdleAsync();

        await client.WaitAssertion(() =>
        {
            client.EntMan.Startup();
            var pan = new Vector2(3, -2);
            var baseOffset = new Vector2(-1, 2);
            var eye = new Eye { Offset = baseOffset };
            var viewport = new ScalingViewport { ViewportSize = (640, 480), Eye = eye, LocalEyeOffset = pan };
            viewport.Arrange(new UIBox2(0, 0, 640, 480));

            var cursor = new Vector2(320, 240);
            var expectedOffset = baseOffset + pan;
            IEye expectedEye = eye;
            var checkNestedProjection = true;
            var projections = 0;
            client.EntMan.System<ProjectionObserver>().OnProjection = args =>
            {
                projections++;
                Assert.That(args.Viewport.Eye, Is.SameAs(expectedEye));
                Assert.That(expectedEye.Offset, Is.EqualTo(expectedOffset));

                if (!checkNestedProjection)
                    return;

                checkNestedProjection = false;
                viewport.PixelToMap(cursor);
                Assert.That(expectedEye.Offset, Is.EqualTo(expectedOffset));
            };

            viewport.PixelToMap(cursor);
            Assert.That(projections, Is.EqualTo(2));
            Assert.That(eye.Offset, Is.EqualTo(baseOffset));

            // A new base offset can arrive between projections while the local pan persists.
            var correctedOffset = new Vector2(2, 1);
            eye.Offset = correctedOffset;
            expectedOffset = correctedOffset + pan;
            viewport.PixelToMap(cursor);
            Assert.That(projections, Is.EqualTo(3));
            Assert.That(eye.Offset, Is.EqualTo(correctedOffset));

            viewport.Eye = expectedEye = new Eye { Offset = baseOffset };
            expectedOffset = baseOffset;
            viewport.PixelToMap(cursor);
            Assert.That(projections, Is.EqualTo(4));
            Assert.That(expectedEye.Offset, Is.EqualTo(baseOffset));
        });
    }

    [Test]
    public async Task VisualCameraOffsetDoesNotMutateLogicalEyeOrLoseLocalPan()
    {
        using var client = new ClientIntegrationInstance(new()
        {
            LoadTestAssembly = false,
            Options = new()
            {
                LoadContentResources = false,
                LoadConfigAndUserData = false,
                PrototypeDirectory = new("/ViewportTestNoWorld/"),
                MountOptions = new()
                {
                    DirMounts = { Path.GetFullPath("../../RobustToolbox/Resources", TestContext.CurrentContext.TestDirectory) },
                },
            },
            BeforeStart = () => IoCManager.Resolve<IEntitySystemManager>().LoadExtraSystemType<ProjectionObserver>(),
        });
        await client.WaitIdleAsync();

        await client.WaitAssertion(() =>
        {
            client.EntMan.Startup();
            var pan = new Vector2(3, -2);
            var baseOffset = new Vector2(-1, 2);
            var shake = new Vector2(0.25f, 0.5f);
            var eye = new Eye { Offset = baseOffset };
            var viewport = new ScalingViewport { ViewportSize = (640, 480), Eye = eye, LocalEyeOffset = pan };
            viewport.Arrange(new UIBox2(0, 0, 640, 480));

            client.EntMan.System<ProjectionObserver>().OnProjection = args =>
            {
                Assert.That(eye.Offset, Is.EqualTo(baseOffset));
                Assert.That(args.Viewport.Eye, Is.Not.SameAs(eye));
                Assert.That(args.Viewport.Eye!.Offset, Is.EqualTo(baseOffset + pan + shake));
            };

            viewport.SetVisualCameraOffset(shake, Angle.FromDegrees(1));
            viewport.PixelToMap(new Vector2(320, 240));
            Assert.That(eye.Offset, Is.EqualTo(baseOffset));

            viewport.SetVisualCameraOffset(Vector2.Zero, Angle.Zero);
            var resetObserved = false;
            client.EntMan.System<ProjectionObserver>().OnProjection = args =>
            {
                resetObserved = true;
                Assert.That(args.Viewport.Eye, Is.SameAs(eye));
                Assert.That(eye.Offset, Is.EqualTo(baseOffset + pan));
            };
            viewport.PixelToMap(new Vector2(320, 240));
            Assert.That(resetObserved, Is.True);
            Assert.That(eye.Offset, Is.EqualTo(baseOffset));
        });
    }

    public sealed class ProjectionObserver : EntitySystem
    {
        public Action<PixelToMapEvent>? OnProjection;

        public override void Initialize() => SubscribeLocalEvent<PixelToMapEvent>(ObserveProjection);

        private void ObserveProjection(ref PixelToMapEvent args) => OnProjection?.Invoke(args);
    }
}
