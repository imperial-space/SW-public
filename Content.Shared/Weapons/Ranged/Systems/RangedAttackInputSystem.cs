using Content.Shared.Actions;
using Content.Shared.CombatMode;
using Content.Shared.Hands.EntitySystems;
// Imperial Medieval start
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
// Imperial Medieval stop
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Timing;

namespace Content.Shared.Weapons.Ranged.Systems;

public sealed class RangedAttackInputSystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly SharedGunSystem _guns = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly AdvancedAttackSystem _advanced = default!; // Imperial Medieval edit

    public override void Initialize()
    {
        SubscribeLocalEvent<RangedAttackInputComponent, GetItemActionsEvent>(OnGetItemActions);
        SubscribeLocalEvent<RangedAttackInputComponent, RangedAttackInputEvent>(OnShoot);
        SubscribeLocalEvent<RangedAttackInputComponent, ComponentShutdown>(OnShutdown);
    }

    public void GrantIntrinsicAction(EntityUid user)
    {
        if (!HasComp<GunComponent>(user))
            return;

        var input = EnsureComp<RangedAttackInputComponent>(user);
        if (_actions.GetAction(input.ActionEntity)?.Comp.AttachedEntity == user)
            return;

        _actions.AddAction(user, ref input.ActionEntity, input.Action);
        Dirty(user, input);
    }

    private void OnGetItemActions(Entity<RangedAttackInputComponent> ent, ref GetItemActionsEvent args)
    {
        if (!args.InHands || !HasComp<GunComponent>(ent))
            return;

        var previous = ent.Comp.ActionEntity;
        args.AddAction(ref ent.Comp.ActionEntity, ent.Comp.Action);
        if (ent.Comp.ActionEntity != previous)
            Dirty(ent, ent.Comp);
    }

    private void OnShoot(Entity<RangedAttackInputComponent> ent, ref RangedAttackInputEvent args)
    {
        if (args.Handled || ent.Comp.ActionEntity != args.Action.Owner)
            return;

        var user = args.Performer;
        if (!_combat.IsInCombatMode(user) || !TryComp<GunComponent>(ent, out var gun))
            return;
        if (ent.Owner != user && _hands.GetActiveItem(user) != ent.Owner)
            return;
        // Imperial Medieval start
        if (ent.Owner == user && HasComp<NpcRangedAttackComponent>(user))
        {
            args.Handled = _advanced.TryStartNpcRangedShot(user, args.Target, args.InputTick);
            return;
        }
        // Imperial Medieval stop

        if (!_guns.CanShoot(gun) || !_guns.AttemptPredictedShoot(user, ent, gun, args.Target, args.InputTick))
            return;

        args.Handled = true;
        // The action bar displays the gun's actual recovery for both inputs.
        var remaining = gun.NextFire - _timing.CurTime;
        _actions.SetUseDelay(args.Action.Owner, remaining > TimeSpan.Zero ? remaining : null);
    }

    private void OnShutdown(Entity<RangedAttackInputComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Comp.ActionEntity);
        QueueDel(ent.Comp.ActionEntity);
    }
}
