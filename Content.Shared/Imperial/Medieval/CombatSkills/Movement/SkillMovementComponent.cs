using System.Numerics;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>Predicted actor motion, independent of the item's activation and cooldown state.</summary>
// Предсказываемое перемещение персонажа, независимое от активации и перезарядки предмета.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class SkillMovementComponent : Component
{
    /// <summary>Whether the actor is following a movement plan.</summary>
    // Движется ли персонаж по заданной траектории.
    [AutoNetworkedField] public bool Active;
    /// <summary>Item that initiated the movement.</summary>
    // Предмет, запустивший перемещение.
    [AutoNetworkedField] public EntityUid Source;
    /// <summary>Skill responsible for this movement, if any.</summary>
    // Навык, вызвавший перемещение, если он есть.
    [AutoNetworkedField] public EntProtoId? SkillId;
    /// <summary>Conditions checked while movement is in progress.</summary>
    // Условия, проверяемые во время перемещения.
    [AutoNetworkedField] public SkillMovementFlags Flags;
    /// <summary>Entity whose local coordinates define the movement path.</summary>
    // Сущность, в локальных координатах которой задана траектория.
    [AutoNetworkedField] public EntityUid Parent;
    /// <summary>Local position at the start of movement.</summary>
    // Локальная позиция в начале перемещения.
    [AutoNetworkedField] public Vector2 Start;
    /// <summary>Unit vector along the path in the parent's coordinate system.</summary>
    // Единичный вектор направления движения в системе координат родительской сущности.
    [AutoNetworkedField] public Vector2 Direction;
    /// <summary>Planned travel distance in meters after limiting the target distance.</summary>
    // Запланированная дистанция в метрах с учётом ограничения дальности.
    [AutoNetworkedField] public float Distance;
    /// <summary>Planned distance divided by duration, in meters per second.</summary>
    // Скорость в метрах в секунду, равная отношению дистанции ко времени движения.
    [AutoNetworkedField] public float Speed;
    /// <summary>Time left in the movement plan, in seconds.</summary>
    // Оставшееся время перемещения в секундах.
    [AutoNetworkedField] public float RemainingSeconds;
    /// <summary>Local position before the previous movement step.</summary>
    // Локальная позиция перед предыдущим шагом движения.
    [AutoNetworkedField] public Vector2 LastPosition;
    /// <summary>Forward distance requested last step, compared with actual progress to detect obstructions.</summary>
    // Ожидаемое продвижение за прошлый шаг. Сравнивается с фактическим для обнаружения препятствий.
    [AutoNetworkedField] public float ExpectedTravel;
}
