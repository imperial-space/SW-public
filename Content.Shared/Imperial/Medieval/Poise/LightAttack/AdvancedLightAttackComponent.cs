using Content.Shared.Damage.Events;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

/// <summary>One weapon's stamina, preparation, commitment and recovery state.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class AdvancedLightAttackComponent : Component
{
    [DataField, AutoNetworkedField]
    public ProtoId<AdvancedAttackPresetPrototype> Preset = "Default";

    [DataField, AutoNetworkedField]
    public ProtoId<MedievalBlockProfilePrototype>? BlockProfile;

    [DataField, AutoNetworkedField]
    public bool? LightPenetrates;

    [DataField, AutoNetworkedField]
    public bool? ChargedPenetrates;

    [DataField, AutoNetworkedField]
    public bool? RequiresTwoHandedGrip;

    [DataField, AutoNetworkedField]
    public int? TwoHandedDamagePercent;

    /// <summary>Material tier for automatic costs. Omit to use the balance prototype's minimum.</summary>
    [DataField, AutoNetworkedField]
    public int? MaterialTier;

    /// <summary>Final light attack cost, including any desired material and craftsmanship adjustments.</summary>
    [DataField, AutoNetworkedField]
    public float? StaminaCost;

    /// <summary>Optional weapon override for whether its preset grants a charged attack.</summary>
    [DataField, AutoNetworkedField]
    public bool? ChargeEnabled;

    /// <summary>Final charged attack cost, regardless of charge progress.</summary>
    [DataField, AutoNetworkedField]
    public float? ChargeStaminaCost;

    [DataField, AutoNetworkedField]
    public float? ChargeMoveSpeedMultiplier;

    [DataField, AutoNetworkedField]
    public float? Windup;

    [DataField, AutoNetworkedField]
    public float? RaycastArc;

    [DataField, AutoNetworkedField]
    public EntProtoId? WindupEffect;

    // Optional weapon override for the minimum charging time.
    [DataField, AutoNetworkedField]
    public float? ChargeWindup;

    [DataField, AutoNetworkedField]
    public EntProtoId? ChargeWindupEffect;

    // Server-only ownership bookkeeping: do not remove explicitly supplied components.
    internal List<Type>? PresetGrantedSkillComponents;

    // Runtime fields deliberately have no DataField: prototype copying must not
    // try to serialize input events, sequence numbers or clock anchors.
    [ViewVariables, AutoNetworkedField]
    public AdvancedLightAttackPhase Phase;

    [ViewVariables, AutoNetworkedField]
    public EntityUid? Attacker;

    [ViewVariables, AutoNetworkedField]
    public LightAttackEvent? PendingAttack;

    [AutoNetworkedField]
    public StaminaCostPaidEvent CommittedStamina;

    [ViewVariables, AutoNetworkedField]
    public uint AttackId;

    [ViewVariables, AutoNetworkedField]
    public uint Revision;

    // light and charged attacks share one commitment per weapon.
    [ViewVariables, AutoNetworkedField]
    public bool IsCharged;

    [ViewVariables, AutoNetworkedField]
    public bool ParryCounterattack;

    [ViewVariables, AutoNetworkedField]
    public float? NpcHeavyArc;

    [AutoNetworkedField] internal NpcHeavyStrike? NpcHeavyStrike;

    [ViewVariables, AutoNetworkedField]
    public bool SecondaryHeld;

    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan MinimumChargeEnd;

    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan MaximumChargeEnd;

    // A normal release fixes power at ChargeEnds. Feints freeze power separately.
    // The second preparation ends at StrikeCueStarts and contact occurs at Strikes.
    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan ChargeEnds;

    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan? FrozenChargeAt;

    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan StrikeCueStarts;

    [ViewVariables, AutoNetworkedField]
    public bool PrimaryHeld;

    [ViewVariables, AutoNetworkedField]
    public bool UsesPrimaryLatch;

    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan Started;

    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan CueStarts;

    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan Strikes;

    [AutoNetworkedField]
    internal float OriginalWindup;

    // The slip deadline becomes the start of the pause once the slip completes.
    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan? FeintPauseAt;

    [ViewVariables, AutoNetworkedField]
    public TimeSpan FeintPauseExtension;

    [ViewVariables, AutoNetworkedField]
    public float FeintRecommitDamageBonus;

    [ViewVariables, AutoNetworkedField]
    public bool FeintRecommitted;

    /// <summary>Non-null only while a skill-owned attack is being prepared or resolved.</summary>
    [ViewVariables, AutoNetworkedField]
    public AdvancedSkillAttackSettings? SkillAttackSettings;

    /// <summary>Absolute multiplier from the skill's base damage; never compounded.</summary>
    [ViewVariables, AutoNetworkedField]
    public float SkillAttackDamageMultiplier = 1f;

    /// <summary>True until the authoritative schedule no longer accepts skill windup modifications.</summary>
    [AutoNetworkedField]
    public bool SkillWindupOpen;

    // Presentation status is separate from gameplay recovery: consuming a
    // commitment does not prove that the normal swing checks succeeded.
    [ViewVariables, AutoNetworkedField]
    public AdvancedMeleeVisualState PresentationState;

    [ViewVariables, AutoNetworkedField]
    public AdvancedMeleeVisualData? Presentation;

    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan PresentationStrike;

    // A paired real/simulation sample maps observer visuals onto server time.
    // Local attack prediction continues to use simulation time exclusively.
    [ViewVariables, AutoNetworkedField]
    public TimeSpan ServerRealSample;

    [ViewVariables, AutoNetworkedField]
    public TimeSpan ServerSimulationSample;

    // Local input-send bookkeeping, deliberately excluded from network state
    // and rollback. Only the owner's first-predicted input update advances it.
    public AdvancedLightAttackAimThrottle ClientAimThrottle;
}

[Serializable, NetSerializable]
public enum AdvancedLightAttackPhase : byte
{
    Idle,
    Preparing,
    Windup,
    Recovery,
    FeintPaused,
}

/// <summary>Derived wielder status; the two weapons retain independent timelines.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class AdvancedLightAttackUserComponent : Component
{
    [ViewVariables, AutoNetworkedField]
    public bool IsDualWielding;

    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan ParriedAttackStartDelayUntil;

    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan ParryAttackStartDelayUntil;

    // Server-side diagnostic streak measured in simulation ticks.
    internal TimeSpan LastFeintRemainder;
    internal int MatchingFeintCount;
}
