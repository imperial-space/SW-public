using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Ships.NpcShip;

/// <summary>
/// Added to an NPC ship when its crew is dead. Gradually damages the hull and floods the ship.
/// </summary>
[RegisterComponent]
public sealed partial class NpcShipBreakdownComponent : Component
{
    [DataField]
    public float IntervalSeconds = 2f;

    [DataField]
    public int TilesPerTick = 12;

    [DataField]
    public float FloodPerDamagedTile = 12f;

    [ViewVariables]
    public TimeSpan NextTick;
}
