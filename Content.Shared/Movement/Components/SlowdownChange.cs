using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared.Movement.Components;

/// <summary>
/// A change in the combined walk and sprint penalties. Age is relative to the
/// latest change so pausing the entity only needs to shift one timestamp.
/// </summary>
[Serializable, NetSerializable]
public readonly record struct SlowdownChange(TimeSpan Age, Vector2 Delta)
{
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan Ramp = TimeSpan.FromMilliseconds(200);
    public static readonly TimeSpan TotalTime = Delay + Ramp;

    public Vector2 PendingDelta(TimeSpan elapsed)
    {
        var progress = Math.Clamp((elapsed + Age - Delay) / Ramp, 0, 1);
        return Delta * (float)(1 - progress);
    }
}
