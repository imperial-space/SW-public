using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Archery;

// Bow input samples are sent at most once per tick. The tick identifies the
// sample within the shot, and the release tick identifies the shot.
[Serializable, NetSerializable]
public readonly record struct BowAimSample(GameTick InputTick, Angle Direction);

[Serializable, NetSerializable]
public readonly record struct QueuedBowShot(
    GameTick InputTick,
    GameTick FireTick,
    TimeSpan ChargeEnds,
    TimeSpan ReleaseCueStarts,
    TimeSpan FiresAt,
    MapId Map,
    QueuedArcheryAmmo Ammo,
    float ChargeMultiplier,
    BowAimSample Aim);

[Serializable, NetSerializable]
public readonly record struct QueuedArcheryAmmo(NetEntity? Item, string? Prototype = null, int UnspawnedCount = 0);

[Serializable, NetSerializable]
public readonly record struct CrossbowLoad(NetEntity Loader, NetEntity Bolt, ushort DoAfterIndex, TimeSpan Starts, TimeSpan Ends);

[Serializable, NetSerializable]
public sealed class BowShotAimEvent(NetEntity bow, GameTick shotInputTick, BowAimSample aim) : EntityEventArgs
{
    public readonly NetEntity Bow = bow;
    public readonly GameTick ShotInputTick = shotInputTick;
    public readonly BowAimSample Aim = aim;
}

[Serializable, NetSerializable]
public sealed class BowShotQueuedEvent(NetEntity bow, GameTick shotInputTick, GameTick fireTick, BowAimSample aim)
    : EntityEventArgs
{
    public readonly NetEntity Bow = bow;
    public readonly GameTick ShotInputTick = shotInputTick;
    public readonly GameTick FireTick = fireTick;
    public readonly BowAimSample Aim = aim;
}

[Serializable, NetSerializable]
public sealed class BowAimCorrectionEvent(
    NetEntity bow, GameTick shotInputTick, GameTick predictedFireTick, GameTick aimInputTick) : EntityEventArgs
{
    public readonly NetEntity Bow = bow;
    public readonly GameTick ShotInputTick = shotInputTick;
    public readonly GameTick PredictedFireTick = predictedFireTick;
    public readonly GameTick AimInputTick = aimInputTick;
}

public sealed class PredictedBowLaunchEvent(
    NetEntity bow, GameTick shotInputTick, GameTick fireTick, BowAimSample aim) : EntityEventArgs
{
    public readonly NetEntity Bow = bow;
    public readonly GameTick ShotInputTick = shotInputTick;
    public readonly GameTick FireTick = fireTick;
    public readonly BowAimSample Aim = aim;
}
