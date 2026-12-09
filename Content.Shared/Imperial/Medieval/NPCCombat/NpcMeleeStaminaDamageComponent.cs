using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.NPCCombat;

/// <summary>Opt-in outgoing melee stamina damage based on the attack's poise damage.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class NpcMeleeStaminaDamageComponent : Component
{
    /// <summary>Raw stamina damage per point of attack poise damage.</summary>
    [DataField, AutoNetworkedField]
    public float StaminaDamageMultiplier = 1f;
}
