using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.CombatMode;
using Content.Shared.Examine;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Tools.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Lycantropy;

public sealed partial class DirewolfMeleeOperator : HTNOperator, IHtnConditionalShutdown
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private SharedCombatModeSystem _combatMode = default!;
    private SharedContainerSystem _container = default!;
    private ExamineSystemShared _examine = default!;
    private MobStateSystem _mobState = default!;
    private NpcFactionSystem _npcFaction = default!;
    private SharedTransformSystem _transform = default!;
    private WeldableSystem _weldable = default!;

    [DataField("shutdownState")]
    public HTNPlanState ShutdownState { get; private set; } = HTNPlanState.TaskFinished;

    [DataField("targetKey", required: true)]
    public string TargetKey = "Target";

    [DataField("targetState")]
    public MobState TargetState = MobState.Alive;

    private const float ReselectInterval = 0.5f;
    private const string NextReselectTimeKey = "DirewolfNextReselectTime";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _combatMode = sysManager.GetEntitySystem<SharedCombatModeSystem>();
        _container = sysManager.GetEntitySystem<SharedContainerSystem>();
        _examine = sysManager.GetEntitySystem<ExamineSystemShared>();
        _mobState = sysManager.GetEntitySystem<MobStateSystem>();
        _npcFaction = sysManager.GetEntitySystem<NpcFactionSystem>();
        _transform = sysManager.GetEntitySystem<SharedTransformSystem>();
        _weldable = sysManager.GetEntitySystem<WeldableSystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var melee = _entManager.EnsureComponent<NPCMeleeCombatComponent>(owner);
        melee.MissChance = blackboard.GetValueOrDefault<float>(NPCBlackboard.MeleeMissChance, _entManager);
        melee.Target = blackboard.GetValue<EntityUid>(TargetKey);
        blackboard.SetValue(NextReselectTimeKey, _timing.CurTime + TimeSpan.FromSeconds(ReselectInterval));
    }

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (!blackboard.TryGetValue<EntityUid>(TargetKey, out var target, _entManager))
            return (false, null);

        if (PickDirewolfTargetOperator.IsIgnoredLycanTarget(_entManager, target))
            return (false, null);

        if (_entManager.TryGetComponent<MobStateComponent>(target, out var mobState) &&
            mobState.CurrentState > TargetState)
        {
            return (false, null);
        }

        return (true, null);
    }

    public void ConditionalShutdown(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        _combatMode.SetInCombatMode(owner, false);
        _entManager.RemoveComponent<NPCMeleeCombatComponent>(owner);
        blackboard.Remove<EntityUid>(TargetKey);
        blackboard.Remove<TimeSpan>(NextReselectTimeKey);
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        ConditionalShutdown(blackboard);
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        ConditionalShutdown(blackboard);
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        base.Update(blackboard, frameTime);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);

        if (!_entManager.TryGetComponent<NPCMeleeCombatComponent>(owner, out var combat) ||
            !blackboard.TryGetValue<EntityUid>(TargetKey, out var target, _entManager) ||
            target == EntityUid.Invalid ||
            !_entManager.EntityExists(target) ||
            _entManager.Deleted(target) ||
            _entManager.IsQueuedForDeletion(target) ||
            _entManager.TryGetComponent<MetaDataComponent>(target, out var meta) &&
            meta.EntityLifeStage >= EntityLifeStage.Terminating ||
            PickDirewolfTargetOperator.IsIgnoredLycanTarget(_entManager, target))
        {
            return HTNOperatorStatus.Failed;
        }

        combat.Target = target;

        if (_entManager.TryGetComponent<MobStateComponent>(target, out var mobState) &&
            mobState.CurrentState > TargetState)
        {
            return HTNOperatorStatus.Finished;
        }

        var nextReselect = blackboard.GetValueOrDefault<TimeSpan>(NextReselectTimeKey, _entManager);
        if (_timing.CurTime >= nextReselect)
        {
            blackboard.SetValue(NextReselectTimeKey, _timing.CurTime + TimeSpan.FromSeconds(ReselectInterval));

            if (ShouldSwitchTarget(owner, target, blackboard))
                return HTNOperatorStatus.Failed;
        }

        var status = combat.Status switch
        {
            CombatStatus.TargetOutOfRange or CombatStatus.Normal => HTNOperatorStatus.Continuing,
            _ => HTNOperatorStatus.Failed
        };

        if (status == HTNOperatorStatus.Continuing && ShutdownState == HTNPlanState.PlanFinished)
            status = HTNOperatorStatus.Finished;

        return status;
    }

    private bool ShouldSwitchTarget(EntityUid owner, EntityUid currentTarget, NPCBlackboard blackboard)
    {
        if (!_entManager.TryGetComponent<TransformComponent>(owner, out var ownerXform) ||
            !_entManager.TryGetComponent<TransformComponent>(currentTarget, out var currentXform))
        {
            return true;
        }

        var visionRadius = blackboard.GetValueOrDefault<float>(
            blackboard.GetVisionRadiusKey(_entManager),
            _entManager);
        if (visionRadius <= 0f)
            visionRadius = 10f;

        if (!PickDirewolfTargetOperator.IsValidCandidate(
                owner,
                currentTarget,
                currentTarget,
                visionRadius,
                _entManager,
                _timing,
                _mobState,
                _container,
                _weldable,
                _examine,
                _transform))
        {
            return true;
        }

        if (!ownerXform.Coordinates.TryDistance(_entManager, _transform, currentXform.Coordinates, out var currentDist))
            return true;

        foreach (var candidate in _npcFaction.GetNearbyHostiles(owner, visionRadius))
        {
            if (candidate == currentTarget)
                continue;

            if (!PickDirewolfTargetOperator.IsValidCandidate(
                    owner,
                    candidate,
                    currentTarget,
                    visionRadius,
                    _entManager,
                    _timing,
                    _mobState,
                    _container,
                    _weldable,
                    _examine,
                    _transform))
            {
                continue;
            }

            if (_entManager.TryGetComponent<TransformComponent>(candidate, out var candidateXform) &&
                ownerXform.Coordinates.TryDistance(_entManager, _transform, candidateXform.Coordinates, out var candDist) &&
                candDist + 1.0f < currentDist)
            {
                return true;
            }
        }

        return false;
    }
}
