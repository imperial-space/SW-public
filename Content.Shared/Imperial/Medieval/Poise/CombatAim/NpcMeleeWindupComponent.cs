using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Poise.CombatAim;

/// <summary>Windup limits for an intrinsic NPC melee attacker.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class NpcMeleeWindupComponent : Component
{
    [DataField, AutoNetworkedField]
    public ProtoId<NpcCombatTurningPresetPrototype> TurningPreset = "Normal";

    [DataField, AutoNetworkedField]
    public ProtoId<NpcWindupMovementPresetPrototype> MovementPreset = "Medium";
}
