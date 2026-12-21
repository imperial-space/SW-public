using Content.Shared.Actions;
using Content.Shared.Hands;
using Content.Shared.Inventory;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Stunnable;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

public sealed class CombatSkillSystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly CombatSkillSequenceSystem _sequences = default!;

    public readonly record struct Slot(EntityUid Weapon, EntProtoId Skill, int WeaponSlot);

    public override void Initialize()
    {
        SubscribeLocalEvent<CombatSkillComponent, GetItemActionsEvent>(OnGetActions);
        SubscribeLocalEvent<CombatSkillUserComponent, CombatSkillTargetEvent>(OnTarget);
        SubscribeLocalEvent<CombatSkillUserComponent, CombatSkillInstantEvent>(OnInstant);
        // Listen to the stun system gameplay events instead of subscribing to
        // component lifecycle events already owned by SharedStunSystem.
        SubscribeLocalEvent<CombatSkillUserComponent, StunnedEvent>(OnStun);
        SubscribeLocalEvent<CombatSkillUserComponent, KnockedDownEvent>(OnKnockdown);
    }

    private void OnGetActions(Entity<CombatSkillComponent> ent, ref GetItemActionsEvent args)
    {
        if (!_net.IsServer)
            return;
        EnsureComp<CombatSkillUserComponent>(args.User);
        EnsureComp<SkillMovementComponent>(args.User);
        RaiseLocalEvent(ent.Owner, new CombatSkillProviderEvent(args.User));
    }

    public void SetLeftHanded(EntityUid user, bool leftHanded)
    {
        if (!_net.IsServer)
            return;
        var state = EnsureComp<CombatSkillUserComponent>(user);
        state.LeftHanded = leftHanded;
        Dirty(user, state);
    }

    private void OnStun(Entity<CombatSkillUserComponent> ent, ref StunnedEvent args) => Interrupt(ent.Owner);

    private void OnKnockdown(Entity<CombatSkillUserComponent> ent, ref KnockedDownEvent args) => Interrupt(ent.Owner);

    private void Interrupt(EntityUid user)
    {
        if (_timing.ApplyingState || !HasComp<CombatSkillUserComponent>(user) ||
            _net.IsClient && _players.LocalEntity != user)
            return;
        RaiseLocalEvent(user, new CombatSkillInterruptedEvent());
    }

    public bool IsInterrupted(EntityUid user) => HasComp<StunnedComponent>(user) || HasComp<KnockedDownComponent>(user);

    private (Slot? Primary, Slot? Secondary) WeaponSlots(EntityUid? weapon)
    {
        if (weapon is not { } uid || !TryComp<CombatSkillComponent>(uid, out var skill))
            return default;
        Slot? primary = skill.PrimaryAction is { } p ? new Slot(uid, p, 1) : null;
        Slot? secondary = skill.SecondaryAction is { } s ? new Slot(uid, s, 2) : null;
        return (primary, secondary?.Skill == primary?.Skill ? null : secondary);
    }

    public (Slot? Primary, Slot? Secondary) ResolveSlots(EntityUid user, CombatSkillUserComponent state)
    {
        EntityUid? preferred = null, other = null;
        var location = state.LeftHanded ? HandLocation.Left : HandLocation.Right;
        foreach (var handId in _hands.EnumerateHands(user))
        {
            if (_hands.GetHeldItem(user, handId) is not { } item)
                continue;
            var slots = WeaponSlots(item);
            if (slots.Primary == null && slots.Secondary == null)
                continue;
            if (_hands.TryGetHand(user, handId, out var hand) && hand.Value.Location == location && preferred == null)
                preferred = item;
            else if (other == null)
                other = item;
        }
        if (preferred == null && other == null)
        {
            // Gloves and innate providers are independent of the active hand as well.
            if (_inventory.TryGetSlotEntity(user, "gloves", out var gloves))
            {
                var slots = WeaponSlots(gloves);
                if (slots.Primary != null || slots.Secondary != null)
                    return slots;
            }
            return WeaponSlots(user);
        }
        if (preferred == null || other == null)
            return WeaponSlots(preferred ?? other);

        return SelectDualSlots(WeaponSlots(preferred), WeaponSlots(other));
    }

    public static (Slot? Primary, Slot? Secondary) SelectDualSlots(
        (Slot? Primary, Slot? Secondary) preferred, (Slot? Primary, Slot? Secondary) other)
    {
        var (p, s) = preferred;
        var (op, os) = other;
        if (p == null && s == null)
            return (op, os);
        if (op == null && os == null)
            return (p, s);
        if (p == null)
            return (op, Distinct(op, s) ?? Distinct(op, os));
        if (op == null)
            return (p, Distinct(p, os) ?? Distinct(p, s));
        if (p.Value.Skill != op.Value.Skill)
            return (p, op);
        // Matching primary skills use the preferred provider. Matching secondary
        // skills also use that provider; otherwise the second weapon wins.
        if (s?.Skill == os?.Skill)
            return (p, Distinct(p, s));
        return (p, Distinct(p, os) ?? Distinct(p, s));
    }

    private static Slot? Distinct(Slot? primary, Slot? candidate) =>
        candidate?.Skill != primary?.Skill ? candidate : null;

    public bool TryResolveProvider(EntityUid user, EntProtoId skill, out Slot slot)
    {
        slot = default;
        if (!TryComp<CombatSkillUserComponent>(user, out var state))
            return false;
        var (p, s) = ResolveSlots(user, state);
        if (p is { } a && a.Skill == skill) { slot = a; return true; }
        if (s is { } b && b.Skill == skill) { slot = b; return true; }
        return false;
    }

    private void OnTarget(Entity<CombatSkillUserComponent> ent, ref CombatSkillTargetEvent args)
        => Dispatch(ent, args, args.Target);

    private void OnInstant(Entity<CombatSkillUserComponent> ent, ref CombatSkillInstantEvent args)
        => Dispatch(ent, args, null);

    private void Dispatch(Entity<CombatSkillUserComponent> ent, BaseActionEvent args, EntityCoordinates? target)
    {
        var user = ent.Owner;
        if (args.Handled || args.Performer != user || IsInterrupted(user) ||
            _net.IsClient && _players.LocalEntity != user)
            return;
        var (p, s) = ResolveSlots(user, ent.Comp);
        var action = args.Action.Owner;
        var selected = action == ent.Comp.PrimaryAction ? p : action == ent.Comp.SecondaryAction ? s : null;
        // Slot metadata can lag an equipment change. Never route an old icon to a new skill.
        if (selected is not { } slot || MetaData(action).EntityPrototype?.ID != slot.Skill.Id ||
            !_sequences.CanDispatchInCurrentMode(user, action, slot.Skill))
            return;
        var use = new CombatSkillUseEvent(user, action, slot.Skill, slot.WeaponSlot, target);
        RaiseLocalEvent(action, use);
        if (!use.Handled)
            RaiseLocalEvent(slot.Weapon, use);
        args.Handled = use.Handled;
    }

    public override void Update(float frameTime)
    {
        if (!_net.IsServer)
            return;
        var query = EntityQueryEnumerator<CombatSkillUserComponent>();
        while (query.MoveNext(out var user, out var state))
            Refresh(user, state);
    }

    private readonly Dictionary<EntProtoId, EntityUid> _heldScratch = new();

    private void Refresh(EntityUid user, CombatSkillUserComponent state)
    {
        var (p, s) = ResolveSlots(user, state);
        var held = _heldScratch;
        held.Clear();
        // Include locked providers. Keep the previous physical provider while it
        // remains held, unless a resolved slot explicitly selects another weapon.
        void RememberProvider(Slot? slot)
        {
            if (slot is not { } supplied)
                return;
            var previous = state.KnownActions.TryGetValue(supplied.Skill, out var action)
                ? CompOrNull<CombatSkillSequenceStateComponent>(action)?.EquipmentProvider
                : null;
            if (previous == supplied.Weapon)
                held[supplied.Skill] = supplied.Weapon;
            else
                held.TryAdd(supplied.Skill, supplied.Weapon);
        }

        foreach (var item in _hands.EnumerateHeld(user))
        {
            var (a, b) = WeaponSlots(item);
            RememberProvider(a);
            RememberProvider(b);
        }
        // Equipped glove weapons are supported by the existing melee selection path.
        if (_inventory.TryGetSlotEntity(user, "gloves", out var gloves) && gloves is { } glove)
        {
            var (a, b) = WeaponSlots(glove);
            RememberProvider(a);
            RememberProvider(b);
        }
        if (p is { } primary) held[primary.Skill] = primary.Weapon;
        if (s is { } secondary) held[secondary.Skill] = secondary.Weapon;
        foreach (var (skill, provider) in held)
        {
            var hasAction = state.KnownActions.TryGetValue(skill, out var action) && !Deleted(action);
            var previous = hasAction && state.HeldSkills.Contains(skill)
                ? CompOrNull<CombatSkillSequenceStateComponent>(action)?.EquipmentProvider
                : null;
            if (previous == provider)
                continue;
            if (!hasAction)
            {
                if (_actions.AddAction(user, skill.Id) is not { } created)
                    continue;
                state.KnownActions[skill] = action = created;
            }
            if (!_sequences.TryGetSettings(action, skill, out var settings))
                continue;
            RaiseLocalEvent(action, new CombatSkillProviderEvent(user));
            _sequences.StartEquipmentCooldown(user, action, skill, provider, settings);
            RaiseLocalEvent(action, new CombatSkillProviderChangedEvent(user, previous, provider));
        }

        foreach (var skill in state.HeldSkills)
        {
            if (held.ContainsKey(skill) || !state.KnownActions.TryGetValue(skill, out var action))
                continue;

            if (TryComp<CombatSkillSequenceStateComponent>(action, out var sequence))
                RaiseLocalEvent(action, new CombatSkillProviderChangedEvent(user, sequence.EquipmentProvider, null));
        }

        state.HeldSkills.Clear();
        state.HeldSkills.UnionWith(held.Keys);
        EntityUid? availablePrimary = p is { } primarySlot && state.KnownActions.TryGetValue(primarySlot.Skill, out var pa) ? pa : null;
        EntityUid? availableSecondary = s is { } secondarySlot && state.KnownActions.TryGetValue(secondarySlot.Skill, out var sa) ? sa : null;
        // An empty provider slot keeps its previous action until a different skill
        // replaces it. Do not duplicate an action that moved to the other slot.
        var primaryAction = availablePrimary;
        if (primaryAction == null && state.PrimaryAction != availableSecondary)
            primaryAction = state.PrimaryAction;
        var secondaryAction = availableSecondary;
        if (secondaryAction == null && state.SecondaryAction != primaryAction)
            secondaryAction = state.SecondaryAction;
        if (primaryAction is { } oldPrimary && Deleted(oldPrimary))
            primaryAction = null;
        if (secondaryAction is { } oldSecondary && Deleted(oldSecondary))
            secondaryAction = null;

        foreach (var action in state.KnownActions.Values)
        {
            if (_actions.GetAction(action) is not { } act)
                continue;
            var accessible = action == primaryAction || action == secondaryAction;
            if (accessible)
            {
                if (act.Comp.AttachedEntity != user)
                    _actions.AddActionDirect(user, (act.Owner, act.Comp));
                // Visibility is persistent; usability follows the actual held provider.
                _actions.SetEnabled(action, action == availablePrimary || action == availableSecondary);
            }
            else if (act.Comp.AttachedEntity == user)
            {
                _actions.RemoveAction(action);
            }
        }
        if (state.PrimaryAction == primaryAction && state.SecondaryAction == secondaryAction)
            return;
        state.PrimaryAction = primaryAction;
        state.SecondaryAction = secondaryAction;
        Dirty(user, state);
    }
}
