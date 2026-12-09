using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Wielding;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class MedievalMeleeGripComponent : Component
{
    /// <summary>Grip settings for weapons that use the legacy attack system.</summary>
    [DataField]
    public ProtoId<AdvancedAttackPresetPrototype>? Preset;

    /// <summary>Keep the item’s usual in-hand action and allow wielding through the verb.</summary>
    [DataField, AutoNetworkedField]
    public bool WieldVerbOnly;

    /// <summary>Keep the split on map reload and scale the generated bonus with normal melee damage.</summary>
    [DataField, AutoNetworkedField]
    public bool DamageSplit;
}
