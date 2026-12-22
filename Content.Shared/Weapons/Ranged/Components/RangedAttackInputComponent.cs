using Content.Shared.Actions;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Weapons.Ranged.Components;

/// <summary>Allows a gun to fire through the dedicated key and its targeting action.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RangedAttackInputComponent : Component
{
    [DataField]
    public EntProtoId Action = "ActionRangedAttack";

    [DataField, AutoNetworkedField]
    public EntityUid? ActionEntity;
}

public sealed partial class RangedAttackInputEvent : WorldTargetActionEvent;
