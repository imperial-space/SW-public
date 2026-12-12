using Robust.Shared.GameObjects;

namespace Content.Shared.Imperial.Medieval.Calendar;

[RegisterComponent]
public sealed partial class CalendarSpawnMarkerComponent : Component
{
    [DataField("markerId"), ViewVariables(VVAccess.ReadWrite)]
    public string MarkerId { get; set; } = string.Empty;

    [DataField("displayName"), ViewVariables(VVAccess.ReadWrite)]
    public string? DisplayName { get; set; }

    [DataField("description"), ViewVariables(VVAccess.ReadWrite)]
    public string? Description { get; set; }
}
