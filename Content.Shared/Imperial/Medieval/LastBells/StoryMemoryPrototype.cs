using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.LastBells;

public enum MemorySurface : byte { Archive, Forge, Mines, Grove }

// The prototype ID is the road district. A district shares one interior per round.
[Prototype]
public sealed class StoryMemoryPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    // Districts with a four-person memorial register also take part in the Morbius vow.
    [DataField] public bool MemorialRegister;
    [DataField(required: true)] public MemorySurface Surface;
    [DataField(required: true)] public EntProtoId Witness;
    [DataField(required: true)] public List<EntProtoId> Objects = new();
    [DataField(required: true)] public List<EntProtoId> Furniture = new();
    [DataField(required: true)] public List<string> Layout = new();
}
