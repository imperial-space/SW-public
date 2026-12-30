using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.BadSmell;

/// <summary>
/// Component that makes an entity smell worse when manipulated, stepped-on or received when thrown upon.
/// </summary>
[RegisterComponent]
public sealed partial class StinkyComponent: Component
{
    [DataField]
    public float StinkOnPickup = 25f;
    [DataField]
    public float StinkOnWalkOver = 5f;
    [DataField]
    public float StinkOnThrowReceived = 45f;
}
