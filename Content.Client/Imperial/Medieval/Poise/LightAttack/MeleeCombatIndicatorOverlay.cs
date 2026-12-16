using System.Numerics;
using Content.Shared.Imperial.Medieval.Poise.CombatAim;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;

namespace Content.Client.Imperial.Medieval.Poise.LightAttack;

internal enum AttackCueTint : byte
{
    Default,
    Strike,
    ParryWindow,
    BelowMinimumCharge,
    RangedCharge,
    FeintPaused,
    AwaitingStrike,
}

internal readonly record struct MeleeBlockAfterimage(MapId Map, Vector2 Center, float Height, Angle Heading,
    Texture Sprite, float Progress, Color Tint, bool Active);

internal readonly record struct MeleeParryTrailIndicator(MapId Map, Vector2 Center, float Height, Angle Heading, Texture Sprite);

internal readonly record struct MeleeOffBalanceArc(int Width, float Progress, MeleeIndicatorGuardSprites Sprites);

internal readonly record struct MeleeCombatIndicator(
    MapId Map,
    Vector2 Center,
    float Height,
    Angle AttackHeading,
    Angle GuardHeading,
    int GuardWidth,
    bool Parry,
    bool ActiveGuard,
    float DefenseProgress,
    MeleeOffBalanceArc? OffBalance,
    float? GuardCooldownRemaining,
    int AttackWidth,
    float? LeftArcDegrees,
    float? RightArcDegrees,
    float LeftProgress,
    float RightProgress,
    AttackCueTint LeftTint,
    AttackCueTint RightTint,
    bool Dual,
    Angle? Cursor,
    MeleeIndicatorSprites LeftSprites,
    MeleeIndicatorSprites RightSprites,
    MeleeIndicatorSprites DefenseSprites,
    Texture? PointerSprite,
    Texture? ParryReadySprite,
    double LoopTime);

internal sealed class MeleeCombatIndicatorOverlay : Overlay
{
    private const double AttackGap = 2;
    private const float HandRadius = 0.58f;
    private const float PointerRadius = 1.03f;
    private const float ActiveGuardRadiusScale = 0.82f;
    // Leave room for a south-facing aim pointer while the cooldown is visible during attacks.
    private const float GuardCooldownBarOffset = 1.16f;
    private const float ParrySpriteSize = 2f;
    private static readonly Color StrikeCueTint = Color.FromHex("#FF4040");
    private static readonly Color ParryWindowTint = Color.FromHex("#FFFF40");
    private static readonly Color BelowMinimumChargeTint = Color.FromHex("#808080");
    private static readonly Color RangedChargeTint = Color.FromHex("#ffce93");
    private static readonly Color FeintPausedTint = Color.FromHex("#d261ff");
    private static readonly Color ActiveGuardTint = Color.FromHex("#6096FF");
    private static readonly Color StanceGuardTint = Color.FromHex("#A7DCFF");

    internal static Color GetGuardFillTint(bool active) => active ? ActiveGuardTint : StanceGuardTint;

    // Each guard sprite covers this rectangle in body-height units before rotation about the actor.
    private static readonly Box2 GuardSpriteBounds = new(0.74f, -0.39f, 1f, 0.39f);

    private readonly IReadOnlyList<MeleeCombatIndicator> _indicators;
    private readonly IReadOnlyList<MeleeParryTrailIndicator> _parryTrails;
    private readonly IReadOnlyList<MeleeBlockAfterimage> _blockAfterimages;
    // A rectangle clipped against one line has at most five corners.
    private static readonly Vector2[] GuardTileCorners =
    [
        GuardSpriteBounds.BottomLeft,
        new(GuardSpriteBounds.TopRight.X, GuardSpriteBounds.BottomLeft.Y),
        GuardSpriteBounds.TopRight,
        new(GuardSpriteBounds.BottomLeft.X, GuardSpriteBounds.TopRight.Y),
    ];
    private static readonly double GuardTileHalfAngle =
        Math.Atan2(GuardSpriteBounds.TopRight.Y, GuardSpriteBounds.BottomLeft.X) * (180 / Math.PI);

    private readonly DrawVertexUV2D[] _sliceVertices = new DrawVertexUV2D[5];
    private readonly ShaderInstance _guardArcBackfill;

