namespace Content.Server.Imperial.Medieval.Plague;

[RegisterComponent]
public sealed partial class StomachCancerComponent : Component
{
    [DataField]
    public float HungerDecayMultiplier = 1.35f;
}
