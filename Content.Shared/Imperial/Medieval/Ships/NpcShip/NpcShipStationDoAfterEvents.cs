using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Ships.NpcShip;

/// <summary>
/// Do-after for a crew member taking a station (helm or cannon).
/// </summary>
[Serializable, NetSerializable]
public sealed partial class NpcShipTakeStationDoAfterEvent : SimpleDoAfterEvent
{
}

/// <summary>
/// Do-after for a crew member firing a cannon.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class NpcShipCannonFireDoAfterEvent : SimpleDoAfterEvent
{
}
