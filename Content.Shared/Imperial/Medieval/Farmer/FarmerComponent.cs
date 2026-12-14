using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Farmer;

[RegisterComponent, NetworkedComponent]
public sealed partial class FarmerComponent : Component
{
    [DataField]
    public int ExtraYield = 1;
}
