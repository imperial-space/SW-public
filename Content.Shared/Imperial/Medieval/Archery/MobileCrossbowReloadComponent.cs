using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Archery;

[RegisterComponent, NetworkedComponent]
public sealed partial class MobileCrossbowReloadComponent : Component
{
    [DataField]
    public float MovementMultiplier = 1f;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CrossbowReloadSlowdownComponent : Component
{
    [AutoNetworkedField]
    public Dictionary<ushort, float> ActiveReloads = new();
}
