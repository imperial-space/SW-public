using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.DayTime;

[Prototype("daytime")]
public sealed partial class DayTimePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;
    [DataField("colorStages")]
    public List<string> ColorStages = new();
    [DataField("timeStages")]
    public List<int> TimeStages = new();
}
