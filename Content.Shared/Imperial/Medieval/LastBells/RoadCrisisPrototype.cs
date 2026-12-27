using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.LastBells;

public enum RoadTactic : byte { Divide, Lure, Scatter, Snare, Weaken }

[Prototype]
public sealed class RoadCrisisPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public EntProtoId Enemy;
    [DataField(required: true)] public List<EntProtoId> Products = new();
    [DataField(required: true)] public int Percent;
    [DataField(required: true)] public RoadTactic Tactic;
    [DataField] public List<EntProtoId> Cargo = new();
    [DataField] public bool Waterfront;
}
