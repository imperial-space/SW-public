using Robust.Shared.Map;

namespace Content.Shared.Imperial.Medieval.Cooking;

public static class MedievalStoveZones
{
    // zone is in tiles from the entity centre, null means anywhere
    public static bool Contains(SharedTransformSystem transform, EntityCoordinates own, Box2? zone, EntityCoordinates click)
    {
        if (zone is not { } box)
            return true;

        if (transform.ToMapCoordinates(click).MapId != transform.ToMapCoordinates(own).MapId)
            return false;

        // grid frame, not map frame, the grid may be rotated
        var local = transform.WithEntityId(click, own.EntityId);
        return box.Contains(local.Position - own.Position);
    }
}
