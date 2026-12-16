using Content.Shared.Actions;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CombatSkillComponent : Component
{
    [DataField, AutoNetworkedField] public EntProtoId? PrimaryAction;
    [DataField, AutoNetworkedField] public EntProtoId? SecondaryAction;
    [AutoNetworkedField] public EntityUid? PrimaryActionEntity;
    [AutoNetworkedField] public EntityUid? SecondaryActionEntity;
}

public sealed partial class CombatSkillTargetEvent : WorldTargetActionEvent;
public sealed partial class CombatSkillInstantEvent : InstantActionEvent;

/// <summary>Validated local dispatch to the weapon. Only the actual skill may mark it successful.</summary>
public sealed class CombatSkillUseEvent(EntityUid user, EntityUid action, int slot, EntityCoordinates? target) : HandledEntityEventArgs
{
    public EntityUid User { get; } = user;
    public EntityUid Action { get; } = action;
    public int Slot { get; } = slot;
    public EntityCoordinates? Target { get; } = target;
}
