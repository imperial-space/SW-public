using System.Numerics;

namespace Content.Server.Imperial.Medieval.RotatingProjectiles;

/// <summary>
/// Makes a projectile orbit around a center entity at a fixed radius and angular speed.
/// Position is recomputed every tick. Supports a smooth fly-out from a start position
/// and a smoothed (lagging) orbit center.
/// </summary>
[RegisterComponent, Access(typeof(OrbitingProjectileSystem))]
public sealed partial class OrbitingProjectileComponent : Component
{
    [DataField]
    public EntityUid? Center;

    [DataField]
    public float Radius = 2f;

    [DataField]
    public float AngularSpeed = 2f;

    [DataField]
    public float? StartAngle;

    [DataField]
    public bool DespawnWithCenter = true;

    [DataField]
    public float MaxCenterStepPerTick = 2f;

    [DataField]
    public float SpawnDuration = 0.4f;

    [DataField]
    public Vector2 SpawnStartPos;

    [DataField]
    public float CenterFollowLerp = 0.2f;

    [ViewVariables]
    public float CurrentAngle;

    [ViewVariables]
    public Vector2 LastCenterPos;

    [ViewVariables]
    public bool HasLastCenterPos;

    [ViewVariables]
    public Vector2 SmoothedCenterPos;

    [ViewVariables]
    public bool HasSmoothedCenter;

    [ViewVariables]
    public float SpawnElapsed;

    /// <summary>
    /// Runtime counter for throttling velocity/rotation updates.
    /// </summary>
    [ViewVariables]
    public int VelocityRefreshCounter;
}