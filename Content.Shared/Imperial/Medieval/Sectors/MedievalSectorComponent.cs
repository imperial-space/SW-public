using Robust.Shared.GameObjects;

namespace Content.Shared.Imperial.Medieval.Sectors;

[RegisterComponent]
public sealed partial class MedievalSectorComponent : Component
{
    [DataField(required: true), ViewVariables(VVAccess.ReadWrite)]
    public int SectorId;

    [DataField(required: true), ViewVariables(VVAccess.ReadWrite)]
    public string Name = string.Empty;
}
