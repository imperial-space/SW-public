namespace Content.Server.Imperial.Medieval.Diet;

[RegisterComponent]
public sealed partial class MedievalProduceDietComponent : Component
{
    [ViewVariables]
    public float InitialSatiety;

    [ViewVariables]
    public float RemainingFraction = 1f;
}
