using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>Runtime state on a player-owned action entity, not on a weapon.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class CombatSkillSequenceStateComponent : Component
{
    [AutoNetworkedField] public EntityUid User;
    [AutoNetworkedField] public EntProtoId SkillId;
    // The actual equipped provider, not merely the shared skill prototype ID.
    [AutoNetworkedField] public EntityUid? EquipmentProvider;
    [AutoNetworkedField] public bool Active;
    [AutoNetworkedField] public int Used;
    [AutoNetworkedField] public bool MovementSkill;
    [AutoNetworkedField] public EntityUid? PendingAttackWeapon;
    [AutoNetworkedField] public uint PendingAttackId;
    [AutoNetworkedField] public bool OwnsPendingAttack;

    // Keep the attack reference even after the activation count is exhausted or
    // the modification deadline closes. A new sequence must wait for resolution.
    public bool IsAttackBound => Options.UseAttackBoundSequence && OwnsPendingAttack && PendingAttackId != 0;
    [AutoNetworkedField, AutoPausedField] public TimeSpan WindowEnd;
    [AutoNetworkedField, AutoPausedField] public TimeSpan NextUse;
    [AutoNetworkedField] public CombatSkillSequenceSettings Settings = new();
    [AutoNetworkedField] public CombatSkillSequenceOptions Options = CombatSkillSequenceOptions.Default;
}
