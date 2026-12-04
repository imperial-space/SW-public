using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Cooking;

// an empty hand click has no position, so the client sends where it aims
[Serializable, NetSerializable]
public sealed class MedievalStoveAimEvent(NetEntity stove, NetCoordinates point) : EntityEventArgs
{
    public NetEntity Stove = stove;
    public NetCoordinates Point = point;
}