    public MeleeCombatIndicatorOverlay(IReadOnlyList<MeleeCombatIndicator> indicators,
        IReadOnlyList<MeleeBlockAfterimage> blockAfterimages,
        IReadOnlyList<MeleeParryTrailIndicator> parryTrails,
        ShaderInstance guardArcBackfill)
    {
        _indicators = indicators;
        _parryTrails = parryTrails;
        _blockAfterimages = blockAfterimages;
        _guardArcBackfill = guardArcBackfill;
    }

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV | OverlaySpace.ScreenSpace;

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.Space == OverlaySpace.ScreenSpace)
        {
            DrawGuardCooldownBars(args);
            return;
        }

        var handle = args.WorldHandle;
        handle.SetTransform(Matrix3x2.Identity);
        var bounds = args.WorldBounds.CalcBoundingBox();

        foreach (var afterimage in _blockAfterimages)
        {
            if (afterimage.Map == args.MapId && bounds.Enlarged(afterimage.Height * 1.2f).Contains(afterimage.Center))
                DrawBlockAfterimage(handle, afterimage);
        }

        foreach (var indicator in _indicators)
        {
            if (indicator.Map != args.MapId || !bounds.Enlarged(indicator.Height * 1.2f).Contains(indicator.Center))
                continue;

            if (indicator.AttackWidth > 0)
                DrawAttack(handle, indicator);
            if (indicator.Parry)
            {
                var pulse = indicator.DefenseSprites.ParryPulse.AtProgress(indicator.DefenseProgress).Texture;
                DrawSprite(handle, pulse, indicator.Center, indicator.Height * ParrySpriteSize, Angle.Zero);
            }

            if (indicator.GuardWidth > 0)
                DrawGuard(handle, indicator);

            if (indicator.OffBalance is { } offBalance)
                DrawGuard(handle, indicator, offBalance);

            if (indicator.ParryReadySprite is { } ready)
                DrawSprite(handle, ready, indicator.Center, indicator.Height * ParrySpriteSize, Angle.Zero);

            if (indicator.Cursor is { } cursor && indicator.PointerSprite is { } pointer)
                DrawPointer(handle, indicator, cursor, pointer);
        }

        foreach (var trail in _parryTrails)
        {
            var size = trail.Height * ParrySpriteSize;
            if (trail.Map == args.MapId && bounds.Enlarged(size * 0.5f).Contains(trail.Center))
                DrawSprite(handle, trail.Sprite, trail.Center, size, trail.Heading - MathHelper.PiOver2);
        }
    }

    private static void DrawBlockAfterimage(DrawingHandleWorld handle, MeleeBlockAfterimage afterimage)
    {
        var remaining = 1f - afterimage.Progress;
        var distance = 0.018f + 0.11f * (1f - remaining * remaining);
        var offset = new Vector2(distance, 0f);
        var guardBounds = GuardSpriteBounds;
        var radius = afterimage.Height * (afterimage.Active ? ActiveGuardRadiusScale : 1f);
        var bounds = new Box2(
            afterimage.Center + guardBounds.BottomLeft * radius + offset * afterimage.Height,
            afterimage.Center + guardBounds.TopRight * radius + offset * afterimage.Height);
        var rotation = afterimage.Heading - MathHelper.PiOver2;
        // The trail's frames already encode its fade.
        handle.DrawTextureRect(afterimage.Sprite, new Box2Rotated(bounds, rotation, afterimage.Center), afterimage.Tint);
    }

    private void DrawAttack(DrawingHandleWorld handle, MeleeCombatIndicator indicator)
    {
        var leftSprites = indicator.LeftSprites;
        var rightSprites = indicator.RightSprites;
        var left = leftSprites.Attack(indicator.AttackWidth);
        var leftTrack = left.Track.AtProgress(indicator.LeftProgress).Texture;
        var leftFill = left.Fill.AtProgress(indicator.LeftProgress).Texture;
        var rightTrack = leftTrack;
        var rightFill = leftFill;
        if (indicator.Dual)
        {
            var right = rightSprites.Attack(indicator.AttackWidth);
            rightTrack = right.Track.AtProgress(indicator.RightProgress).Texture;
            rightFill = right.Fill.AtProgress(indicator.RightProgress).Texture;
        }

        var leftTint = GetAttackTint(indicator.LeftTint);
        var rightTint = GetAttackTint(indicator.RightTint);
        var rotation = indicator.AttackHeading - MathHelper.PiOver2;
        (double Cos, double Sin)? clipRotation = null;
        if (leftTrack == rightTrack)
        {
            DrawSprite(handle, leftTrack, indicator.Center, 2f * indicator.Height, rotation, Color.White);
        }
        else
        {
            DrawSlice(handle, leftTrack, indicator, rotation, 0, 180, Color.White, ref clipRotation);
            DrawSlice(handle, rightTrack, indicator, rotation, -180, 0, Color.White, ref clipRotation);
        }

        var tip = indicator.AttackWidth * 0.5 - AttackGap;
        var sweep = tip - AttackGap;
        var leftEdge = tip - sweep * indicator.LeftProgress;
        var rightEdge = -tip + sweep * indicator.RightProgress;
        DrawSlice(handle, leftFill, indicator, rotation, leftEdge, tip, leftTint, ref clipRotation);
        DrawSlice(handle, rightFill, indicator, rotation, -tip, rightEdge, rightTint, ref clipRotation);

        DrawAttackBoundaries(handle, indicator, rotation, indicator.LeftArcDegrees, leftSprites.AttackBoundary,
            indicator.LeftProgress);
        if (indicator.RightArcDegrees != indicator.LeftArcDegrees)
            DrawAttackBoundaries(handle, indicator, rotation, indicator.RightArcDegrees, rightSprites.AttackBoundary,
                indicator.RightProgress);

        if (indicator.Dual)
        {
            var handOffset = Angle.FromDegrees((AttackGap + tip) * 0.5);
            DrawHand(handle, leftSprites.LeftHand.AtLoopTime(indicator.LoopTime).Texture, indicator,
                indicator.AttackHeading + handOffset);
            DrawHand(handle, rightSprites.RightHand.AtLoopTime(indicator.LoopTime).Texture, indicator,
                indicator.AttackHeading - handOffset);
        }
    }

    private static Color GetAttackTint(AttackCueTint tint) => tint switch
    {
        AttackCueTint.Strike => StrikeCueTint,
        AttackCueTint.ParryWindow => ParryWindowTint,
        AttackCueTint.BelowMinimumCharge => BelowMinimumChargeTint,
        AttackCueTint.RangedCharge => RangedChargeTint,
        AttackCueTint.FeintPaused => FeintPausedTint,
        AttackCueTint.AwaitingStrike => Color.White,
        _ => Color.White,
    };

    private static void DrawAttackBoundaries(DrawingHandleWorld handle, MeleeCombatIndicator indicator, Angle rotation,
        float? arcDegrees, MeleeIndicatorFrames frames, float progress)
    {
        if (arcDegrees is not { } width || width >= 360f)
            return;

        var halfArc = Angle.FromDegrees(width * 0.5);
        // The boundary sprite points right from the center of the same frame as the attack arc.
        var (texture, _) = frames.AtProgress(progress);
        var size = 2f * indicator.Height;
        DrawMirroredAttackBoundary(handle, texture, indicator.Center, size, rotation + halfArc);
        if (width > 0f)
            DrawSprite(handle, texture, indicator.Center, size, rotation - halfArc);
    }

    private static void DrawMirroredAttackBoundary(DrawingHandleWorld handle, Texture texture, Vector2 center, float size, Angle rotation)
    {
        var previousTransform = handle.GetTransform();
        var half = new Vector2(size * 0.5f);

        handle.SetTransform(center, rotation, new Vector2(1f, -1f));
        handle.DrawTextureRect(texture, new Box2(-half, half));
        handle.SetTransform(previousTransform);
    }

    private void DrawSlice(DrawingHandleWorld handle, Texture texture, MeleeCombatIndicator indicator,
        Angle rotation, double start, double end, Color tint, ref (double Cos, double Sin)? clipRotation)
    {
        if (start >= end)
            return;

        var basis = GetClipRotation(rotation, ref clipRotation);
        var (source, uvOrigin, uvScale) = GetTextureRegion(texture);

        _sliceVertices[0] = new DrawVertexUV2D(indicator.Center, uvOrigin + uvScale * 0.5f);
        _sliceVertices[1] = AtEdge(start);
        var count = 2;
        var firstCorner = Math.Floor((start - 45d) / 90d) * 90d + 135d;
        for (var corner = firstCorner; corner < end; corner += 90d)
            _sliceVertices[count++] = AtEdge(corner);

        _sliceVertices[count++] = AtEdge(end);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, source, _sliceVertices.AsSpan(0, count), tint);

        DrawVertexUV2D AtEdge(double degrees)
        {
            var ray = Angle.FromDegrees(degrees).ToVec();
            var edge = ray / MathF.Max(MathF.Abs(ray.X), MathF.Abs(ray.Y));
            var position = indicator.Center + RotateClippedPoint(edge, basis) * indicator.Height;
            var frameUv = (edge + Vector2.One) * 0.5f;
            return new DrawVertexUV2D(position, uvOrigin + frameUv * uvScale);
        }
    }

    private void DrawGuard(DrawingHandleWorld handle, MeleeCombatIndicator indicator,
        MeleeOffBalanceArc? offBalance = null)
    {
        const int step = MedievalCombatAimSystem.GuardStep;
        const int total = MedievalCombatAimSystem.GuardSectorCount;
        var width = offBalance?.Width ?? indicator.GuardWidth;
        var sectors = width / step;
        var gapHalfAngle = offBalance is { } draining ? width * 0.5 * draining.Progress : 0d;
        var heading = sectors == total ? Angle.Zero : indicator.GuardHeading;
        var start = -sectors * 0.5;
        var end = start + sectors;
        var last = (int) Math.Ceiling(end);
        var style = indicator.DefenseSprites;
        var active = indicator.ActiveGuard || offBalance != null;
        var sprites = offBalance?.Sprites ?? (active ? style.ActiveGuard : style.ToggleGuard);
        var fillTint = offBalance != null ? Color.Orange : GetGuardFillTint(active);
        var guardBounds = GuardSpriteBounds;
        var radius = indicator.Height * (active ? ActiveGuardRadiusScale : 1f);
        var bounds = new Box2(
            indicator.Center + guardBounds.BottomLeft * radius,
            indicator.Center + guardBounds.TopRight * radius);

        (Texture Frame, Texture? Fill)? fullSector = null;
        for (var slot = (int) Math.Floor(start); slot < last; slot++)
        {
            var (frame, fill) = slot < start ? SampleTile(sprites.CounterclockwiseHalf)
                : slot + 1 > end ? SampleTile(sprites.ClockwiseHalf)
                : (fullSector ??= SampleTile(sprites.Sector));
            var sectorAngle = (slot + 0.5) * step;
            var rotation = heading + Angle.FromDegrees(sectorAngle) - MathHelper.PiOver2;
            var tileBounds = new Box2Rotated(bounds, rotation, indicator.Center);
            if (offBalance != null)
                DrawOffBalanceTile(handle, indicator, gapHalfAngle, frame, fill, fillTint, tileBounds, rotation, sectorAngle);
            else
            {
                handle.DrawTextureRect(frame, tileBounds);
                if (fill != null)
                    handle.DrawTextureRect(fill, tileBounds, fillTint);
            }
        }

        (Texture Frame, Texture? Fill) SampleTile(MeleeIndicatorDefenseTile tile)
        {
            var frame = Sample(tile.Frame);
            return (frame, tile.Fill is { } fillFrames ? Sample(fillFrames) : null);
        }

        Texture Sample(MeleeIndicatorFrames frames)
            => (offBalance != null ? frames.AtProgress(1f)
                : indicator.ActiveGuard ? frames.AtProgress(indicator.DefenseProgress)
                : frames.AtLoopTime(indicator.LoopTime)).Texture;
    }

    private void DrawOffBalanceTile(DrawingHandleWorld handle, MeleeCombatIndicator indicator, double gapHalfAngle,
        Texture frame, Texture? fill, Color fillTint, Box2Rotated tileBounds, Angle rotation, double sectorAngle)
    {
        if (fill != null)
            handle.DrawTextureRect(frame, tileBounds);
        else if (gapHalfAngle > 0d)
        {
            handle.UseShader(_guardArcBackfill);
            handle.DrawTextureRect(frame, tileBounds);
            handle.UseShader(null);
        }

        var texture = fill ?? frame;
        if (gapHalfAngle <= 0d)
        {
            handle.DrawTextureRect(texture, tileBounds, fillTint);
            return;
        }

        (double Cos, double Sin)? clipRotation = null;
        DrawOffBalanceSide(handle, texture, tileBounds, indicator, rotation, -gapHalfAngle - sectorAngle, -1, fillTint,
            ref clipRotation);
        DrawOffBalanceSide(handle, texture, tileBounds, indicator, rotation, gapHalfAngle - sectorAngle, 1, fillTint,
            ref clipRotation);
    }

    private void DrawOffBalanceSide(DrawingHandleWorld handle, Texture texture, Box2Rotated tileBounds,
        MeleeCombatIndicator indicator, Angle rotation, double edge, int side, Color tint,
        ref (double Cos, double Sin)? clipRotation)
    {
        var cutoff = edge * side;
        if (cutoff >= GuardTileHalfAngle)
            return;
        if (cutoff <= -GuardTileHalfAngle)
        {
            handle.DrawTextureRect(texture, tileBounds, tint);
            return;
        }

        var basis = GetClipRotation(rotation, ref clipRotation);
        var (source, uvOrigin, uvScale) = GetTextureRegion(texture);

        // Cut along a ray from the actor so it crosses every sector at the same angle.
        var ray = Angle.FromDegrees(edge).ToVec();
        var guardBounds = GuardSpriteBounds;
        var uvCorner = guardBounds.BottomLeft;
        var uvSize = guardBounds.TopRight - uvCorner;
        var previous = GuardTileCorners[^1];
        var previousDistance = Distance(previous);
        var count = 0;
        foreach (var corner in GuardTileCorners)
        {
            var distance = Distance(corner);
            if ((previousDistance >= 0f) != (distance >= 0f))
            {
                var fraction = previousDistance / (previousDistance - distance);
                AddVertex(Vector2.Lerp(previous, corner, fraction));
            }

            if (distance >= 0f)
                AddVertex(corner);
            previous = corner;
            previousDistance = distance;
        }

        if (count >= 3)
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, source, _sliceVertices.AsSpan(0, count), tint);

        float Distance(Vector2 point) => side * (ray.X * point.Y - ray.Y * point.X);

        void AddVertex(Vector2 point)
        {
            var position = indicator.Center + RotateClippedPoint(point, basis) * (indicator.Height * ActiveGuardRadiusScale);
            var frameUv = (point - uvCorner) / uvSize;
            _sliceVertices[count++] = new DrawVertexUV2D(position, uvOrigin + frameUv * uvScale);
        }
    }

    private static (double Cos, double Sin)? GetClipRotation(Angle rotation, ref (double Cos, double Sin)? basis)
    {
        if (rotation.Theta == 0d)
            return null;

        return basis ??= (Math.Cos(rotation.Theta), Math.Sin(rotation.Theta));
    }

    private static Vector2 RotateClippedPoint(Vector2 point, (double Cos, double Sin)? rotation)
    {
        if (rotation is not { } basis)
            return point;

        return new Vector2(
            (float) (basis.Cos * point.X - basis.Sin * point.Y),
            (float) (basis.Sin * point.X + basis.Cos * point.Y));
    }

    private static (Texture Source, Vector2 Origin, Vector2 Scale) GetTextureRegion(Texture texture)
    {
        if (texture is not AtlasTexture atlas)
            return (texture, Vector2.Zero, Vector2.One);

        // Primitives draw from the atlas sheet using UVs for the selected frame.
        var source = atlas.SourceTexture;
        var size = (Vector2) source.Size;
        var origin = new Vector2(atlas.SubRegion.Left, source.Height - atlas.SubRegion.Bottom) / size;
        return (source, origin, atlas.SubRegion.Size / size);
    }

    private void DrawGuardCooldownBars(in OverlayDrawArgs args)
    {
        if (args.ViewportControl is not { } viewport)
            return;

        var handle = args.ScreenHandle;
        handle.SetTransform(Matrix3x2.Identity);
        var worldToScreen = viewport.GetWorldToScreenMatrix();
        var pixelsPerUnit = Vector2.TransformNormal(Vector2.UnitY, worldToScreen).Length();
        foreach (var indicator in _indicators)
        {
            if (indicator.Map != args.MapId || indicator.GuardCooldownRemaining is not { } remaining)
                continue;

            var height = indicator.Height * pixelsPerUnit;
            var center = Vector2.Transform(indicator.Center, worldToScreen) + new Vector2(0f, height * GuardCooldownBarOffset);
            var size = new Vector2(height * 0.58f, height * 0.064f);
            var topLeft = center - size / 2f;
            handle.DrawRect(UIBox2.FromDimensions(topLeft, size), Color.Black);
            handle.DrawRect(UIBox2.FromDimensions(topLeft, new Vector2(size.X * remaining, size.Y)), ActiveGuardTint);
        }
    }

    private static void DrawPointer(DrawingHandleWorld handle, MeleeCombatIndicator indicator, Angle cursor, Texture pointer)
    {
        var center = indicator.Center + cursor.ToWorldVec() * (PointerRadius * indicator.Height);
        DrawSprite(handle, pointer, center, 0.18f * indicator.Height,
            cursor - MathHelper.PiOver2);
    }

    private static void DrawHand(DrawingHandleWorld handle, Texture texture, MeleeCombatIndicator indicator,
        Angle heading)
    {
        var center = indicator.Center + heading.ToWorldVec() * (HandRadius * indicator.Height);
        DrawSprite(handle, texture, center, 0.14f * indicator.Height, Angle.Zero);
    }

    private static void DrawSprite(DrawingHandleWorld handle, Texture texture, Vector2 center, float size, Angle rotation,
        Color? tint = null)
    {
        var half = new Vector2(size * 0.5f);
        var bounds = new Box2Rotated(new Box2(center - half, center + half), rotation, center);
        handle.DrawTextureRect(texture, bounds, tint);
    }
}
