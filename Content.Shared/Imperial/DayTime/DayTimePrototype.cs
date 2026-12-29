using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.DayTime;

// Imperial medieval DayTime start
[Prototype("daytime")]
public sealed partial class DayTimePrototype : IPrototype
// Imperial medieval DayTime end
{
    [IdDataField]
    public string ID { get; private set; } = default!;
    [DataField("colorStages")]
    public List<string> ColorStages = new();
    [DataField("timeStages")]
    public List<int> TimeStages = new();
}
