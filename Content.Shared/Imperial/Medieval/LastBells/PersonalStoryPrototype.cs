using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.LastBells;

public enum StoryCalling : byte { Craft, Scout, Rescue, Bargain, Device, Research, Mystery }

public enum StoryTrial : byte
{
    Compare, Weigh, Trace, Rush, Echo, Reverse, Valves, Sort, Heat, Work, Witness, Swap, Balance, Unarmed,
}

public enum StoryEffect : byte
{
    Supper, Seeds, Berth, Shelter, Stock, Brace, Lookout, Decoy, Road, Rumours, Lamp, Torches, Medicine,
    Provisions, Rope, Pick, Hammer, Shield, Blade, Steel, Honey, Ash, Flood, Storm, Quake,
}

[Prototype]
public sealed class PersonalStoryPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public ProtoId<RoadCrisisPrototype> District;
    [DataField(required: true)] public StoryCalling Calling;
    [DataField(required: true)] public List<int> Testimony = new();
    [DataField(required: true)] public List<EntProtoId> Clues = new();
    [DataField(required: true)] public List<StoryTrial> Trials = new();
    [DataField(required: true)] public StoryEffect West;
    [DataField(required: true)] public StoryEffect East;
}
