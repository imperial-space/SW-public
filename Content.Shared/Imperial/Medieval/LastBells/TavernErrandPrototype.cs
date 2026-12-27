using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.LastBells;

public enum TavernTask : byte
{
    Highest, Lowest, Odd, Relay, Sprint, Echo, Mirror, Lights, Scales, Brace, Trade, Cups,
}

public enum TavernAid : byte { Lookout, Rations, Ambush, Remedy }

[Prototype]
public sealed class TavernErrandPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public ProtoId<RoadCrisisPrototype> District;
    [DataField(required: true)] public int Cost;
    [DataField(required: true)] public EntProtoId Reward;
    [DataField(required: true)] public TavernAid Aid;
    [DataField(required: true)] public List<TavernTask> Stages = new();
    public int Minutes => Cost * 5 + 1;
}
