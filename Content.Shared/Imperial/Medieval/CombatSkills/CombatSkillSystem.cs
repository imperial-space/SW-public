using Content.Shared.Actions;
using Content.Shared.CombatMode;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

public sealed class CombatSkillSystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CombatSkillComponent, GetItemActionsEvent>(OnGetActions);
        SubscribeLocalEvent<CombatSkillComponent, CombatSkillTargetEvent>(OnTarget);
        SubscribeLocalEvent<CombatSkillComponent, CombatSkillInstantEvent>(OnInstant);
        SubscribeLocalEvent<CombatSkillComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnGetActions(Entity<CombatSkillComponent> ent, ref GetItemActionsEvent args)
    {
        if (!args.InHands)
            return;

        var primary = ent.Comp.PrimaryActionEntity;
        var secondary = ent.Comp.SecondaryActionEntity;
        if (ent.Comp.PrimaryAction is { } p)
            args.AddAction(ref ent.Comp.PrimaryActionEntity, p);
        if (ent.Comp.SecondaryAction is { } s)
            args.AddAction(ref ent.Comp.SecondaryActionEntity, s);
        if (primary != ent.Comp.PrimaryActionEntity || secondary != ent.Comp.SecondaryActionEntity)
            Dirty(ent, ent.Comp);
    }

    private void OnTarget(Entity<CombatSkillComponent> ent, ref CombatSkillTargetEvent args)
        => Dispatch(ent, args, args.Target);

    private void OnInstant(Entity<CombatSkillComponent> ent, ref CombatSkillInstantEvent args)
        => Dispatch(ent, args, null);

    private void Dispatch(Entity<CombatSkillComponent> ent, BaseActionEvent args, Robust.Shared.Map.EntityCoordinates? target)
    {
        var user = args.Performer;
        if (args.Handled || !_combat.IsInCombatMode(user) || _hands.GetActiveItem(user) != ent.Owner ||
            _net.IsClient && _players.LocalEntity != user)
            return;
        var action = args.Action.Owner;
        var slot = ent.Comp.PrimaryActionEntity == action ? 1 : ent.Comp.SecondaryActionEntity == action ? 2 : 0;
        if (slot == 0)
            return;

        var use = new CombatSkillUseEvent(user, action, slot, target);
        RaiseLocalEvent(ent.Owner, use);
        args.Handled = use.Handled;
    }

    private void OnShutdown(Entity<CombatSkillComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Comp.PrimaryActionEntity);
        _actions.RemoveAction(ent.Comp.SecondaryActionEntity);
        QueueDel(ent.Comp.PrimaryActionEntity);
        QueueDel(ent.Comp.SecondaryActionEntity);
    }
}
