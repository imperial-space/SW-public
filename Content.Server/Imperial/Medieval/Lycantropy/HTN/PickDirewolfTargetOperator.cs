using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared.Examine;
using Content.Shared.Imperial.Medieval.Lycantropy;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Storage.Components;
using Content.Shared.Tools.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Lycantropy;

public sealed partial class PickDirewolfTargetOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private SharedContainerSystem _container = default!;
    private ExamineSystemShared _examine = default!;
    private MobStateSystem _mobState = default!;
    private NpcFactionSystem _npcFaction = default!;
    private PathfindingSystem _pathfinding = default!;
    private SharedTransformSystem _transform = default!;
    private WeldableSystem _weldable = default!;

    [DataField("key")]
    public string Key = "Target";

    [DataField("keyCoordinates")]
    public string KeyCoordinates = "TargetCoordinates";

    [DataField("pathfindKey")]
    public string PathfindKey = NPCBlackboard.PathfindKey;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _container = sysManager.GetEntitySystem<SharedContainerSystem>();
        _examine = sysManager.GetEntitySystem<ExamineSystemShared>();
        _mobState = sysManager.GetEntitySystem<MobStateSystem>();
        _npcFaction = sysManager.GetEntitySystem<NpcFactionSystem>();
        _pathfinding = sysManager.GetEntitySystem<PathfindingSystem>();
        _transform = sysManager.GetEntitySystem<SharedTransformSystem>();
        _weldable = sysManager.GetEntitySystem<WeldableSystem>();
    }

    public static bool IsIgnoredLycanTarget(IEntityManager entManager, EntityUid target)
    {
        if (entManager.HasComponent<WerewolfComponent>(target) ||
            entManager.HasComponent<LycantropyProgenitorComponent>(target) ||
            entManager.HasComponent<LycantropyProgenitorWolfComponent>(target))
        {
            return true;
        }

        return entManager.TryGetComponent<LycantropyComponent>(target, out var lycan) && lycan.ShareLycanIcon;
    }

    public static bool IsTargetAccessible(
        EntityUid owner,
        EntityUid target,
        SharedContainerSystem containerSys,
        IEntityManager entManager,
        WeldableSystem weldable)
    {
        if (!containerSys.TryGetContainingContainer((target, null, null), out var container))
            return true;

        if (container.Owner == owner)
            return false;

        if (entManager.TryGetComponent<EntityStorageComponent>(container.Owner, out var storage))
            return storage.Open || !weldable.IsWelded(container.Owner);

        return false;
    }

    public static bool IsValidCandidate(
        EntityUid owner,
        EntityUid target,
        EntityUid? currentTarget,
        float visionRadius,
        IEntityManager entManager,
        IGameTiming timing,
        MobStateSystem mobState,
        SharedContainerSystem containerSys,
        WeldableSystem weldable,
        ExamineSystemShared examine,
        SharedTransformSystem transform)
    {
        if (target == owner ||
            !entManager.EntityExists(target) ||
            entManager.Deleted(target) ||
            entManager.IsQueuedForDeletion(target) ||
            entManager.TryGetComponent<MetaDataComponent>(target, out var meta) &&
            meta.EntityLifeStage >= EntityLifeStage.Terminating ||
            !mobState.IsAlive(target) ||
            IsIgnoredLycanTarget(entManager, target) ||
            !IsTargetAccessible(owner, target, containerSys, entManager, weldable))
        {
            return false;
        }

        const float bufferRange = 0.5f;
        if (currentTarget == target &&
            entManager.TryGetComponent<NPCTargetMemoryComponent>(owner, out var memory) &&
            timing.CurTime - memory.LastSeen <= memory.TrackDuration &&
            entManager.TryGetComponent<TransformComponent>(owner, out var ownerXform) &&
            entManager.TryGetComponent<TransformComponent>(target, out var targetXform) &&
            ownerXform.Coordinates.TryDistance(entManager, transform, targetXform.Coordinates, out var dist) &&
            dist <= visionRadius + bufferRange)
        {
            return true;
        }

        return examine.InRangeUnOccluded(owner, target, visionRadius + bufferRange, null);
    }

    public List<(EntityUid Target, float DistSq)> CollectSortedCandidates(
        EntityUid owner,
        NPCBlackboard blackboard)
    {
        var result = new List<(EntityUid Target, float DistSq)>();
        if (!_entManager.TryGetComponent<TransformComponent>(owner, out var ownerXform))
            return result;

        var visionRadius = blackboard.GetValueOrDefault<float>(
            blackboard.GetVisionRadiusKey(_entManager),
            _entManager);
        if (visionRadius <= 0f)
            visionRadius = 10f;

        blackboard.TryGetValue<EntityUid>(Key, out var currentTarget, _entManager);
        var ownerPos = _transform.GetWorldPosition(ownerXform);

        foreach (var candidate in _npcFaction.GetNearbyHostiles(owner, visionRadius))
        {
            if (!IsValidCandidate(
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

            if (!_entManager.TryGetComponent<TransformComponent>(candidate, out var targetXform) ||
                targetXform.MapID != ownerXform.MapID)
            {
                continue;
            }

            var distSq = Vector2.DistanceSquared(ownerPos, _transform.GetWorldPosition(targetXform));
            result.Add((candidate, distSq));
        }

        result.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));
        return result;
    }

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var candidates = CollectSortedCandidates(owner, blackboard);
        if (candidates.Count == 0)
            return (false, null);

        var flags = _pathfinding.GetFlags(blackboard);
        var range = blackboard.GetValueOrDefault<float>("MeleeRange", _entManager);
        if (range <= 0f)
            range = 1f;

        foreach (var (target, _) in candidates)
        {
            if (cancelToken.IsCancellationRequested)
                return (false, null);

            var path = await _pathfinding.GetPath(owner, target, range, cancelToken, flags: flags);
            if (path.Result != PathResult.Path)
                continue;

            if (!_entManager.EntityExists(owner) ||
                _entManager.Deleted(owner) ||
                _entManager.IsQueuedForDeletion(owner) ||
                !_entManager.EntityExists(target) ||
                _entManager.Deleted(target) ||
                _entManager.IsQueuedForDeletion(target) ||
                !_mobState.IsAlive(target))
            {
                return (false, null);
            }

            return (true, new Dictionary<string, object>
            {
                { Key, target },
                { KeyCoordinates, new EntityCoordinates(target, Vector2.Zero) },
                { PathfindKey, path }
            });
        }

        return (false, null);
    }
}
