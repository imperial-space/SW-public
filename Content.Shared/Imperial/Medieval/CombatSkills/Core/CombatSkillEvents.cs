using Content.Shared.Actions;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

public sealed partial class CombatSkillTargetEvent : WorldTargetActionEvent;
public sealed partial class CombatSkillInstantEvent : InstantActionEvent;

public sealed class CombatSkillUseEvent(EntityUid user, EntityUid action, EntProtoId skillId, int slot, EntityCoordinates? target) : HandledEntityEventArgs
{
    public EntityUid User { get; } = user;
    public EntityUid Action { get; } = action;
    public EntProtoId SkillId { get; } = skillId;
    public int Slot { get; } = slot;
    public EntityCoordinates? Target { get; } = target;

    /// <summary>Set by movement skills so Core can enforce movement-sequence exclusivity.</summary>
    public bool IsMovementSkill { get; set; }

    /// <summary>Only an explicit modification of the bound attack may bypass standard sequence timing.</summary>
    public bool ModifiesPendingAttack { get; set; }
}

/// <summary>Allows skill-specific user state to exist before predicted input.</summary>
public sealed class CombatSkillProviderEvent(EntityUid user) : EntityEventArgs
{
    public EntityUid User { get; } = user;
}

/// <summary>Queries skill-owned restrictions without coupling Core to a specific skill implementation.</summary>
public sealed class CombatSkillSequenceOptionsEvent(EntProtoId skillId) : EntityEventArgs
{
    public EntProtoId SkillId { get; } = skillId;
    public CombatSkillSequenceOptions Options { get; set; } = CombatSkillSequenceOptions.Default;

    /// <summary>Optional timing data for Core's diagnostics of attacks extended by subsequent activations.</summary>
    public CombatSkillAttackTiming? AttackTiming { get; set; }
}

/// <summary>
/// Configuration-only timing estimates in seconds. The skill supplies the minimum delay imposed by
/// its own effects (for example, dash duration); Advanced Combat still owns the real attack deadline.
/// </summary>
public readonly record struct CombatSkillAttackTiming(
    float InitialWindup,
    float WindupExtension,
    float MinimumReactivationDelay);

/// <summary>Mandatory stun/knockdown interruption, directed at the skill user.</summary>
public sealed class CombatSkillInterruptedEvent : EntityEventArgs;

public enum CombatSkillEndReason : byte
{
    Completed,
    Expired,
    Stunned,
    PoiseBroken,
    WeaponUnavailable,
    CombatModeExited,
    Cancelled,
    AttackFinished,
    AttackModificationDeadline,
}

/// <summary>Local simulation event. Completion means all activations were committed, not that their effects finished.</summary>
public sealed class CombatSkillSequenceEndedEvent(EntityUid action, EntProtoId skillId, int used, CombatSkillEndReason reason) : EntityEventArgs
{
    public EntityUid Action { get; } = action;
    public EntProtoId SkillId { get; } = skillId;
    public int Used { get; } = used;
    public CombatSkillEndReason Reason { get; } = reason;
}

/// <summary>Leave Next unset to finish the sequence after this strike.</summary>
public sealed class CombatSkillFollowupEvent(int completedStage) : EntityEventArgs
{
    public int CompletedStage { get; } = completedStage;
    public Content.Shared.Imperial.Medieval.Poise.LightAttack.AdvancedSkillAttackSettings? Next { get; set; }
}

/// <summary>Server notification on the persistent action when its physical provider changes.</summary>
public sealed class CombatSkillProviderChangedEvent(EntityUid user, EntityUid? previous, EntityUid? current) : EntityEventArgs
{
    public EntityUid User { get; } = user;
    public EntityUid? Previous { get; } = previous;
    public EntityUid? Current { get; } = current;
}

/// <summary>Read-only eligibility checks before any resources are spent.</summary>
public sealed class CombatSkillBeforeActivationEvent(EntityUid user, CombatSkillResourceCost cost) : EntityEventArgs
{
    public EntityUid User { get; } = user;
    public CombatSkillResourceCost Cost { get; } = cost;
    public bool Cancelled { get; set; }
}

/// <summary>Raised on the action after payment, before even a single-use sequence ends.</summary>
public sealed class CombatSkillActivatedEvent(EntityUid user, int index) : EntityEventArgs
{
    public EntityUid User { get; } = user;
    public int ActivationIndex { get; } = index;
    public bool Starting => ActivationIndex == 0;
}
