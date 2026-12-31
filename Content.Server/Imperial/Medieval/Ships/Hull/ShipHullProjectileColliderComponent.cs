using Robust.Shared.GameObjects;

namespace Content.Server.Imperial.Medieval.Ships.Hull;

/// <summary>
/// Marker for the hidden child entity that provides projectile-only collision for a ship's hull silhouette.
/// </summary>
[RegisterComponent]
public sealed partial class ShipHullProjectileColliderComponent : Component
{
    public EntityUid Grid;
}
