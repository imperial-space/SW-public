using System;
using System.Collections.Generic;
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
public sealed partial class LycantropyBriefingRoleComponent : Component
{
}

[RegisterComponent]
public sealed partial class LycantropyHunterBriefingRoleComponent : Component
{
}

[RegisterComponent, NetworkedComponent]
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
    public float PointsAuraMultiplier = 2f;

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
    public List<EntProtoId> StartingActions = new()
    {
        "WerewolfBloodFeelAction",
        "WerewolfTearingAction",
        "ProgenitorBloodFeastAction"
    };

    [DataField]
    public EntProtoId VoluntaryRoarAction = "ProgenitorVoluntaryRoarAction";

    [DataField]
    public EntProtoId StunRoarAction = "ProgenitorStunRoarAction";

    [DataField]
    public EntProtoId LycanRewardWolfAction = "LycantropyWolfMorphAction";

    [DataField]
    public EntProtoId InfectActionId = "WerewolfInfectAction";

    [DataField]
    public EntProtoId? StunRoarShockWavePrototype = "ProgenitorStunRoarShockWaveEffect";

    [DataField]
    public ProtoId<MedievalTelepathyChannelPrototype> RewardTelepathyChannel = "LycantropyTelepathy";

    public EntityUid? TargetLair;
    public EntityUid? TearingAction;
    public EntityUid? InfectAction;
    public bool InfectOn;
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

    public DoAfterId? ActiveBloodFeastDoAfter;
    public EntityUid? BloodFeastTarget;
    public TimeSpan NextBloodFeastTick;
    public TimeSpan BloodFeastTickInterval = TimeSpan.FromSeconds(0.5);
    public float BloodFeastDrainFractionPerTick = 0.2f;
    public float BloodFeastFullSlashDamage = 175f;
    public float BloodFeastFullBluntDamage = 100f;
    public float BloodFeastHealPerUnit = 0.5f;
    public float BloodFeastHumanoidHealMultiplier = 2f;
    public FixedPoint2 BloodFeastTotalHealed = FixedPoint2.Zero;
    public SoundSpecifier? BloodFeastTickSound;
}

[RegisterComponent]
public sealed partial class LycantropyProgenitorAuraComponent : Component
{
}

[RegisterComponent]
public sealed partial class LycantropyProgenitorLairComponent : Component
{
    [DataField]
    public EntProtoId? BrokenPrototype = "MedievalLycantropyProgenitorLairBroken";

    [DataField]
    public FixedPoint2 BreakDamageThreshold = FixedPoint2.New(1500);

    [DataField]
    public TimeSpan AttackNotifyCooldown = TimeSpan.FromSeconds(30);

    [DataField]
    public bool IsBroken;

    public EntityUid? LinkedProgenitor;
    public bool Completed;
    public TimeSpan NextAttackNotifyTime;
}

[RegisterComponent]
public sealed partial class LycantropyProgenitorLairAnchorComponent : Component
{
    [DataField]
    public EntProtoId LairPrototype = "MedievalLycantropyProgenitorLair";
}

[RegisterComponent]
public sealed partial class LycantropyProgenitorSpawnerComponent : Component
{
}

[Serializable, NetSerializable]
public sealed partial class ProgenitorLairDoAfterEvent : SimpleDoAfterEvent
{
}

[Serializable, NetSerializable]
public sealed partial class ProgenitorBloodFeastDoAfterEvent : SimpleDoAfterEvent
{
}

[RegisterComponent, NetworkedComponent]
public sealed partial class LycantropyProgenitorWolfComponent : Component
{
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

public sealed partial class ProgenitorVoluntaryRoarActionEvent : InstantActionEvent
{
}

public sealed partial class ProgenitorStunRoarActionEvent : InstantActionEvent
{
    [DataField]
    public float Radius = 7f;

    [DataField]
    public TimeSpan StunDuration = TimeSpan.FromSeconds(1);

    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/Imperial/Medieval/Werewolf/howl-far.ogg");
}

public sealed partial class ProgenitorBloodFeastActionEvent : EntityTargetActionEvent
{
    [DataField]
    public float MinBloodFraction = 0.1f;

    [DataField]
    public float DrainFractionPerTick = 0.2f;

    [DataField]
    public TimeSpan TickInterval = TimeSpan.FromSeconds(0.5);

    [DataField]
    public float FullSlashDamage = 175f;

    [DataField]
    public float FullBluntDamage = 100f;

    [DataField]
    public float RottenBluntDamage = 1000f;

    [DataField]
    public float HealPerBloodUnit = 0.5f;

    [DataField]
    public float HumanoidHealMultiplier = 2f;

    [DataField]
    public SoundSpecifier? TickSound = new SoundCollectionSpecifier("AlienClaw");
}

[ByRefEvent]
public readonly record struct LycantropyInfectionProgressEvent(
    EntityUid InfectedEntity,
    int InfectedCount,
    int UninfectedCount,
    int TotalRolePlayers,
    float InfectedRatio);
