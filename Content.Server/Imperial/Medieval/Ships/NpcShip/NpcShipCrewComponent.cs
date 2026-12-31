using Content.Shared.DoAfter;
using Robust.Shared.Map;

namespace Content.Server.Imperial.Medieval.Ships.NpcShip;

/// <summary>
/// Marks a mob spawned as part of an NPC ship crew.
/// </summary>
[RegisterComponent]
public sealed partial class NpcShipCrewComponent : Component
{
    [ViewVariables]
    public bool Captain;

    [ViewVariables]
    public bool Armored;

    [ViewVariables]
    public EntityUid? Station;

    [ViewVariables]
    public bool StationReady;

    [ViewVariables]
    public DoAfterId? StationDoAfter;

    [ViewVariables]
    public DoAfterId? FireDoAfter;

    [ViewVariables]
    public EntityCoordinates StationStandCoordinates;

    /// <summary>
    /// Set when every adjacent stand tile was occupied and the fallback tile already had a mob on it
    /// (for example the corpse of the previous operator). The crew member may then start operating
    /// the station from a little farther away instead of trying to overlap the body.
    /// </summary>
    [ViewVariables]
    public bool StationStandOccupied;

    [ViewVariables]
    public TimeSpan StationMoveDeadline;

    /// <summary>
    /// The crew member is fighting a boarder it actually sees. While this is in the future the
    /// crew member is not assigned to a station, so only the pirates that spot the intruder react.
    /// </summary>
    [ViewVariables]
    public TimeSpan IntruderAlertUntil;

    /// <summary>
    /// Temporary cooldown used so a crew member that just failed to reach a station does not
    /// immediately get the same station assigned again; another crew member gets a chance first.
    /// </summary>
    [ViewVariables]
    public TimeSpan StationCooldownUntil;

    [ViewVariables]
    public bool CaptainAliveSpeedBuffActive;

    [ViewVariables]
    public float CaptainAliveSpeedMultiplier = 1.5f;
}
