namespace Content.Server.Imperial.Medieval.Plague;

[RegisterComponent]
public sealed partial class GastriteComponent : Component
{
    [DataField]
    public float HungerDecayMultiplier = 1.2f;
}
