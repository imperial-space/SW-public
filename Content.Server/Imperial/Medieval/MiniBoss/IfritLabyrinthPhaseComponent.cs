using System.Numerics;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Turns the arena into a random fire labyrinth with a hidden heart for one of the ifrit encounter phases.
/// The labyrinth disappears when the heart is destroyed, letting the encounter spawn the next boss phase.
/// </summary>
[RegisterComponent, Access(typeof(IfritLabyrinthPhaseSystem))]
public sealed partial class IfritLabyrinthPhaseComponent : Component
{
    [DataField]
    public EntProtoId WallPrototype = "MedievalFireWallLabyrinth";

    [DataField]
    public EntProtoId HeartPrototype = "MedievalIfritFireHeart";

    [DataField]
    public EntProtoId MinionPrototype = "MedievalMobFireHostile";

    [DataField]
    public int MazeCells = 6;

    [DataField]
    public int CellSize = 3;

    [DataField]
    public float WallClearanceRadius = 1.6f;

    [DataField]
    public float CenterClearRadius = 1.5f;

    [DataField]
    public int InitialMinionCount = 2;

    [DataField]
    public int MaxMinions = 4;

    [DataField]
    public float MinionSpawnInterval = 8f;

    [DataField]
    public float MinionSpawnRadius = 0.78f;

    /// <summary>
    /// How long it takes the smoke to completely fill the maze, in seconds.
    /// </summary>
    [DataField]
    public float SmokeFillDuration = 120f;

    /// <summary>
    /// Grace period after the phase starts before smoke starts damaging players.
    /// </summary>
    [DataField]
    public float SmokeDamageDelay = 10f;

    [DataField]
    public float SmokeDamageMin = 0.35f;

    [DataField]
    public float SmokeDamageMax = 2.5f;

    [DataField]
    public float SmokeTickInterval = 1f;

    [DataField]
    public float SmokeBoundsPadding = 0.5f;

    /// <summary>
    /// Radius around the arena center in which leftovers from the previous phase
    /// (projectiles, fire walls and lingering explosions) are removed on phase start.
    /// </summary>
    [DataField]
    public float PreviousPhaseCleanupRadius = 30f;

    /// <summary>
    /// Health multiplier applied to the labyrinth heart for the current participant count.
    /// Values above 1 are used when more players are present in the encounter.
    /// </summary>
    [DataField]
    public float HealthScale = 1f;

    [ViewVariables]
    public TimeSpan PhaseStartTime;

    [ViewVariables]
    public TimeSpan NextSmokeDamageTime;

    [ViewVariables]
    public TimeSpan NextSmokeSyncTime;

    [ViewVariables]
    public EntityUid? Heart;

    [ViewVariables]
    public Vector2 HeartOffset;

    [ViewVariables]
    public readonly List<EntityUid> Walls = new();

    [ViewVariables]
    public readonly List<EntityUid> Minions = new();

    [ViewVariables]
    public TimeSpan NextMinionSpawnTime;

    [ViewVariables]
    public bool Finished;

    [ViewVariables]
    public bool Cleaned;
}
