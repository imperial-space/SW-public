namespace Content.Shared.Imperial.Medieval.Cooking;

// burns bare hands for a while after leaving the oven
[RegisterComponent]
public sealed partial class MedievalCoolingComponent : Component
{
    [DataField]
    public float CoolTime = 30f;

    [ViewVariables]
    public TimeSpan? CoolAt;
}
