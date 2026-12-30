using System.Numerics;

namespace Content.Server.Imperial.Medieval.RotatingProjectiles;

/// <summary>
/// Moves a projectile in a straight line at a constant velocity, independent of physics
/// body type and damping. Used when an orbiting projectile is released (e.g. on owner teleport).
/// Despawns after <see cref="Lifetime"/> seconds if positive.
/// </summary>
[RegisterComponent, Access(typeof(ReleasedProjectileSystem))]
public sealed partial class ReleasedProjectileComponent : Component
{
    /// <summary>
    /// Linear velocity in tiles/sec.
    /// </summary>
    [DataField]
    public Vector2 Velocity;

    /// <summary>
    /// Remaining lifetime in seconds. Zero or negative = infinite.
    /// </summary>
    [DataField]
    public float Lifetime = 0f;
}