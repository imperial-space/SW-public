using Content.Shared.Damage;
using Robust.Shared.GameStates; // Imperial Medieval edit

namespace Content.Shared.Wieldable.Components;

// Imperial Medieval start
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(SharedWieldableSystem), Other = AccessPermissions.ReadExecute)]
// Imperial Medieval end
public sealed partial class IncreaseDamageOnWieldComponent : Component
{
    [DataField("damage", required: true), AutoNetworkedField] // Imperial Medieval edit
    public DamageSpecifier BonusDamage = default!;
}

