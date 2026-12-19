using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CombatSkillUserComponent : Component
{
    // Future preference UI can call CombatSkillSystem.SetLeftHanded on the server.
    [DataField, AutoNetworkedField] public bool LeftHanded;
    [AutoNetworkedField] public EntityUid? PrimaryAction;
    [AutoNetworkedField] public EntityUid? SecondaryAction;
    [AutoNetworkedField] public int ActiveSequences;

    // Server-owned action entities persist in the player's action container when locked.
    // Only the two accessible slots and the predicted sequence count need replication.
    internal readonly Dictionary<EntProtoId, EntityUid> KnownActions = new();
    internal readonly HashSet<EntProtoId> HeldSkills = new();
}
