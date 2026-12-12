using Robust.Shared.GameObjects;

namespace Content.Shared.Imperial.Medieval.Sectors;

[RegisterComponent]
public sealed partial class MedievalSectorPortalComponent : Component
{
    [DataField(required: true)]
    public int TargetSectorId;
}
