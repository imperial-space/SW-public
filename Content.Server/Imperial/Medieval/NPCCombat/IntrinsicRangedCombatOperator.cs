using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Systems;
using Content.Shared.Imperial.Medieval.NPCCombat;

namespace Content.Server.Imperial.Medieval.NPCCombat;

/// <summary>Retains a combat target while the NPC chooses between its intrinsic attacks.</summary>
public sealed partial class IntrinsicRangedCombatOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entities = default!;

    [DataField] public string TargetKey = "Target";

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var valid = _entities.TryGetComponent<NpcRangedAttackComponent>(owner, out var attack) &&
            attack.Recovery > 0f &&
            blackboard.TryGetValue<EntityUid>(TargetKey, out var target, _entities) && target.IsValid();
        return Task.FromResult<(bool, Dictionary<string, object>?)>((valid, null));
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var combat = _entities.EnsureComponent<NPCRangedCombatComponent>(owner);
        combat.IntrinsicHybrid = true;
        combat.Target = blackboard.GetValue<EntityUid>(TargetKey);
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entities.TryGetComponent<NPCRangedCombatComponent>(owner, out var combat))
            return HTNOperatorStatus.Failed;

        if (blackboard.TryGetValue<EntityUid>(TargetKey, out var target, _entities) && target.IsValid())
            _entities.System<NPCCombatSystem>().SetIntrinsicHybridTarget(owner, combat, target);

        return combat.Status is CombatStatus.TargetUnreachable or CombatStatus.Unspecified
            ? HTNOperatorStatus.Failed
            : HTNOperatorStatus.Continuing;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        _entities.RemoveComponent<NPCMeleeCombatComponent>(owner);
        _entities.RemoveComponent<NPCRangedCombatComponent>(owner);
        blackboard.Remove<EntityUid>(TargetKey);
    }
}
