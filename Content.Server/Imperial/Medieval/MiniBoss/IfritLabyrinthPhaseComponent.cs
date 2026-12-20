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
