using System.Numerics;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.MiniBoss;

[DataDefinition]
public sealed partial class BossPhaseArenaSpawn
{
    [DataField(required: true)]
    public EntProtoId Prototype = default!;

    [DataField(required: true)]
    public List<Vector2> Positions = new();
}

/// <summary>
/// Сущность-арена, которая создаёт и отслеживает заспавненные элементы (например, огненные стены).
/// Все созданные элементы автоматически удаляются при удалении арены.
/// </summary>
[RegisterComponent, Access(typeof(BossPhaseArenaSystem))]
public sealed partial class BossPhaseArenaComponent : Component
{
    [DataField]
    public List<BossPhaseArenaSpawn> Spawns = new();

    /// <summary>
    /// Приблизительный радиус арены в тайлах.
    /// </summary>
    [DataField]
    public float Radius = 15f;

    [ViewVariables]
    public List<EntityUid> SpawnedEntities = new();
}
