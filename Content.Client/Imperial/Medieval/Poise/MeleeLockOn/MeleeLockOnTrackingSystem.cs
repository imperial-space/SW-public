using System.Numerics;
using Content.Client.Eye;
using Content.Client.Movement.Systems;
using Content.Client.Viewport;
using Content.Shared.Examine;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Imperial.Medieval.Poise.MeleeLockOn;
using Content.Shared.Movement.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.Poise.MeleeLockOn;

/// <summary>Local camera follow and lock-on marker presentation.</summary>
public sealed class MeleeLockOnTrackingSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IEyeManager _eyes = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transforms = default!;
    [Dependency] private readonly SpriteSystem _sprites = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly MeleeLockOnSystem _lockOn = default!;
    [Dependency] private readonly IOverlayManager _overlays = default!;

    private MeleeLockOnMarkerOverlay _markerOverlay = default!;

    private EntityUid? _user;
    private EntityUid? _target;
    private ScalingViewport? _viewport;
    private uint _generation;
    private MapId _mapId = MapId.Nullspace;
    private TimeSpan? _outsideSince;
    private readonly MeleeLockOnCameraState _camera = new();
    private MeleeLockOnVisibilityCache _visibility;
    private bool _drawMarker;
    private bool _blinkOff;
    private Color? _debugLineColor;

    public bool DebugEnabled { get; set; }

    public override void Initialize()
    {
        base.Initialize();
        UpdatesOutsidePrediction = true;
        UpdatesAfter.Add(typeof(TransformSystem));
        UpdatesAfter.Add(typeof(EyeSystem));
        UpdatesAfter.Add(typeof(EyeLerpingSystem));
        UpdatesAfter.Add(typeof(ContentEyeSystem));
        SubscribeLocalEvent<MeleeLockOnComponent, MeleeLockOnChangedEvent>(OnLockChanged);
        _markerOverlay = new MeleeLockOnMarkerOverlay();
        _overlays.AddOverlay(_markerOverlay);
        _players.LocalPlayerDetached += OnPlayerDetached;
    }

    public override void Shutdown()
    {
        _players.LocalPlayerDetached -= OnPlayerDetached;
        Reset();
        _overlays.RemoveOverlay(_markerOverlay);
        base.Shutdown();
    }

    private void OnLockChanged(EntityUid user, MeleeLockOnComponent comp, ref MeleeLockOnChangedEvent args)
    {
        if (user == _user && comp.Target == null)
            ClearTarget();
    }

    public bool ShouldDrawMarker(EntityUid user, EntityUid target)
        => _user == user && _target == target && _drawMarker && !_blinkOff;

    public Color? GetDebugLineColor(EntityUid user, EntityUid target)
        => DebugEnabled && _user == user && _target == target ? _debugLineColor : null;

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        if (_players.LocalEntity is not { } user ||
            !TryComp<MeleeLockOnComponent>(user, out var comp) ||
            (comp.Target == null && _user == null) ||
            !TryComp<EyeComponent>(user, out var eye) || eye.Eye != _eyes.CurrentEye ||
            !TryGetViewport(out var viewport, out var screenBounds, out var halfExtents))
        {
            Reset();
            return;
        }

        var mapId = Transform(user).MapID;
        if (_user != user || _mapId != mapId)
        {
            Reset();
            _user = user;
            _mapId = mapId;
        }

        SetViewport(viewport);
        UpdateTracking(user, comp, viewport, screenBounds, halfExtents, frameTime);
        viewport.LocalEyeOffset = (-eye.Eye.Rotation).RotateVec(_camera.Offset);
    }

    private void UpdateTracking(EntityUid user, MeleeLockOnComponent comp, ScalingViewport viewport, Box2 screenBounds,
        Vector2 halfExtents, float frameTime)
    {
        var cameraEnabled = _lockOn.CanFollowCamera(user) && HasComp<ContentEyeComponent>(user);
        if (comp.Target is not { } target)
        {
            if (_target != null)
                ClearTarget();

            _camera.Update(Vector2.Zero, halfExtents, comp.MaxCameraPanFraction,
                false, cameraEnabled, frameTime);
            if (_camera.IsAtRest)
                Reset();

            return;
        }

        if (_target != target || _generation != comp.LockGeneration)
        {
            // The Player's lock and pan continue through a direct Target switch.
            // Only the new target's camera visibility state needs restarting.
            _target = target;
            _generation = comp.LockGeneration;
            _outsideSince = null;
            _visibility.Reset();
        }

        var now = _timing.CurTime;
        // A replacement may arrive before its entity state. Hold the current pan
        // during the normal tolerance, still respecting viewport resizing/zoom.
        if (!TryComp(target, out TransformComponent? targetTransform) || TerminatingOrDeleted(target) ||
            targetTransform.MapID != _mapId)
        {
            _outsideSince ??= now;
            _camera.Update(Vector2.Zero, halfExtents, comp.MaxCameraPanFraction,
                !MeleeLockOnMath.Expired(now, _outsideSince, comp.CameraTargetLossTolerance),
                cameraEnabled, frameTime, holdOffset: true);
            _drawMarker = false;
            _debugLineColor = null;
            return;
        }

        var targetPosition = _transforms.GetWorldPosition(target);
        var playerPosition = _transforms.GetWorldPosition(user);
        var delta = targetPosition - playerPosition;
        var visible = TargetVisible(user, target, targetTransform, viewport, screenBounds, now);
        _outsideSince = visible ? null : _outsideSince ?? now;

        // Viewport visibility controls camera follow. The server supplies the lock deadline.
        var expiresAt = comp.LockOnExpiresAt;
        var expired = expiresAt is { } deadline && now >= deadline;
        var canTrackTarget = !expired && (MetaData(target).Flags & MetaDataFlags.Detached) == 0;
        _drawMarker = canTrackTarget && visible;

        _blinkOff = MeleeLockOnMath.Warning(now, expiresAt, comp.LockOnExpiryWarningDuration) &&
                    // Two complete flashes per second, using game time rather than frames.
                    (int)(now.TotalSeconds * 4) % 2 != 0;

        var followingAllowed = canTrackTarget && cameraEnabled && !MeleeLockOnMath.Expired(now, _outsideSince, comp.CameraTargetLossTolerance);
        var toleranceRunning = _outsideSince != null && !MeleeLockOnMath.Expired(now, _outsideSince, comp.CameraTargetLossTolerance);
        _debugLineColor = expired ? null : toleranceRunning ? Color.Red :
            expiresAt != null ? Color.Yellow : Color.Green;
        var eyeRotation = _eyes.CurrentEye.Rotation;
        var normalOffset = MeleeLockOnMath.FollowOffset(delta, halfExtents, eyeRotation, comp.CameraPanStartThreshold,
            comp.CameraPanMultiplier, comp.FirstDistanceThreshold + comp.CameraFollowRangeExtension);
        var localOffset = eyeRotation.RotateVec(normalOffset);
        _camera.Update(localOffset, halfExtents,
            comp.MaxCameraPanFraction, followingAllowed, cameraEnabled, frameTime);
    }

    private bool TargetVisible(EntityUid user, EntityUid target, TransformComponent transform,
        ScalingViewport viewport, Box2 screenBounds, TimeSpan now)
    {
        if ((TryComp<BlindableComponent>(user, out var blind) && blind.IsBlind) ||
            (MetaData(target).Flags & (MetaDataFlags.Detached | MetaDataFlags.InContainer)) != 0 ||
            !TryComp<SpriteComponent>(target, out var sprite) || !sprite.Visible)
            return false;

        // An enemy is completely off screen only when its entire sprite has left the viewport.
        if (!OnScreen(target, transform, viewport, screenBounds))
            return false;

        // Keep cheap visibility/sprite-edge tests per frame; only raycast when the
        // cached LOS result expires. This also avoids allocating the predicate per frame.
        if (_visibility.TryGet(now, out var unoccluded))
            return unoccluded;

        unoccluded = _examine.InRangeUnOccluded(user, target, 0, predicate: entity => entity == user || entity == target);
        _visibility.Store(now, unoccluded);
        return unoccluded;
    }

    private bool OnScreen(EntityUid entity, TransformComponent transform, ScalingViewport viewport, Box2 screenBounds)
    {
        var (position, rotation) = _transforms.GetWorldPositionRotation(transform);
        if (!TryComp<SpriteComponent>(entity, out var sprite) || !sprite.Visible)
            return screenBounds.Contains(viewport.LogicalWorldToScreen(position));

        var bounds = _sprites.CalculateBounds((entity, sprite), position, rotation, _eyes.CurrentEye.Rotation);
        return screenBounds.Intersects(viewport.GetLogicalWorldToScreenMatrix().TransformBox(bounds));
    }

    private bool TryGetViewport(out ScalingViewport viewport, out Box2 screenBounds, out Vector2 halfExtents)
    {
        viewport = default!;
        screenBounds = default;
        halfExtents = default;
        if (_eyes.MainViewport is not ScalingViewport vp || vp.Eye != _eyes.CurrentEye || vp.PixelSize.X <= 0 || vp.PixelSize.Y <= 0)
            return false;

        // Intersect the rendered game with the control: excludes black bars and clipped
        // content, and accounts for separated chat/HUD layouts and display scaling.
        var matrix = vp.GetLocalToScreenMatrix();
        var renderedMin = Vector2.Transform(Vector2.Zero, matrix);
        var renderedMax = Vector2.Transform((Vector2)(vp.ViewportSize * vp.CurrentRenderScale), matrix);
        var minimum = Vector2.Max(renderedMin, vp.GlobalPixelPosition);
        var maximum = Vector2.Min(renderedMax, vp.GlobalPixelPosition + (Vector2)vp.PixelSize);
        if (maximum.X <= minimum.X || maximum.Y <= minimum.Y)
            return false;

        screenBounds = new Box2(minimum, maximum);
        var center = (minimum + maximum) / 2f;
        var left = vp.LogicalScreenToMap(new Vector2(minimum.X, center.Y)).Position;
        var right = vp.LogicalScreenToMap(new Vector2(maximum.X, center.Y)).Position;
        var top = vp.LogicalScreenToMap(new Vector2(center.X, minimum.Y)).Position;
        var bottom = vp.LogicalScreenToMap(new Vector2(center.X, maximum.Y)).Position;
        halfExtents = new Vector2(Vector2.Distance(left, right), Vector2.Distance(top, bottom)) / 2f;
        viewport = vp;
        return MeleeLockOnMath.ValidHalfExtents(halfExtents);
    }

    private void OnPlayerDetached(EntityUid user)
    {
        if (_user == user)
            Reset();
    }

    private void SetViewport(ScalingViewport? viewport)
    {
        if (_viewport == viewport)
            return;

        if (_viewport != null)
            _viewport.LocalEyeOffset = Vector2.Zero;

        _viewport = viewport;
    }

    private void Reset()
    {
        SetViewport(null);
        _user = null;
        _mapId = MapId.Nullspace;
        _camera.Reset();
        ClearTarget();
    }

    private void ClearTarget()
    {
        _target = null;
        _outsideSince = null;
        _visibility.Reset();
        _drawMarker = false;
        _blinkOff = false;
        _debugLineColor = null;
    }
}

/// <summary>A local LOS sample lasting at most 50 ms, with no allocation or per-frame delegate.</summary>
internal struct MeleeLockOnVisibilityCache
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.05);
    private TimeSpan _checkedAt;
    private bool _hasSample;
    private bool _unoccluded;

    public bool TryGet(TimeSpan now, out bool unoccluded)
    {
        unoccluded = _unoccluded;
        return _hasSample && now >= _checkedAt && now - _checkedAt < CheckInterval;
    }

    public void Store(TimeSpan now, bool unoccluded)
    {
        _checkedAt = now;
        _hasSample = true;
        _unoccluded = unoccluded;
    }

    public void Reset() => this = default;
}
