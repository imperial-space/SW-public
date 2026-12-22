using System.Linq;
using Content.Client.Actions;
using Content.Client.UserInterface.Systems.Actions.Controls;
using Content.Client.UserInterface.Systems.Actions.Widgets;
using Content.Shared.Actions.Components;
using Content.Shared.Imperial.Medieval.Lycantropy;
using Content.Shared.Mind;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Shared.Player;

namespace Content.Client.Imperial.Medieval.Lycantropy;

/// <summary>
/// Preserves hotbar action order for both human (by entity/prototype) and werewolf forms (by prototype)
/// across polymorph transformations without polling in Update().
/// </summary>
public sealed class LycantropyActionOrderSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly IUserInterfaceManager _ui = default!;
    [Dependency] private readonly ActionsSystem _actions = default!;

    private EntityUid? _pendingEntity;
    private bool _restoreQueued;
    private bool _applyingOrder;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LycantropyComponent, LocalPlayerDetachedEvent>(
            OnHumanDetached,
            before: [typeof(ActionsSystem)]);
        SubscribeLocalEvent<LycantropyComponent, LocalPlayerAttachedEvent>(
            OnHumanAttached,
            after: [typeof(ActionsSystem)]);

        SubscribeLocalEvent<WerewolfComponent, LocalPlayerDetachedEvent>(
            OnWerewolfDetached,
            before: [typeof(ActionsSystem)]);
        SubscribeLocalEvent<WerewolfComponent, LocalPlayerAttachedEvent>(
            OnWerewolfAttached,
            after: [typeof(ActionsSystem)]);

        SubscribeLocalEvent<LycantropyProgenitorWolfComponent, LocalPlayerDetachedEvent>(
            OnGiftWolfDetached,
            before: [typeof(ActionsSystem)]);
        SubscribeLocalEvent<LycantropyProgenitorWolfComponent, LocalPlayerAttachedEvent>(
            OnGiftWolfAttached,
            after: [typeof(ActionsSystem)]);

        SubscribeLocalEvent<LycantropyActionOrderRestoreEvent>(OnRestoreQueued);

        _actions.OnActionAdded += OnActionAdded;
        _actions.OnActionsReordered += OnActionsReordered;
    }

    public override void Shutdown()
    {
        _actions.OnActionAdded -= OnActionAdded;
        _actions.OnActionsReordered -= OnActionsReordered;
        base.Shutdown();
    }

    private void ClearPending()
    {
        _pendingEntity = null;
        _restoreQueued = false;
    }

    private void OnActionsReordered()
    {
        if (_applyingOrder || _player.LocalEntity is not { } localEntity)
            return;

        ClearPending();
        CaptureOrderForEntity(localEntity);
    }

    private void OnActionAdded(EntityUid actionUid)
    {
        if (_applyingOrder || _restoreQueued)
            return;

        if (_pendingEntity is { } entity && _player.LocalEntity == entity)
        {
            _restoreQueued = true;
            QueueLocalEvent(new LycantropyActionOrderRestoreEvent(entity));
        }
    }

    private void OnRestoreQueued(LycantropyActionOrderRestoreEvent args)
    {
        _restoreQueued = false;

        if (_pendingEntity != args.Entity || _player.LocalEntity != args.Entity)
        {
            ClearPending();
            return;
        }

        if (TryApplyOrder(args.Entity, out var allSavedPresent) && allSavedPresent)
            ClearPending();
    }

    private void OnHumanDetached(Entity<LycantropyComponent> ent, ref LocalPlayerDetachedEvent args)
    {
        if (HasComp<WerewolfComponent>(ent.Owner) || HasComp<LycantropyProgenitorWolfComponent>(ent.Owner))
            return;

        CaptureOrderForEntity(ent.Owner);
        if (_pendingEntity == ent.Owner)
            ClearPending();
    }

    private void OnWerewolfDetached(Entity<WerewolfComponent> ent, ref LocalPlayerDetachedEvent args)
    {
        CaptureOrderForEntity(ent.Owner);
        if (_pendingEntity == ent.Owner)
            ClearPending();
    }

    private void OnGiftWolfDetached(Entity<LycantropyProgenitorWolfComponent> ent, ref LocalPlayerDetachedEvent args)
    {
        CaptureOrderForEntity(ent.Owner);
        if (_pendingEntity == ent.Owner)
            ClearPending();
    }

    private void CaptureOrderForEntity(EntityUid entity)
    {
        if (_applyingOrder ||
            !TryGetLocalMind(out var mindUid) ||
            !TryGetActionsBar(out var actionsBar))
        {
            return;
        }

        // Never overwrite a previously saved order with an empty bar during teardown/attach transitions.
        var buttons = actionsBar.ActionsContainer.GetButtons()
            .Where(b => b.Action != null)
            .ToList();
        if (buttons.Count == 0)
            return;

        var state = EnsureComp<LycantropyActionOrderComponent>(mindUid);

        if (HasComp<WerewolfComponent>(entity))
        {
            SaveProtosFromButtons(buttons, state.WerewolfActionProtos);
        }
        else if (HasComp<LycantropyProgenitorWolfComponent>(entity))
        {
            SaveProtosFromButtons(buttons, state.GiftWolfActionProtos);
        }
        else if (HasComp<LycantropyComponent>(entity))
        {
            state.HumanActions.Clear();
            foreach (var button in buttons)
            {
                if (button.Action is { } action)
                    state.HumanActions.Add(new SavedActionSlot(action.Owner, MetaData(action.Owner).EntityPrototype?.ID));
            }
        }
    }

    private void SaveProtosFromButtons(List<ActionButton> buttons, List<string> target)
    {
        var protos = new List<string>(buttons.Count);
        foreach (var button in buttons)
        {
            if (button.Action is { } action &&
                MetaData(action.Owner).EntityPrototype?.ID is { } protoId)
            {
                protos.Add(protoId);
            }
        }

        if (protos.Count == 0)
            return;

        target.Clear();
        target.AddRange(protos);
    }

    private void OnHumanAttached(Entity<LycantropyComponent> ent, ref LocalPlayerAttachedEvent args)
    {
        if (HasComp<WerewolfComponent>(ent.Owner) || HasComp<LycantropyProgenitorWolfComponent>(ent.Owner))
            return;

        BeginRestore(ent.Owner);
    }

    private void OnWerewolfAttached(Entity<WerewolfComponent> ent, ref LocalPlayerAttachedEvent args)
    {
        BeginRestore(ent.Owner);
    }

    private void OnGiftWolfAttached(Entity<LycantropyProgenitorWolfComponent> ent, ref LocalPlayerAttachedEvent args)
    {
        BeginRestore(ent.Owner);
    }

    private void BeginRestore(EntityUid entity)
    {
        _pendingEntity = entity;
        _restoreQueued = false;

        if (TryApplyOrder(entity, out var allSavedPresent) && allSavedPresent)
            ClearPending();
    }

    private bool TryApplyOrder(EntityUid entity, out bool allSavedPresent)
    {
        allSavedPresent = false;

        if (!TryGetLocalMind(out var mindUid) ||
            !TryComp<LycantropyActionOrderComponent>(mindUid, out var state))
        {
            allSavedPresent = true;
            return false;
        }

        if (HasComp<WerewolfComponent>(entity))
        {
            if (state.WerewolfActionProtos.Count == 0)
            {
                allSavedPresent = true;
                return false;
            }

            return ApplyProtoOrder(state.WerewolfActionProtos, out allSavedPresent);
        }

        if (HasComp<LycantropyProgenitorWolfComponent>(entity))
        {
            if (state.GiftWolfActionProtos.Count == 0)
            {
                allSavedPresent = true;
                return false;
            }

            return ApplyProtoOrder(state.GiftWolfActionProtos, out allSavedPresent);
        }

        if (HasComp<LycantropyComponent>(entity))
        {
            if (state.HumanActions.Count == 0)
            {
                allSavedPresent = true;
                return false;
            }

            return ApplyHumanOrder(state.HumanActions, out allSavedPresent);
        }

        allSavedPresent = true;
        return false;
    }

    private bool ApplyHumanOrder(List<SavedActionSlot> saved, out bool allSavedPresent)
    {
        var currentActions = _actions.GetClientActions().ToList();
        var available = currentActions.ToDictionary(action => action.Owner);
        var ordered = new List<Entity<ActionComponent>>(currentActions.Count);
        var matchedCount = 0;

        foreach (var slot in saved)
        {
            if (available.Remove(slot.Entity, out var exact))
            {
                ordered.Add(exact);
                matchedCount++;
                continue;
            }

            if (slot.PrototypeId == null)
                continue;

            var match = currentActions.FirstOrDefault(a =>
                available.ContainsKey(a.Owner) &&
                MetaData(a.Owner).EntityPrototype?.ID == slot.PrototypeId);

            if (match.Owner.IsValid() && available.Remove(match.Owner, out var byProto))
            {
                ordered.Add(byProto);
                matchedCount++;
            }
        }

        allSavedPresent = matchedCount >= saved.Count;
        AppendRemainingAutoPopulate(currentActions, available, ordered);
        ApplyOrderedActions(currentActions, ordered);
        return true;
    }

    private bool ApplyProtoOrder(List<string> savedProtos, out bool allSavedPresent)
    {
        var currentActions = _actions.GetClientActions().ToList();
        var available = currentActions.ToDictionary(action => action.Owner);
        var ordered = new List<Entity<ActionComponent>>(currentActions.Count);
        var matchedCount = 0;

        foreach (var protoId in savedProtos)
        {
            var match = currentActions.FirstOrDefault(a =>
                available.ContainsKey(a.Owner) &&
                MetaData(a.Owner).EntityPrototype?.ID == protoId);

            if (match.Owner.IsValid() && available.Remove(match.Owner, out var byProto))
            {
                ordered.Add(byProto);
                matchedCount++;
            }
        }

        allSavedPresent = matchedCount >= savedProtos.Count;
        AppendRemainingAutoPopulate(currentActions, available, ordered);
        ApplyOrderedActions(currentActions, ordered);
        return true;
    }

    private static void AppendRemainingAutoPopulate(
        List<Entity<ActionComponent>> currentActions,
        Dictionary<EntityUid, Entity<ActionComponent>> available,
        List<Entity<ActionComponent>> ordered)
    {
        currentActions.Sort(ActionsSystem.ActionComparer);
        foreach (var action in currentActions)
        {
            if (action.Comp.AutoPopulate && available.Remove(action.Owner))
                ordered.Add(action);
        }
    }

    private void ApplyOrderedActions(
        List<Entity<ActionComponent>> currentActions,
        List<Entity<ActionComponent>> ordered)
    {
        if (ordered.Count == 0)
            return;

        var originalSettings = new List<(ActionComponent Component, int Priority, bool AutoPopulate)>(currentActions.Count);
        foreach (var action in currentActions)
        {
            originalSettings.Add((action.Comp, action.Comp.Priority, action.Comp.AutoPopulate));
            action.Comp.AutoPopulate = false;
        }

        _applyingOrder = true;
        try
        {
            for (var i = 0; i < ordered.Count; i++)
            {
                ordered[i].Comp.Priority = i;
                ordered[i].Comp.AutoPopulate = true;
            }

            _actions.LinkAllActions();
        }
        finally
        {
            foreach (var (component, priority, autoPopulate) in originalSettings)
            {
                component.Priority = priority;
                component.AutoPopulate = autoPopulate;
            }

            _applyingOrder = false;
        }
    }

    private bool TryGetActionsBar(out ActionsBar actionsBar)
    {
        actionsBar = _ui.GetActiveUIWidgetOrNull<ActionsBar>()!;
        return actionsBar != null;
    }

    private bool TryGetLocalMind(out EntityUid mindUid)
    {
        mindUid = default;
        if (_player.LocalUser is not { } user ||
            !_mind.TryGetMind(user, out var mind, out _))
        {
            return false;
        }

        mindUid = mind.Value;
        return true;
    }
}

internal sealed class LycantropyActionOrderRestoreEvent(EntityUid entity) : EntityEventArgs
{
    public readonly EntityUid Entity = entity;
}
