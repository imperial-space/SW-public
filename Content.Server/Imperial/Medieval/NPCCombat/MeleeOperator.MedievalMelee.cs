using Content.Server.NPC.Components;
using Content.Server.NPC.Systems;
using Content.Server.Imperial.Medieval.NPCCombat;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Robust.Shared.Timing;

namespace Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Melee;

public sealed partial class MeleeOperator
{
    [Dependency] private readonly IGameTiming _medievalTiming = default!;

    private bool ContinueMedievalMelee(NPCBlackboard blackboard, EntityUid owner)
    {
        if (!_entManager.TryGetComponent<NPCMeleeCombatComponent>(owner, out var combat))
            return false;

        if (_entManager.System<NPCCombatSystem>().HasCommittedMeleeAttack(owner, combat))
        {
            // Retain the committed target when the utility service reevaluates its choice.
            blackboard.SetValue(TargetKey, combat.Target);
            return true;
        }

        if (!_entManager.TryGetComponent<NpcTacticsComponent>(owner, out var tactics))
            return false;

        var current = combat.Target;
        var valid = _entManager.TryGetComponent<TransformComponent>(current, out var currentTransform) &&
            currentTransform.MapID == _entManager.GetComponent<TransformComponent>(owner).MapID &&
            (!_entManager.TryGetComponent<MobStateComponent>(current, out var state) || state.CurrentState <= TargetState);
        var now = _medievalTiming.CurTime;
        if (now >= tactics.NextTargetEvaluation || !valid)
        {
            var interval = tactics.TargetReevaluationInterval;
            tactics.NextTargetEvaluation = now + (interval > TimeSpan.Zero ? interval : TimeSpan.Zero);
            var result = _entManager.System<NPCUtilitySystem>().GetEntities(blackboard, "NearbyMeleeTargets", bestOnly: false);
            var best = result.GetHighest();
            var switchMultiplier = System.Math.Max(1f, tactics.TargetSwitchScoreMultiplier);
            if (best != EntityUid.Invalid && (!valid || !result.Entities.TryGetValue(current, out var score) ||
                result.Entities.TryGetValue(best, out var bestScore) && bestScore >= score * switchMultiplier))
                current = best;
            else if (!valid)
                current = EntityUid.Invalid;
        }

        blackboard.SetValue(TargetKey, current);
        return false;
    }
}
