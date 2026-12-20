using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Lycantropy;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class WerewolfMoonRageComponent : Component
{
    [DataField, AutoNetworkedField]
    public float Modifier = 1.1f;
}
