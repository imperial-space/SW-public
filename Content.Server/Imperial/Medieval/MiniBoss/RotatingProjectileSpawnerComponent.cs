using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype;

namespace Content.Server.Imperial.Medieval.RotatingProjectiles;

/// <summary>
/// Spawns orbiting projectiles around the owner. All orbit/projectile settings live in
/// <see cref="Layers"/>; each layer has its own prototype, radius, direction, timing,
/// lifetime, visual/sound, and alive limit.
/// </summary>
[RegisterComponent, Access(typeof(RotatingProjectileSpawnerSystem))]
public sealed partial class RotatingProjectileSpawnerComponent : Component
{
    /// <summary>
    /// If true, the owner must be alive (MobState.Alive) to spawn projectiles.
    /// </summary>
    [DataField]
    public bool RequireAlive = true;

    /// <summary>
    /// If the orbit center (owner) moves further than this distance (tiles) in a single tick,
    /// spawned projectiles are released from orbit and keep flying along their tangent.
    /// Zero or negative disables release-on-teleport.
    /// </summary>
    [DataField]
    public float MaxCenterStepPerTick = 2f;

    /// <summary>
    /// How long each projectile takes to fly out from the emitter to its orbit.
    /// Zero = spawn directly on the orbit.
    /// </summary>
    [DataField]
    public float SpawnDuration = 0.4f;

    /// <summary>
    /// Lerp factor for the smoothed orbit center. 0 = never follows, 1 = instant follow.
    /// </summary>
    [DataField]
    public float CenterFollowLerp = 0.2f;

    /// <summary>
    /// Orbit layers. Each layer is fully self-contained: projectile prototype, radius,
    /// direction, speed, spawn interval, lifetime, visual/sound, and alive limit.
    /// </summary>
    [DataField(required: true)]
    public List<OrbitLayer> Layers = new();

    // Runtime state.

    /// <summary>
    /// Projectiles spawned by this spawner, tagged with the layer index they belong to.
    /// </summary>
    [ViewVariables]
    public List<(EntityUid Uid, int LayerIndex)> SpawnedProjectiles = new();

    /// <summary>
    /// Per-layer runtime state, keyed by index in <see cref="Layers"/>.
    /// </summary>
    [ViewVariables]
    public Dictionary<int, OrbitLayerState> LayerStates = new();
}

[DataDefinition]
public sealed partial class OrbitLayer
{
    // --- Projectile ---

    /// <summary>
    /// Projectile prototype for this layer. Required.
    /// </summary>
    [DataField(required: true, customTypeSerializer: typeof(PrototypeIdSerializer<EntityPrototype>))]
    public string ProjectilePrototype = string.Empty;

    // --- Orbit geometry ---

    /// <summary>
    /// Minimum orbit radius for this layer (tiles).
    /// </summary>
    [DataField]
    public float MinRadius = 1.5f;

    /// <summary>
    /// Maximum orbit radius for this layer (tiles).
    /// </summary>
    [DataField]
    public float MaxRadius = 3f;

    /// <summary>
    /// +1 = counter-clockwise, -1 = clockwise.
    /// </summary>
    [DataField]
    public int Direction = 1;

    /// <summary>
    /// Minimum linear orbit speed for this layer (tiles/sec).
    /// </summary>
    [DataField]
    public float MinSpeed = 3f;

    /// <summary>
    /// Maximum linear orbit speed for this layer (tiles/sec).
    /// </summary>
    [DataField]
    public float MaxSpeed = 5f;

    // --- Spawn rhythm ---

    /// <summary>
    /// Minimum time between spawns for this layer.
    /// </summary>
    [DataField]
    public TimeSpan MinSpawnInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Maximum time between spawns for this layer.
    /// </summary>
    [DataField]
    public TimeSpan MaxSpawnInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Projectiles spawned per spawn event for this layer.
    /// </summary>
    [DataField]
    public int ProjectilesPerSpawn = 1;

    /// <summary>
    /// Delay before this layer's first spawn. Used to phase-shift layers.
    /// </summary>
    [DataField]
    public TimeSpan InitialDelay = TimeSpan.Zero;

    // --- Per-layer limits / visuals ---

    /// <summary>
    /// How long a spawned projectile from this layer lives.
    /// Zero or negative = infinite.
    /// </summary>
    [DataField]
    public TimeSpan ProjectileLifetime = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Maximum alive projectiles from this layer. 0 or negative = unlimited.
    /// </summary>
    [DataField]
    public int MaxAliveProjectiles = 20;

    /// <summary>
    /// Optional visual effect spawned once per this layer's spawn event, at the emitter.
    /// </summary>
    [DataField(customTypeSerializer: typeof(PrototypeIdSerializer<EntityPrototype>))]
    public string? SpawnEffect;

    /// <summary>
    /// Optional sound played once per this layer's spawn event, at the emitter.
    /// </summary>
    [DataField]
    public SoundSpecifier? SpawnSound;

    /// <summary>
    /// If true, the orbit angle is randomized per projectile; otherwise projectiles are evenly spaced.
    /// </summary>
    [DataField]
    public bool RandomizeAngles = true;
}

public sealed class OrbitLayerState
{
    public TimeSpan NextSpawn = TimeSpan.Zero;
    public int AliveCount;
}