using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Plague;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class MedievalPlagueModifierComponent : Component
{
    [DataField, AutoNetworkedField]
    public float Speed = 1f;
    [DataField, AutoNetworkedField]
    public float Vision;

    [DataField, AutoNetworkedField]
    public bool VisionIsImpairment;
}
