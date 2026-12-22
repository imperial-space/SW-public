using System.Linq;
using Content.Server.Imperial.Medieval.NPCCombat;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Melee;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Ranged;
using Content.Server.NPC.Queries;
using Content.Server.NPC.Queries.Queries;
using Content.Shared.NPC;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCUtilitySystem
{
    private const float TargetSaturationPerNpc = 0.25f;

    private readonly Dictionary<EntityUid, int> _playerTargetCounts = new();
    private readonly Dictionary<EntityUid, EntityUid> _npcTargets = new();
    private GameTick? _targetSaturationTick;

    private EntityUid? GetTargetSaturationOwner(NPCBlackboard blackboard, UtilityQueryPrototype query)
    {
        if (!query.Query.Any(part => part is NearbyHostilesQuery))
            return null;

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return HasComp<ActiveNPCComponent>(owner) && !HasComp<ActorComponent>(owner) ? owner : null;
    }

    private float GetTargetSaturationMultiplier(EntityUid owner, EntityUid target)
        => 1f / (1f + TargetSaturationPerNpc * CountOtherNpcsTargetingPlayer(owner, target));

    public int CountOtherNpcsTargetingPlayer(EntityUid owner, EntityUid target)
    {
        if (!HasComp<ActorComponent>(target))
            return 0;

        RefreshTargetSaturation();
        var count = _playerTargetCounts.GetValueOrDefault(target);
        if (_npcTargets.TryGetValue(owner, out var ownTarget) && ownTarget == target)
            count--;

        return count;
    }

    private void RefreshTargetSaturation()
    {
        // Utility queries share one snapshot per tick, including planning and combat reevaluation.
        var tick = _timing.CurTick;
        if (_targetSaturationTick == tick)
            return;

        _targetSaturationTick = tick;
        _playerTargetCounts.Clear();
        _npcTargets.Clear();

        var query = EntityQueryEnumerator<ActiveNPCComponent, HTNComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var htn, out var transform))
        {
            if (!htn.Enabled || HasComp<ActorComponent>(uid))
                continue;

            var target = GetSaturationTarget(uid, htn);
            if (!HasComp<ActorComponent>(target) || !_xformQuery.TryGetComponent(target, out var targetTransform) ||
                targetTransform.MapID != transform.MapID)
                continue;

            _npcTargets.Add(uid, target);
            _playerTargetCounts[target] = _playerTargetCounts.GetValueOrDefault(target) + 1;
        }
    }

    private EntityUid GetSaturationTarget(EntityUid uid, HTNComponent htn)
    {
        if (TryComp<NPCMeleeCombatComponent>(uid, out var melee))
            return melee.Target;
        if (TryComp<NPCRangedCombatComponent>(uid, out var ranged))
            return ranged.Target;
        if (htn.Plan is not { } plan)
            return EntityUid.Invalid;

        // The combat components start after pursuit begins. Use the live plan's target while approaching.
        for (var i = plan.Index; i < plan.Tasks.Count; i++)
        {
            var targetKey = plan.Tasks[i].Operator switch
            {
                MeleeOperator upcomingMelee => upcomingMelee.TargetKey,
                GunOperator upcomingRanged => upcomingRanged.TargetKey,
                IntrinsicRangedCombatOperator upcomingHybrid => upcomingHybrid.TargetKey,
                _ => null,
            };
            if (targetKey != null && htn.Blackboard.TryGetValue<EntityUid>(targetKey, out var target, EntityManager))
                return target;
        }

        return EntityUid.Invalid;
    }
}
