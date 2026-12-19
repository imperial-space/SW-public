using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>Preset-granted configuration. Never stores player action entities or cooldowns.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CombatSkillComponent : Component
{
    [DataField, AutoNetworkedField] public EntProtoId? PrimaryAction;
    [DataField, AutoNetworkedField] public EntProtoId? SecondaryAction;
}
