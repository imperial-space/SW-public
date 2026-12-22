using System.Numerics;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.Medieval.Poise.MeleeLockOn;
using Robust.Client.Graphics;
using Robust.Client.GameObjects;
using Robust.Shared.Enums;
using Robust.Client.Player;
using Robust.Client.Input;
using Content.Client.Imperial.TargetOverlay;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.Poise.MeleeLockOn;

/// <summary>Draws the private melee-target sprite over the local player's target.</summary>
public sealed class MeleeLockOnMarkerOverlay : Overlay
{
    [Dependency] private readonly IEntitySystemManager _systems = default!;
    [Dependency] private readonly IEntityManager _entities = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IInputManager _input = default!;
    [Dependency] private readonly IEyeManager _eye = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private readonly SpriteSystem _sprites;
    private readonly SharedTransformSystem _transforms;
    private readonly MapSystem _maps;
    private readonly TargetOverlaySystem _projectileTargeting;
    private readonly MeleeLockOnTrackingSystem _tracking;

    private EntityUid? _animatedTarget;
    private TimeSpan _targetAnimationStart;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    private static readonly SpriteSpecifier.Rsi MarkerIcon = new(new ResPath("/Textures/Imperial/Medieval/Poise/MeleeLockOn/Curror1.rsi"), "target");
    private static readonly SpriteSpecifier.Rsi CursorIcon = new(new ResPath("/Textures/Imperial/Medieval/Poise/MeleeLockOn/Curror1.rsi"), "cursor");
    private static readonly Angle CursorAngleOffset = Angle.Zero;
    // The target dot is at texel (15, 16) in a 32×32 frame drawn one world unit wide.
    private static readonly Vector2 TargetMarkerPivotCorrection = new(0.5f / 32f, 0.5f / 32f);
    // Horizontal alignment measured against the Human sprite in the viewport.
    private static readonly Vector2 HumanMarkerScreenOffset = new(-0.5f / 32f, 0f);

    public MeleeLockOnMarkerOverlay()
    {
        IoCManager.InjectDependencies(this);
        _sprites = _systems.GetEntitySystem<SpriteSystem>();
        _transforms = _systems.GetEntitySystem<SharedTransformSystem>();
        _maps = _systems.GetEntitySystem<MapSystem>();
        _projectileTargeting = _systems.GetEntitySystem<TargetOverlaySystem>();
        _tracking = _systems.GetEntitySystem<MeleeLockOnTrackingSystem>();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_players.LocalEntity is not { } user ||
            !_entities.TryGetComponent<MeleeLockOnComponent>(user, out var lockOn))
        {
            _animatedTarget = null;
            return;
        }

        if (_animatedTarget != lockOn.Target)
        {
            _animatedTarget = lockOn.Target;
            _targetAnimationStart = _timing.RealTime;
        }

        // Preserve the locked marker while the player is selecting a replacement.
        if (lockOn.Target is { } target && _entities.HasComponent<TransformComponent>(target))
        {
            var targetCoords = _transforms.GetMapCoordinates(target);
            if (targetCoords.MapId == args.MapId && _tracking.GetDebugLineColor(user, target) is { } color)
            {
                var playerCoords = _transforms.GetMapCoordinates(user);
                if (playerCoords.MapId == args.MapId)
                {
                    args.WorldHandle.SetTransform(Matrix3x2.Identity);
                    args.WorldHandle.DrawLine(playerCoords.Position, targetCoords.Position, color);
                }
            }

            if (_tracking.ShouldDrawMarker(user, target))
            {
                var markerCoords = targetCoords;
                if (args.Viewport.Eye is { } markerEye &&
                    _entities.TryGetComponent<HumanoidAppearanceComponent>(target, out var humanoid) &&
                    humanoid.Species.Id == "Human")
                {
                    var offset = (-markerEye.Rotation).RotateVec(HumanMarkerScreenOffset);
                    markerCoords = new MapCoordinates(targetCoords.Position + offset, targetCoords.MapId);
                }

                var texture = _sprites.GetFrame(MarkerIcon, _timing.RealTime - _targetAnimationStart);
                DrawMarker(args, markerCoords, texture, Angle.FromDegrees(105), TargetMarkerPivotCorrection);
            }
        }

        // Preview the current target using the existing projectile cursor scan.
        if (lockOn.TargetingMode && args.Viewport.Eye is { } eye)
        {
            var hovered = _projectileTargeting.PickDamageableUnderCursor();
            var cursor = _eye.PixelToMap(_input.MouseScreenPosition.Position);
            var coords = hovered is { } candidate && _entities.HasComponent<TransformComponent>(candidate)
                ? _transforms.GetMapCoordinates(candidate)
                : cursor;
            DrawMarker(args, coords, _sprites.Frame0(CursorIcon), CursorAngleOffset - eye.Rotation);
        }
    }

    private void DrawMarker(in OverlayDrawArgs args, MapCoordinates coords, Texture texture,
        Angle? worldRotation = null, Vector2 pivotCorrection = default)
    {
        if (coords.MapId != args.MapId || !_maps.TryGetMap(coords.MapId, out var mapUid))
            return;

        var worldMatrix = _transforms.GetWorldMatrix(mapUid.Value);
        var invMatrix = _transforms.GetInvWorldMatrix(mapUid.Value);
        var localPosition = Vector2.Transform(coords.Position, invMatrix);
        var rotation = worldRotation is { } angle
            ? angle - new Angle(Math.Atan2(worldMatrix.M12, worldMatrix.M11))
            : Angle.Zero;
        var box = new Box2Rotated(Box2.UnitCentered.Translated(localPosition + pivotCorrection), rotation, localPosition);
        var handle = args.WorldHandle;
        handle.SetTransform(worldMatrix);
        handle.DrawTextureRect(texture, box, Color.White);
        handle.SetTransform(Matrix3x2.Identity);
    }
}
