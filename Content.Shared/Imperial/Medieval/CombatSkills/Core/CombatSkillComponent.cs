using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>Preset-granted configuration. Never stores player action entities or cooldowns.</summary>
// Настройки из пресета. Здесь не хранятся сущности действий игрока и данные о перезарядке.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CombatSkillComponent : Component
{
    /// <summary>Action prototype granted in the primary skill slot.</summary>
    // Прототип действия для основного слота навыка.
    [DataField, AutoNetworkedField] public EntProtoId? PrimaryAction;
    /// <summary>Action prototype granted in the secondary skill slot.</summary>
    // Прототип действия для дополнительного слота навыка.
    [DataField, AutoNetworkedField] public EntProtoId? SecondaryAction;
}
