using Robust.Shared.Audio;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Cooking;

[RegisterComponent]
public sealed partial class MedievalOvenComponent : Component
{
    [DataField(required: true)]
    public MedievalCookChamber Chamber = new();

    [DataField]
    public SoundSpecifier? DoorSound;

    [DataField]
    public float DoorCooldown = 1.5f;

    // a closed iron stove glows much less
    [DataField]
    public float OpenLightEnergy = 1.5f;

    [DataField]
    public float ClosedLightEnergy = 0.5f;

    [ViewVariables]
    public bool DoorOpen;

    public TimeSpan NextDoorToggle;

    [ViewVariables]
    public MedievalOvenFire VisualFire;

    public float TickTimer;
}

// one place that cooks a single item by time: the firebox or the pan
[DataDefinition]
public sealed partial class MedievalCookChamber
{
    [DataField(required: true)]
    public string ContainerId = string.Empty;

    [DataField]
    public List<MedievalOvenRecipe> Recipes = new();

    // all times are in seconds
    [DataField]
    public float BurnAfter = 40f;

    [DataField]
    public Box2? Zone;

    // sprite state of the item lying inside
    [DataField]
    public Dictionary<EntProtoId, string> ItemStates = new();

    [DataField]
    public string NoItemState = "none";

    [DataField]
    public SoundSpecifier? ReadySound;

    [DataField]
    public LocId FullMessage = "medieval-oven-full";

    [ViewVariables]
    public float Progress;

    [ViewVariables]
    public float ReadyTimer;

    public ContainerSlot Slot = default!;

    public MedievalOvenRecipe? FindInput(string? id)
    {
        foreach (var recipe in Recipes)
        {
            if (recipe.Input.Id == id)
                return recipe;
        }

        return null;
    }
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
