using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Factions;

[Serializable, NetSerializable]
public sealed class RequestFactionRouteEvent(int? destination = null) : EntityEventArgs
{
    public readonly int? Destination = destination;
}

// Only the next public waypoint on the actor's current map is sent to its own client.
[Serializable, NetSerializable]
public sealed class FactionWaypointEvent(NetEntity user, MapCoordinates? waypoint) : EntityEventArgs
{
    public readonly NetEntity User = user;
    public readonly MapCoordinates? Waypoint = waypoint;
}
