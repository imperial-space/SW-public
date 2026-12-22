using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>Runtime state on a player-owned action entity, not on a weapon.</summary>
// Текущее состояние хранится на сущности действия игрока, а не на оружии.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class CombatSkillSequenceStateComponent : Component
{
    /// <summary>Actor who activated this action.</summary>
    // Персонаж, активировавший действие.
    [AutoNetworkedField] public EntityUid User;
    /// <summary>Skill prototype associated with this sequence.</summary>
    // Прототип навыка, связанного с этой серией.
    [AutoNetworkedField] public EntProtoId SkillId;
    // The actual equipped provider, not merely the shared skill prototype ID.
    // Конкретный экипированный предмет, предоставляющий навык, а не общий идентификатор прототипа навыка.
    [AutoNetworkedField] public EntityUid? EquipmentProvider;
    /// <summary>Whether the activation sequence is open.</summary>
    // Продолжается ли серия активаций.
    [AutoNetworkedField] public bool Active;
    /// <summary>Number of activations already paid for in this sequence.</summary>
    // Число активаций в этой серии, за которые уже списаны ресурсы.
    [AutoNetworkedField] public int Used;
    /// <summary>Whether this sequence uses skill movement.</summary>
    // Использует ли серия перемещение с помощью навыка.
    [AutoNetworkedField] public bool MovementSkill;
    /// <summary>Weapon carrying the pending attack.</summary>
    // Оружие, для которого запланирован удар.
    [AutoNetworkedField] public EntityUid? PendingAttackWeapon;
    /// <summary>Identifier used to match attack updates and resolution to this sequence.</summary>
    // Идентификатор, связывающий изменения и завершение атаки с этой серией.
    [AutoNetworkedField] public uint PendingAttackId;
    /// <summary>Whether this sequence owns the attack it references.</summary>
    // Принадлежит ли указанная атака этой серии.
    [AutoNetworkedField] public bool OwnsPendingAttack;

    // Keep the attack reference even after the activation count is exhausted or
    // the modification deadline closes. A new sequence must wait for resolution.
    // Сохраняем ссылку на атаку даже после исчерпания активаций или окончания срока внесения изменений. Новую
    // серию можно начать только после завершения атаки.
    public bool IsAttackBound => Options.UseAttackBoundSequence && OwnsPendingAttack && PendingAttackId != 0;
    /// <summary>Game time when the ordinary follow-up window expires.</summary>
    // Момент игрового времени, когда закрывается обычное окно повторной активации.
    [AutoNetworkedField, AutoPausedField] public TimeSpan WindowEnd;
    /// <summary>Earliest game time for the next ordinary activation.</summary>
    // Самый ранний момент игрового времени для следующей обычной активации.
    [AutoNetworkedField, AutoPausedField] public TimeSpan NextUse;
    /// <summary>Timing and costs captured when the sequence began.</summary>
    // Интервалы времени и затраты, сохранённые в начале серии.
    [AutoNetworkedField] public CombatSkillSequenceSettings Settings = new();
    /// <summary>Skill restrictions captured for the current sequence.</summary>
    // Ограничения навыка, сохранённые для текущей серии.
    [AutoNetworkedField] public CombatSkillSequenceOptions Options = CombatSkillSequenceOptions.Default;
}
