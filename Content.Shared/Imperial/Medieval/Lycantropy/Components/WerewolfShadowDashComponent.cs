using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Lycantropy;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class WerewolfShadowDashComponent : Component
{
    [DataField, AutoNetworkedField]
    public float StaminaDamage = 200f;
}
