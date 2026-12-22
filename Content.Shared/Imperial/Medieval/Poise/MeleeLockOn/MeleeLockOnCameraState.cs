using System.Numerics;

namespace Content.Shared.Imperial.Medieval.Poise.MeleeLockOn;

/// <summary>
/// Smooth Player-relative panning, bounded to keep the Player in view while allowing
/// the Target to leave it. Offsets are stored on the eye's axes.
/// </summary>
public sealed class MeleeLockOnCameraState
{
    private const float Response = 14f;
    private const float RestThresholdSquared = 0.000001f;

    private Vector2 _velocity;

    public Vector2 Offset { get; private set; }
    public bool IsAtRest => Offset == Vector2.Zero && _velocity == Vector2.Zero;

    public void Update(Vector2 desiredOffset, Vector2 viewHalfExtents, float playerEdgeLimit,
        bool followingAllowed, bool cameraEnabled, float frameTime, bool holdOffset = false)
    {
        if (!cameraEnabled || !MeleeLockOnMath.ValidHalfExtents(viewHalfExtents) || !float.IsFinite(playerEdgeLimit))
        {
            Reset();
            return;
        }

        var limit = Math.Clamp(playerEdgeLimit, 0f, 0.999f);
        if (limit == 0f)
        {
            Reset();
            return;
        }

        if (followingAllowed && holdOffset)
        {
            Offset = LimitOffset(Offset, viewHalfExtents, limit);
            _velocity = Vector2.Zero;
            return;
        }

        // The original framing supplies the goal directly. Avoid a second dead zone
        // in the spring, which otherwise makes small reversals stick and then jump.
        var goal = followingAllowed ? LimitOffset(desiredOffset, viewHalfExtents, limit) : Vector2.Zero;

        // A resized viewport must constrain the current offset even when no time elapsed.
        Offset = ConstrainOffset(Offset, viewHalfExtents, limit);
        if (!float.IsFinite(frameTime) || frameTime <= 0f)
            return;

        // At this response a one-second stall has already almost settled. Avoid
        // extreme frame times overflowing the exact spring calculation.
        if (frameTime >= 1f)
        {
            Offset = goal;
            _velocity = Vector2.Zero;
            return;
        }

        // Exact critically damped spring step for a constant goal over this frame.
        var displacement = Offset - goal;
        var rate = _velocity + Response * displacement;
        var decay = MathF.Exp(-Response * frameTime);
        var next = goal + (displacement + rate * frameTime) * decay;
        _velocity = (_velocity - Response * rate * frameTime) * decay;
        Offset = ConstrainOffset(next, viewHalfExtents, limit);

        if (goal == Vector2.Zero && Offset.LengthSquared() <= RestThresholdSquared &&
            _velocity.LengthSquared() <= RestThresholdSquared)
            Reset();
    }

    private static Vector2 LimitOffset(Vector2 offset, Vector2 halfExtents, float limit)
    {
        var fraction = MathF.Max(MathF.Abs(offset.X) / halfExtents.X, MathF.Abs(offset.Y) / halfExtents.Y);
        if (!float.IsFinite(fraction))
            return Vector2.Zero;

        return fraction > limit ? offset * (limit / fraction) : offset;
    }

    private Vector2 ConstrainOffset(Vector2 offset, Vector2 halfExtents, float limit)
    {
        var fraction = Vector2.Abs(offset) / halfExtents;
        var largest = MathF.Max(fraction.X, fraction.Y);
        if (!float.IsFinite(largest) || !float.IsFinite(_velocity.X) || !float.IsFinite(_velocity.Y))
        {
            _velocity = Vector2.Zero;
            return Vector2.Zero;
        }

        // Preserve the original radial clamp. At an active edge, remove only the
        // component of velocity pointing out of the viewport; retain tangent motion.
        if (largest >= limit)
        {
            if (fraction.X >= fraction.Y && offset.X * _velocity.X > 0f)
                _velocity.X = 0f;
            if (fraction.Y >= fraction.X && offset.Y * _velocity.Y > 0f)
                _velocity.Y = 0f;
        }

        return largest > limit ? offset * (limit / largest) : offset;
    }

    public void Reset()
    {
        Offset = Vector2.Zero;
        _velocity = Vector2.Zero;
    }
}
