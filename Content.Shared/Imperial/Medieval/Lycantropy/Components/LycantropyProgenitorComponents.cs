using System;
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.Telepathy;
using Robust.Shared.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Lycantropy;

[RegisterComponent]
public sealed partial class LycantropyProgenitorComponent : Component
{
    [DataField]
    public TimeSpan AutoRoarInterval = TimeSpan.FromSeconds(60);

    [DataField]
    public TimeSpan RoarTrackDuration = TimeSpan.FromSeconds(12);

    [DataField]
    public TimeSpan LairTrackDuration = TimeSpan.FromSeconds(15);

    [DataField]
    public Color PlayerTrackColor = Color.Crimson;

    [DataField]
    public Color LairTrackColor = Color.Gold;

    [DataField]
    public SoundSpecifier RoarSound = new SoundPathSpecifier("/Audio/Imperial/Medieval/Werewolf/howl-far.ogg");

    [DataField]
    public TimeSpan ArrivalTimeLimit = TimeSpan.FromMinutes(10);

    [DataField]
    public TimeSpan OverdueWarningLeadTime = TimeSpan.FromMinutes(1);

    [DataField]
    public TimeSpan OverdueDamageInterval = TimeSpan.FromSeconds(5);

    [DataField]
    public float OverdueBaseDamage = 5f;

    [DataField]
    public float OverdueDamageStep = 2f;

    [DataField]
    public string OverdueDamageType = "Blunt";

    [DataField]
    public float BrokenLairHealthMultiplier = 0.65f;

    [DataField]
    public float BrokenLairDamageMultiplier = 0.70f;

    [DataField]
    public TimeSpan LairChannelDuration = TimeSpan.FromSeconds(15);

    [DataField]
    public int BaseRewardPoints = 15;

    [DataField]
    public int DeathCurseBlockedNights = 2;

    [DataField]
    public float VoluntaryRoarBuffRadius = 25f;

    [DataField]
    public float VoluntaryRoarSpeedMultiplier = 1.2f;

    [DataField]
    public TimeSpan VoluntaryRoarSpeedDuration = TimeSpan.FromSeconds(10);

    [DataField]
    public float VoluntaryRoarHealPerSecond = 25f;

    [DataField]
    public TimeSpan VoluntaryRoarRegenDuration = TimeSpan.FromSeconds(10);

    [DataField]
    public EntProtoId VoluntaryRoarAction = "ProgenitorVoluntaryRoarAction";

    [DataField]
    public EntProtoId LycanRewardWolfAction = "LycantropyWolfMorphAction";

    [DataField]
    public ProtoId<MedievalTelepathyChannelPrototype> RewardTelepathyChannel = "LycantropyTelepathy";

    public EntityUid? TargetLair;
    public TimeSpan ArrivalDeadline;
    public TimeSpan NextAutoRoar;
    public TimeSpan NextOverdueTick;
    public int OverdueTickCount;
    public bool WeakenedByBrokenLair;
    public bool ReachedLair;
    public bool DeathHandled;
    public bool ApplyingOverdueDamage;
    public DoAfterId? ActiveLairDoAfter;
    public bool OverdueWarningSent;
    public bool OverdueDamageStartedNotified;
}

[RegisterComponent]
public sealed partial class LycantropyProgenitorLairComponent : Component
{
    [DataField]
    public EntProtoId? BrokenPrototype = "MedievalLycantropyProgenitorLairBroken";

    [DataField]
    public FixedPoint2 BreakDamageThreshold = FixedPoint2.New(1500);

    [DataField]
    public bool IsBroken;

    public EntityUid? LinkedProgenitor;
    public bool Completed;
}

[RegisterComponent]
public sealed partial class LycantropyProgenitorSpawnerComponent : Component
{
}

[Serializable, NetSerializable]
public sealed partial class ProgenitorLairDoAfterEvent : SimpleDoAfterEvent
{
}


[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class LycantropyProgenitorWolfComponent : Component
{
    [DataField, AutoNetworkedField]
    public float SpeedMultiplier = 1.2f;

    [DataField]
    public EntProtoId RevertAction = "LycantropyWolfRevertAction";
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class LycantropyRoarSpeedBuffComponent : Component
{
    [DataField, AutoNetworkedField]
    public float SpeedMultiplier = 1.2f;

    [DataField, AutoNetworkedField]
    public TimeSpan EndTime;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class LycantropyRoarRegenBuffComponent : Component
{
    [DataField, AutoNetworkedField]
    public float HealPerSecond = 25f;

    [DataField, AutoNetworkedField]
    public TimeSpan EndTime;

    public TimeSpan NextTick;
}

public sealed partial class LycantropyWolfMorphActionEvent : InstantActionEvent
{
    [DataField]
    public bool BlockedByCurse = true;

    [DataField]
    public TimeSpan TransformDuration = TimeSpan.FromSeconds(3);

    [DataField]
    public SoundSpecifier? Sound = new SoundCollectionSpecifier("WerewolfTransform");
}

public sealed partial class LycantropyWolfRevertActionEvent : InstantActionEvent
{
}

public sealed partial class ProgenitorVoluntaryRoarActionEvent : InstantActionEvent
{
}

[ByRefEvent]
public readonly record struct LycantropyInfectionProgressEvent(
    EntityUid InfectedEntity,
    int InfectedCount,
    int UninfectedCount,
    int TotalRolePlayers,
    float InfectedRatio);
