namespace Content.Shared.Imperial.Medieval.Cooking;

// sprite layers the client lights for the part a click would use
[RegisterComponent]
public sealed partial class MedievalCookHighlightComponent : Component
{
    [DataField]
    public string OvenLayer = "highlightOven";

    [DataField]
    public string PanLayer = "highlightPan";

    [DataField]
    public string PotLayer = "highlightPot";
}
