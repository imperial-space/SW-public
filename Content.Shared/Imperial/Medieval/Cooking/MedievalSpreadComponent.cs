using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Cooking;

// used on a food item, turns it into the spread version
[RegisterComponent]
public sealed partial class MedievalSpreadComponent : Component
{
    [DataField(required: true)]
    public Dictionary<EntProtoId, EntProtoId> Results = new();

    [DataField]
    public LocId Message = "medieval-spread-done";

    [DataField]
    public SoundSpecifier? Sound;
}
