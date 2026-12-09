using Content.Shared.Damage;
using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.ArmorPiercing;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class APDamageOnHitComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    [ViewVariables(VVAccess.ReadWrite)]
    public DamageSpecifier Damage = default!;
}

