using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Cooking;

[RegisterComponent]
public sealed partial class MedievalPanComponent : Component
{
    [DataField(required: true)]
    public MedievalCookChamber Chamber = new();

    [ViewVariables]
    public bool Cooking;

    public float TickTimer;
}

[Serializable, NetSerializable]
public enum MedievalPanVisuals : byte
{
    Item,
    Ready,
    Cooking
}
