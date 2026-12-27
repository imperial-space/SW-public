using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.LastBells;

public enum LegendPower : byte { Harvest, Tongs, Buckle, Needle, Bell, Lens, Horn, Scales, Crest, Ember }

[Prototype]
public sealed class ArtifactLegendPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public ProtoId<RoadCrisisPrototype> District;
    [DataField(required: true)] public StoryTrial Trial;
    [DataField(required: true)] public LegendPower Power;
    [DataField(required: true)] public StoryEffect Gift;
}
