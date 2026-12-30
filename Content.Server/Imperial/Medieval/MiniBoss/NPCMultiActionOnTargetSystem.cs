using System.Linq;
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server.NPC.Systems;

public sealed class NPCMultiActionOnTargetSystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NPCUtilitySystem _utility = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<NPCMultiActionOnTargetComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<NPCMultiActionOnTargetComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnMapInit(Entity<NPCMultiActionOnTargetComponent> ent, ref MapInitEvent args)
    {
        var comp = ent.Comp;
        comp.ActionStates.Clear();
        comp.TargetActionStates.Clear();
        comp.SortedActionIndices.Clear();
        comp.NextActionAllowed = _timing.CurTime;
        comp.NextRefresh = _timing.CurTime;

        for (var i = 0; i < comp.Actions.Count; i++)
        {
            var entry = comp.Actions[i];
            var actionEnt = _actions.AddAction(ent.Owner, entry.ActionId);

            var initialDelay = entry.InitialDelay < TimeSpan.Zero ? TimeSpan.Zero : entry.InitialDelay;

            comp.ActionStates[i] = new NpcActionState
            {
                ActionEnt = actionEnt,
                NextUse = actionEnt == null ? TimeSpan.MaxValue : _timing.CurTime + initialDelay,
                Disabled = actionEnt == null,
            };

            comp.SortedActionIndices.Add(i);
        }

        comp.SortedActionIndices.Sort((a, b) =>
        {
            var cmp = comp.Actions[b].Priority.CompareTo(comp.Actions[a].Priority);
            return cmp != 0 ? cmp : a.CompareTo(b);
        });
    }

    private void OnShutdown(Entity<NPCMultiActionOnTargetComponent> ent, ref ComponentShutdown args)
    {
        foreach (var state in ent.Comp.ActionStates.Values)
        {
            if (state.ActionEnt is { } actionEnt && !Deleted(actionEnt))
                _actions.RemoveAction(ent.Owner, actionEnt);
        }

        ent.Comp.ActionStates.Clear();
        ent.Comp.TargetActionStates.Clear();
        ent.Comp.SortedActionIndices.Clear();
    }

    public bool TryUseAction(Entity<NPCMultiActionOnTargetComponent?> user, EntityUid target, int actionIndex)
    {
        if (!Resolve(user, ref user.Comp, false))
            return false;

        if (!user.Comp.ActionStates.TryGetValue(actionIndex, out var state))
            return false;

        if (state.Disabled || state.ActionEnt is not { } actionEnt)
            return false;

        if (_actions.GetAction(actionEnt) is not { } action)
            return false;

        _actions.RemoveCooldown(new Entity<ActionComponent?>(actionEnt, null));

        if (!_actions.ValidAction(action))
            return false;

        _actions.SetEventTarget(action, target);
        _actions.PerformAction(user.Owner, action, predicted: false);
        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<NPCMultiActionOnTargetComponent, HTNComponent>();

        while (query.MoveNext(out var uid, out var comp, out var htn))
        {
            // Periodically refresh the target array so dead/new enemies are picked up
            // even while the HTN is busy with melee/pathfinding.
            if (comp.NextRefresh <= now)
            {
                comp.NextRefresh = now + TimeSpan.FromSeconds(comp.RefreshInterval);
                RefreshTargets(comp, htn);
            }

            if (!TryGetTargets(comp, htn, out var targets))
                continue;

            // 1. Salvo actions.
            foreach (var index in comp.SortedActionIndices)
            {
                if (!comp.ActionStates.TryGetValue(index, out var baseState))
                    continue;
                if (baseState.Disabled || baseState.ActionEnt is null)
                    continue;

                var entry = comp.Actions[index];
                if (!entry.FireAtAllTargets)
                    continue;

                foreach (var target in targets)
                {
                    var state = GetOrCreateTargetState(comp, index, baseState, target);
                    if (state.Disabled || state.NextUse > now)
                        continue;

                    if (TryUseAction((uid, comp), target, index))
                    {
                        var cd = entry.Cooldown < TimeSpan.Zero ? TimeSpan.Zero : entry.Cooldown;
                        state.NextUse = now + cd;
                    }
                    else
                    {
                        var failCd = entry.CooldownAfterFailedUse < TimeSpan.Zero
                            ? TimeSpan.Zero
                            : entry.CooldownAfterFailedUse;
                        state.NextUse = now + failCd;
                    }
                }
            }

            // 2. Regular actions.
            if (comp.MaxActionsPerTick <= 0)
                continue;

            if (comp.NextActionAllowed > now)
                continue;

            var used = 0;
            var maxTargets = comp.PerTargetCooldown
                ? Math.Min(comp.MaxTargets, targets.Count)
                : 1;

            for (var ti = 0; ti < maxTargets; ti++)
            {
                if (used >= comp.MaxActionsPerTick)
                    break;

                var target = targets[ti];

                foreach (var index in comp.SortedActionIndices)
                {
                    if (used >= comp.MaxActionsPerTick)
                        break;

                    if (!comp.ActionStates.TryGetValue(index, out var baseState))
                        continue;
                    if (baseState.Disabled || baseState.ActionEnt is null)
                        continue;

                    var entry = comp.Actions[index];
                    if (entry.FireAtAllTargets)
                        continue;

                    var state = GetOrCreateTargetState(comp, index, baseState, target);
                    if (state.Disabled || state.NextUse > now)
                        continue;

                    if (TryUseAction((uid, comp), target, index))
                    {
                        var cd = entry.Cooldown < TimeSpan.Zero ? TimeSpan.Zero : entry.Cooldown;
                        state.NextUse = now + cd;
                        used++;
                    }
                    else
                    {
                        var failCd = entry.CooldownAfterFailedUse < TimeSpan.Zero
                            ? TimeSpan.Zero
                            : entry.CooldownAfterFailedUse;
                        state.NextUse = now + failCd;
                    }
                }
            }

            if (used > 0)
            {
                var globalDelay = comp.DelayBetweenActions < TimeSpan.Zero
                    ? TimeSpan.Zero
                    : comp.DelayBetweenActions;
                comp.NextActionAllowed = now + globalDelay;
            }
        }
    }

    private void RefreshTargets(NPCMultiActionOnTargetComponent comp, HTNComponent htn)
    {
        var result = _utility.GetEntities(htn.Blackboard, comp.GatherProto, bestOnly: false);

        if (result.Entities.Count == 0)
        {
            htn.Blackboard.Remove<EntityUid[]>(comp.TargetsKey);
            htn.Blackboard.Remove<EntityUid>(comp.TargetKey);
            return;
        }

        var limit = comp.MaxTargets <= 0 ? int.MaxValue : comp.MaxTargets;

        var sorted = result.Entities
            .OrderByDescending(kv => kv.Value)
            .Take(limit)
            .Select(kv => kv.Key)
            .Where(e => !Deleted(e) && _mobState.IsAlive(e))
            .ToArray();

        if (sorted.Length == 0)
        {
            htn.Blackboard.Remove<EntityUid[]>(comp.TargetsKey);
            htn.Blackboard.Remove<EntityUid>(comp.TargetKey);
            return;
        }

        htn.Blackboard.SetValue(comp.TargetsKey, sorted);
        htn.Blackboard.SetValue(comp.TargetKey, sorted[0]);
        htn.Blackboard.SetValue("TargetCoordinates", new EntityCoordinates(sorted[0], Vector2.Zero));
    }

    private bool TryGetTargets(
        NPCMultiActionOnTargetComponent comp,
        HTNComponent htn,
        out List<EntityUid> targets)
    {
        targets = new List<EntityUid>();

        if (comp.PerTargetCooldown &&
            htn.Blackboard.TryGetValue<EntityUid[]>(comp.TargetsKey, out var arr, EntityManager))
        {
            foreach (var t in arr)
            {
                if (Deleted(t))
                    continue;
                if (!_mobState.IsAlive(t))
                    continue;
                targets.Add(t);
            }
            return targets.Count > 0;
        }

        if (htn.Blackboard.TryGetValue<EntityUid>(comp.TargetKey, out var single, EntityManager) &&
            !Deleted(single) &&
            _mobState.IsAlive(single))
        {
            targets.Add(single);
            return true;
        }

        return false;
    }

    private NpcActionState GetOrCreateTargetState(
        NPCMultiActionOnTargetComponent comp,
        int actionIndex,
        NpcActionState baseState,
        EntityUid target)
    {
        if (!comp.PerTargetCooldown)
            return baseState;

        var key = (target, actionIndex);
        if (!comp.TargetActionStates.TryGetValue(key, out var state))
        {
            state = new NpcActionState
            {
                ActionEnt = baseState.ActionEnt,
                NextUse = baseState.NextUse,
                Disabled = baseState.Disabled,
            };
            comp.TargetActionStates[key] = state;
        }
        return state;
    }
}