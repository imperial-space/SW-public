using Robust.Shared.Audio;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Cooking;

[RegisterComponent]
public sealed partial class MedievalOvenComponent : Component
{
    [DataField]
    public string ContainerId = "oven_slot";

    [DataField]
    public List<MedievalOvenRecipe> Recipes = new();

    // all times are in seconds
    [DataField]
    public float BurnAfter = 40f;

    // clicks below this local y go to the firebox
    [DataField]
    public float ZoneTop;

    // sprite state of the item lying in the firebox
    [DataField]
    public Dictionary<EntProtoId, string> ItemStates = new();

    [DataField]
    public string NoItemState = "none";

    [DataField]
    public SoundSpecifier? DoorSound;

    [DataField]
    public SoundSpecifier? ReadySound;

    [ViewVariables]
    public bool DoorOpen;

    [ViewVariables]
    public float Progress;

    [ViewVariables]
    public float ReadyTimer;

    [ViewVariables]
    public MedievalOvenFire VisualFire;

    public float TickTimer;

    public ContainerSlot Slot = default!;
}

[DataDefinition]
public sealed partial class MedievalOvenRecipe
{
    [DataField(required: true)]
    public EntProtoId Input;

    [DataField(required: true)]
    public EntProtoId Result;

    [DataField(required: true)]
    public EntProtoId Burnt;

    [DataField]
    public float Time = 70f;
}

[Serializable, NetSerializable]
public enum MedievalOvenVisuals : byte
{
    Door,
    Fire,
    Item,
    Ready
}

[Serializable, NetSerializable]
public enum MedievalOvenFire : byte
{
    None,
    Open,
    OpenLow,
    Seam
}

[Serializable, NetSerializable]
public enum MedievalOvenReady : byte
{
    None,
    Ready,
    Burnt
}
