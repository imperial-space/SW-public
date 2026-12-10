using Robust.Shared.Map;

namespace Content.Server.Imperial.Medieval.Cooking;

[RegisterComponent]
public sealed partial class MedievalStoveAimComponent : Component
{
    [ViewVariables]
    public EntityUid? Stove;

    [ViewVariables]
    public EntityCoordinates Point;
}
