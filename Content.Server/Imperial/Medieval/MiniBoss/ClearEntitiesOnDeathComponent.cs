using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Удаляет указанные прототипы в радиусе при смерти владельца.
/// </summary>
[RegisterComponent, Access(typeof(ClearEntitiesOnDeathSystem))]
public sealed partial class ClearEntitiesOnDeathComponent : Component
{
    /// <summary>
    /// Список ID прототипов, которые нужно удалить.
    /// </summary>
    [DataField(required: true)]
    public List<string> PrototypesToClear = new();

    /// <summary>
    /// Радиус поиска сущностей для удаления (в тайлах).
    /// </summary>
    [DataField]
    public float Radius = 30f;
}