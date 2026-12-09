using System.Numerics;

namespace Content.Shared.Imperial.Medieval.Poise.MeleeLockOn;

/// <summary>
/// Smooth Player-relative panning, bounded to keep the Player in view while allowing
/// the Target to leave it. Offsets are stored on the eye's axes.
/// </summary>
public sealed class MeleeLockOnCameraState
{
    private const float PanTolerance = 0.23f;
    private const float Response = 11f;
    private const float RestThresholdSquared = 0.000001f;

    private Vector2 _goal;
    private Vector2 _velocity;

    public Vector2 Offset { get; private set; }
    public bool IsAtRest => Offset == Vector2.Zero && _velocity == Vector2.Zero;

    public void Update(Vector2 desiredOffset, Vector2 viewHalfExtents, float playerEdgeLimit,
        bool followingAllowed, bool cameraEnabled, float frameTime, bool holdOffset = false)
    {
        if (!cameraEnabled || viewHalfExtents is not
            {
                X: > 0f and <= float.MaxValue,
                Y: > 0f and <= float.MaxValue,
            })
        {
            Reset();
            return;
        }

        var limit = Math.Clamp(playerEdgeLimit, 0f, 0.999f);
        if (followingAllowed && holdOffset)
        {
            Offset = LimitOffset(Offset, viewHalfExtents, limit);
            _goal = Offset;
            _velocity = Vector2.Zero;
            return;
        }

        var desired = followingAllowed ? LimitOffset(desiredOffset, viewHalfExtents, limit) : Vector2.Zero;
        if (desired == Vector2.Zero)
        {
            _goal = Vector2.Zero;
        }
        else
        {
            // Small back-and-forth changes in framing should leave the pan goal alone.
            var change = desired - _goal;
            var distance = change.Length();
            if (distance > PanTolerance)
                _goal = desired - change * (PanTolerance / distance);
        }

        _goal = LimitOffset(_goal, viewHalfExtents, limit);

        // Integrate a critically damped spring over the full frame. Its velocity
        // carries through a change of goal, keeping reversals and recentering smooth.
        var displacement = Offset - _goal;
        var rate = _velocity + Response * displacement;
        var decay = MathF.Exp(-Response * frameTime);
        var next = _goal + (displacement + rate * frameTime) * decay;
        _velocity = (_velocity - Response * rate * frameTime) * decay;

        // Zooming in must keep the player inside the smaller viewport immediately.
        Offset = LimitOffset(next, viewHalfExtents, limit);
        if (Offset != next)
            _velocity = Vector2.Zero;

        if (_goal == Vector2.Zero && Offset.LengthSquared() <= RestThresholdSquared &&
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

    public void Reset()
    {
        Offset = Vector2.Zero;
        _goal = Vector2.Zero;
        _velocity = Vector2.Zero;
    }
}
