namespace Content.Server.Imperial.Medieval.Ships.ShipDrowning;

/// <summary>
/// Raised on a ship grid right before it sinks and is deleted.
/// </summary>
[ByRefEvent]
public readonly record struct ShipSunkEvent;
