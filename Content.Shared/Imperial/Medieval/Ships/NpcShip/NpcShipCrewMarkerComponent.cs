using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Ships.NpcShip;

/// <summary>
/// Marker for NPC ship crew so client-side overlays can hide noisy action bars.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class NpcShipCrewMarkerComponent : Component
{
}
