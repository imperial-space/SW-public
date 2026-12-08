using Content.Shared.DoAfter;
using Robust.Shared.Audio;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Cooking;

[RegisterComponent]
public sealed partial class MedievalMillstonesComponent : Component
{
    [DataField]
    public string ContainerId = "millstones_grain";

    [DataField(required: true)]
    public List<MedievalMillRecipe> Recipes = new();

    // seconds to grind, by loaded grain count
    [DataField]
    public List<float> GrindTimes = new() { 7f, 15f };

    [DataField]
    public SoundSpecifier? GrindSound;

    [DataField]
    public float SoundFadeTime = 0.5f;

    [DataField]
    public SoundSpecifier? LoadSound;

    [ViewVariables]
    public bool Grinding;

    public EntityUid? GrindStream;

    public DoAfterId? GrindDoAfter;

    public Container Grain = default!;
}

[DataDefinition]
public sealed partial class MedievalMillRecipe
{
    [DataField(required: true)]
    public EntProtoId Input;

    [DataField(required: true)]
    public EntProtoId Result;

    [DataField]
    public int Count = 2;
}

[Serializable, NetSerializable]
public enum MedievalMillVisuals : byte
{
    Grain,
    Working
}

[Serializable, NetSerializable]
public sealed partial class MedievalMillGrindDoAfterEvent : SimpleDoAfterEvent;
