using Content.Shared.Imperial.Medieval.Archery;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.NPCCombat;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true, fieldDeltas: true), AutoGenerateComponentPause]
public sealed partial class RangedAttackWindupComponent : Component
{
    [DataField] public float CueArc = 120f;
    [AutoNetworkedField] public RangedAttackWindup? Pending;
    [AutoNetworkedField, AutoPausedField] public TimeSpan RecoveryEnds;

    internal List<BowAimSample>? AimHistory;
    internal BowAimSample? CorrectedAim;
}

[Serializable, NetSerializable]
public readonly record struct RangedAttackWindup(
    GameTick InputTick,
    GameTick ReleaseTick,
    MapId Map,
    TimeSpan Starts,
    TimeSpan ReleaseCueStarts,
    TimeSpan ReleasesAt,
    TimeSpan Recovery,
    float MovementMultiplier,
    bool UseAimHeading,
    BowAimSample Aim,
    NetCoordinates TargetPoint,
    NpcRangedWindupAnimation Animation);

[ByRefEvent]
public record struct RangedWindupReleaseEvent(RangedAttackWindup Attack, BowAimSample Aim)
{
    public bool Released;
}

[ByRefEvent]
public readonly record struct RangedWindupFinishedEvent(GameTick InputTick, bool Released);
