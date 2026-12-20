using System.Numerics;
using Content.Shared.Mobs.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.Lycantropy;

public sealed class WerewolfBloodFeelOverlay : Overlay
{
    [Dependency] private readonly IEntityManager _entity = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;

    private readonly SharedTransformSystem _transform;
    private readonly ContainerSystem _container;
    private readonly SpriteSystem _sprite;

    private readonly ShaderInstance _blurShaderX;
    private float _blurAmount = 0f;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    public WerewolfBloodFeelOverlay()
    {
        IoCManager.InjectDependencies(this);

        _blurShaderX = _proto.Index<ShaderPrototype>("BlurryVisionX").InstanceUnique();

        _container = _entity.System<ContainerSystem>();
        _transform = _entity.System<SharedTransformSystem>();
        _sprite = _entity.System<SpriteSystem>();
    }

    public void ResetBlur()
    {
        _blurAmount = 0f;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null)
            return;

        var eye = args.Viewport.Eye;
        if (eye == null)
            return;

        var mapId = eye.Position.MapId;
        var eyeRot = eye.Rotation;
        var worldBounds = args.WorldBounds.Enlarged(1.5f);
        var worldHandle = args.WorldHandle;

        _blurShaderX.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _blurShaderX.SetParameter("BLUR_AMOUNT", _blurAmount * -0.25f);
        worldHandle.UseShader(_blurShaderX);
        worldHandle.DrawRect(args.WorldBounds, Color.White);
        worldHandle.UseShader(null);

        var query = _entity.EntityQueryEnumerator<MobStateComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var entity, out _, out var sprite, out var xform))
        {
            if (sprite.DrawDepth < -3 || sprite.DrawDepth > 7)
                continue;

            if (xform.MapID != mapId)
                continue;

            if (_container.IsEntityInContainer(entity))
                continue;

            var worldPos = _transform.GetWorldPosition(xform);

            if (!worldBounds.Contains(worldPos))
                continue;

            DrawEntity((entity, sprite, xform), worldHandle, eyeRot);
        }
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        _blurAmount += args.DeltaSeconds * 0.25f;
        _blurAmount = Math.Clamp(_blurAmount, 0, 1);
    }

    private void DrawEntity(
        Entity<SpriteComponent, TransformComponent> ent,
        DrawingHandleWorld handle,
        Angle eyeRot)
    {
        var (uid, sprite, xform) = ent;
        var position = _transform.GetWorldPosition(xform);
        var rotation = _transform.GetWorldRotation(xform);

        handle.SetTransform(position, rotation);

        var originalColor = sprite.Color;

        try
        {
            _sprite.SetColor(uid, Color.DarkRed.WithAlpha((byte) 190));
            _sprite.RenderSprite((uid, sprite), handle, eyeRot, rotation, position);
        }
        finally
        {
            _sprite.SetColor(uid, originalColor);
            handle.SetTransform(Vector2.Zero, Angle.Zero);
        }
    }
}
