using Robust.Shared.Serialization;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

[Flags, Serializable, NetSerializable]
public enum SkillMovementFlags : byte
{
    None = 0,
    RequireCombatMode = 1 << 0,
    RequireHeldSource = 1 << 1,
    CancelOnBlock = 1 << 2,
    CancelOnPoiseBreak = 1 << 3,
    RequireGrounded = 1 << 4,
}

public enum SkillMovementEndReason : byte { Completed, Collision, Cancelled }
public sealed class SkillMovementStartedEvent(EntityUid source, EntProtoId? skillId) : EntityEventArgs
{
    public EntityUid Source { get; } = source;
    public EntProtoId? SkillId { get; } = skillId;
}

public sealed class SkillMovementEndedEvent(EntityUid source, EntProtoId? skillId, SkillMovementEndReason reason) : EntityEventArgs
{
    public EntityUid Source { get; } = source;
    public EntProtoId? SkillId { get; } = skillId;
    public SkillMovementEndReason Reason { get; } = reason;
}
